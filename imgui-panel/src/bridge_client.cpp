#include "bridge_client.h"

#include <winsock2.h>
#include <ws2tcpip.h>

#include <chrono>
#include <nlohmann/json.hpp>

using json = nlohmann::json;

BridgeClient::BridgeClient(int port) : port_(port), sock_(INVALID_SOCKET) {
    WSADATA wsa;
    WSAStartup(MAKEWORD(2, 2), &wsa);
    thread_ = std::thread([this] { run(); });
}

BridgeClient::~BridgeClient() {
    stop_ = true;
    SOCKET s = (SOCKET)sock_.exchange(INVALID_SOCKET);
    if (s != INVALID_SOCKET) closesocket(s);  // unblocks recv()
    if (thread_.joinable()) thread_.join();
    WSACleanup();
}

DxlogState BridgeClient::state() {
    std::lock_guard<std::mutex> lk(mu_);
    return state_;
}

std::string BridgeClient::lastError() {
    std::lock_guard<std::mutex> lk(mu_);
    return error_;
}

void BridgeClient::setFrequency(int radio, double freqKHz, const char* vfo) {
    sendLine(json{{"cmd", "setFreq"}, {"radio", radio}, {"vfo", vfo}, {"freq", freqKHz}}.dump());
}

bool BridgeClient::sendLine(const std::string& line) {
    SOCKET s = (SOCKET)sock_.load();
    if (s == INVALID_SOCKET) return false;
    std::string out = line + "\n";
    return send(s, out.data(), (int)out.size(), 0) == (int)out.size();
}

void BridgeClient::handleLine(const std::string& line) {
    json j = json::parse(line, nullptr, false);
    if (j.is_discarded()) return;
    std::lock_guard<std::mutex> lk(mu_);
    const std::string type = j.value("type", "");
    if (type == "error") { error_ = j.value("message", ""); return; }
    if (type != "state") return;

    state_.valid = true;
    state_.focusedRadio = j.value("focusedRadio", 1);
    state_.activeRadio = j.value("activeRadio", 1);
    state_.txRadio = j.value("txRadio", 1);
    state_.op = j.value("operator", "");
    if (j.contains("radios")) {
        for (const auto& r : j["radios"]) {
            int n = r.value("radio", 1);
            if (n < 1 || n > 2) continue;
            RadioState& rs = state_.radios[n - 1];
            rs.radio = n;
            rs.freq = r.value("freq", 0.0);
            rs.band = r.value("band", "");
            rs.mode = r.value("mode", "");
            rs.vfo = r.value("vfo", "");
            rs.tx = r.value("tx", false);
        }
    }
}

void BridgeClient::run() {
    while (!stop_) {
        SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        sockaddr_in addr{};
        addr.sin_family = AF_INET;
        addr.sin_port = htons((u_short)port_);
        inet_pton(AF_INET, "127.0.0.1", &addr.sin_addr);

        if (connect(s, (sockaddr*)&addr, sizeof(addr)) != 0) {
            closesocket(s);
            for (int i = 0; i < 10 && !stop_; ++i) std::this_thread::sleep_for(std::chrono::milliseconds(100));
            continue;
        }
        BOOL nodelay = TRUE;
        setsockopt(s, IPPROTO_TCP, TCP_NODELAY, (const char*)&nodelay, sizeof(nodelay));
        sock_ = s;
        connected_ = true;
        sendLine(R"({"cmd":"getState"})");

        std::string buf;
        char chunk[4096];
        for (;;) {
            int n = recv(s, chunk, sizeof(chunk), 0);
            if (n <= 0) break;
            buf.append(chunk, n);
            size_t pos;
            while ((pos = buf.find('\n')) != std::string::npos) {
                handleLine(buf.substr(0, pos));
                buf.erase(0, pos + 1);
            }
        }

        connected_ = false;
        SOCKET old = (SOCKET)sock_.exchange(INVALID_SOCKET);
        if (old != INVALID_SOCKET) closesocket(old);
    }
}
