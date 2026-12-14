#pragma once
// TCP client for the DXLogBridge JSON feed (newline-delimited JSON on 127.0.0.1).
#include <atomic>
#include <mutex>
#include <string>
#include <thread>

struct RadioState {
    int radio = 0;
    double freq = 0;   // as reported by DXLog (kHz)
    std::string band, mode, vfo;
    bool tx = false;
};

struct DxlogState {
    bool valid = false;
    int focusedRadio = 1, activeRadio = 1, txRadio = 1;
    std::string op;
    RadioState radios[2];
};

class BridgeClient {
public:
    explicit BridgeClient(int port);
    ~BridgeClient();

    bool connected() const { return connected_; }
    DxlogState state();          // thread-safe snapshot
    std::string lastError();

    void setFrequency(int radio, double freqKHz, const char* vfo = "A");

private:
    void run();
    void handleLine(const std::string& line);
    bool sendLine(const std::string& line);

    int port_;
    std::atomic<bool> stop_{false}, connected_{false};
    std::atomic<unsigned long long> sock_;
    std::thread thread_;
    std::mutex mu_;
    DxlogState state_;
    std::string error_;
};
