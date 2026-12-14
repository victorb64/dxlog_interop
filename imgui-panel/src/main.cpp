// DXLog ImGui panel — Win32 + DirectX 11 + Dear ImGui.
//
// Launched by the DXLogBridge custom form inside DXLog:
//   dxlog_imgui_panel.exe --port 52100 --parent <hwnd>
// With --parent the window is created as a WS_CHILD of the DXLog panel (it must be created
// there: re-parenting a window that already has a DXGI swap chain into another process hangs
// Present). Without it, it runs as a normal top-level window (handy for development).

#include <d3d11.h>
#include <windows.h>

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <string>

#include "bridge_client.h"
#include "imgui.h"
#include "imgui_impl_dx11.h"
#include "imgui_impl_win32.h"

extern IMGUI_IMPL_API LRESULT ImGui_ImplWin32_WndProcHandler(HWND, UINT, WPARAM, LPARAM);

static ID3D11Device* g_device = nullptr;
static ID3D11DeviceContext* g_context = nullptr;
static IDXGISwapChain* g_swapChain = nullptr;
static ID3D11RenderTargetView* g_rtv = nullptr;
static UINT g_resizeW = 0, g_resizeH = 0;

static void CreateRenderTarget() {
    ID3D11Texture2D* back = nullptr;
    g_swapChain->GetBuffer(0, IID_PPV_ARGS(&back));
    g_device->CreateRenderTargetView(back, nullptr, &g_rtv);
    back->Release();
}

static void CleanupRenderTarget() {
    if (g_rtv) { g_rtv->Release(); g_rtv = nullptr; }
}

static bool CreateDeviceD3D(HWND hwnd) {
    DXGI_SWAP_CHAIN_DESC sd{};
    sd.BufferCount = 2;
    sd.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    sd.OutputWindow = hwnd;
    sd.SampleDesc.Count = 1;
    sd.Windowed = TRUE;
    // Flip model is required when hosted inside DXLog: the legacy blt model (DISCARD) presents
    // through the top-level window's DWM redirection surface, and that handshake hangs in
    // Present() when the top-level window belongs to another process (DXLog).
    sd.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    const D3D_FEATURE_LEVEL levels[] = {D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_10_0};
    D3D_FEATURE_LEVEL got;
    HRESULT hr = D3D11CreateDeviceAndSwapChain(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, levels, 2,
                                               D3D11_SDK_VERSION, &sd, &g_swapChain, &g_device, &got, &g_context);
    if (hr == DXGI_ERROR_UNSUPPORTED)  // e.g. remote desktop / VM without GPU
        hr = D3D11CreateDeviceAndSwapChain(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, 0, levels, 2,
                                           D3D11_SDK_VERSION, &sd, &g_swapChain, &g_device, &got, &g_context);
    if (FAILED(hr)) return false;
    CreateRenderTarget();
    return true;
}

static void CleanupDeviceD3D() {
    CleanupRenderTarget();
    if (g_swapChain) g_swapChain->Release();
    if (g_context) g_context->Release();
    if (g_device) g_device->Release();
}

static LRESULT WINAPI WndProc(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    if (ImGui_ImplWin32_WndProcHandler(hWnd, msg, wParam, lParam)) return true;
    switch (msg) {
        case WM_SIZE:
            if (wParam != SIZE_MINIMIZED) {
                g_resizeW = LOWORD(lParam);
                g_resizeH = HIWORD(lParam);
            }
            return 0;
        case WM_MOUSEACTIVATE:
            // When embedded as a child of DXLog, take focus on click so text input works.
            SetFocus(hWnd);
            return MA_ACTIVATE;
        case WM_SYSCOMMAND:
            if ((wParam & 0xfff0) == SC_KEYMENU) return 0;
            break;
        case WM_DESTROY:
            PostQuitMessage(0);
            return 0;
    }
    return DefWindowProcW(hWnd, msg, wParam, lParam);
}

// ------------------------------------------------------------------------------------------ UI

static void DrawRadio(BridgeClient& bridge, const DxlogState& st, int idx, double* qsyInput) {
    const RadioState& r = st.radios[idx];
    const int n = idx + 1;
    const bool focused = st.focusedRadio == n;

    ImGui::PushID(n);
    ImGui::PushStyleColor(ImGuiCol_ChildBg, focused ? ImVec4(0.13f, 0.20f, 0.30f, 1) : ImVec4(0.11f, 0.11f, 0.13f, 1));
    ImGui::PushStyleColor(ImGuiCol_Border, focused ? ImVec4(0.35f, 0.60f, 1.0f, 1) : ImVec4(0.25f, 0.25f, 0.28f, 1));
    ImGui::BeginChild("radio", ImVec2(0, 0), ImGuiChildFlags_Border);

    ImGui::TextDisabled("RADIO %d%s", n, focused ? "  (focus)" : "");
    ImGui::SameLine(ImGui::GetContentRegionAvail().x - 30);
    if (r.tx)
        ImGui::TextColored(ImVec4(1, 0.25f, 0.25f, 1), "TX");
    else
        ImGui::TextDisabled("RX");

    ImGui::SetWindowFontScale(2.0f);
    ImGui::Text("%.2f", r.freq);
    ImGui::SetWindowFontScale(1.0f);
    ImGui::Text("%sm  %s  VFO %s", r.band.c_str(), r.mode.c_str(), r.vfo.c_str());

    ImGui::Spacing();
    ImGui::SetNextItemWidth(ImGui::GetContentRegionAvail().x - 60);
    bool enter = ImGui::InputDouble("##qsy", qsyInput, 0, 0, "%.2f", ImGuiInputTextFlags_EnterReturnsTrue);
    ImGui::SameLine();
    if ((ImGui::Button("QSY", ImVec2(-1, 0)) || enter) && *qsyInput > 0) bridge.setFrequency(n, *qsyInput);

    ImGui::EndChild();
    ImGui::PopStyleColor(2);
    ImGui::PopID();
}

static void DrawUI(BridgeClient& bridge, int port) {
    static double qsy[2] = {0, 0};
    const DxlogState st = bridge.state();

    const ImGuiViewport* vp = ImGui::GetMainViewport();
    ImGui::SetNextWindowPos(vp->WorkPos);
    ImGui::SetNextWindowSize(vp->WorkSize);
    ImGui::Begin("panel", nullptr,
                 ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_NoMove | ImGuiWindowFlags_NoSavedSettings |
                     ImGuiWindowFlags_NoBringToFrontOnFocus);

    const float statusH = ImGui::GetFrameHeightWithSpacing();
    const float w = (ImGui::GetContentRegionAvail().x - ImGui::GetStyle().ItemSpacing.x) * 0.5f;
    const float h = ImGui::GetContentRegionAvail().y - statusH;

    ImGui::BeginChild("r1", ImVec2(w, h));
    DrawRadio(bridge, st, 0, &qsy[0]);
    ImGui::EndChild();
    ImGui::SameLine();
    ImGui::BeginChild("r2", ImVec2(0, h));
    DrawRadio(bridge, st, 1, &qsy[1]);
    ImGui::EndChild();

    if (bridge.connected())
        ImGui::TextColored(ImVec4(0.4f, 0.9f, 0.4f, 1), "DXLog connected");
    else
        ImGui::TextColored(ImVec4(0.9f, 0.6f, 0.2f, 1), "Waiting for DXLog bridge on 127.0.0.1:%d ...", port);
    if (!st.op.empty()) { ImGui::SameLine(); ImGui::TextDisabled("  op %s", st.op.c_str()); }
    const std::string err = bridge.lastError();
    if (!err.empty()) { ImGui::SameLine(); ImGui::TextColored(ImVec4(1, 0.4f, 0.4f, 1), "  %s", err.c_str()); }

    ImGui::End();
}

// ---------------------------------------------------------------------------------------- main

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE, PWSTR, int) {
    int port = 52100;
    HWND parent = nullptr;
    // wWinMain: the CRT fills __wargv (not __argv).
    for (int i = 1; i < __argc; ++i) {
        const wchar_t* a = __wargv[i];
        if (!wcscmp(a, L"--port") && i + 1 < __argc) port = _wtoi(__wargv[++i]);
        else if (!wcsncmp(a, L"--port=", 7)) port = _wtoi(a + 7);
        else if (!wcscmp(a, L"--parent") && i + 1 < __argc) parent = (HWND)(intptr_t)_wcstoi64(__wargv[++i], nullptr, 0);
    }

    ImGui_ImplWin32_EnableDpiAwareness();
    WNDCLASSEXW wc = {sizeof(wc), CS_CLASSDC, WndProc, 0, 0, hInst, nullptr, LoadCursor(nullptr, IDC_ARROW),
                      nullptr, nullptr, L"DXLogImGuiPanel", nullptr};
    RegisterClassExW(&wc);
    if (parent && !IsWindow(parent)) parent = nullptr;
    HWND hwnd;
    if (parent) {
        RECT rc;
        GetClientRect(parent, &rc);
        hwnd = CreateWindowW(wc.lpszClassName, L"DXLog ImGui Panel", WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS, 0, 0,
                             rc.right, rc.bottom, parent, nullptr, hInst, nullptr);
    } else {
        hwnd = CreateWindowW(wc.lpszClassName, L"DXLog ImGui Panel", WS_OVERLAPPEDWINDOW, 100, 100, 560, 300,
                             nullptr, nullptr, hInst, nullptr);
    }

    if (!CreateDeviceD3D(hwnd)) {
        CleanupDeviceD3D();
        UnregisterClassW(wc.lpszClassName, hInst);
        return 1;
    }
    ShowWindow(hwnd, parent ? SW_SHOWNA : SW_SHOWDEFAULT);
    UpdateWindow(hwnd);

    IMGUI_CHECKVERSION();
    ImGui::CreateContext();
    ImGuiIO& io = ImGui::GetIO();
    io.IniFilename = nullptr;
    ImGui::StyleColorsDark();
    const float dpi = ImGui_ImplWin32_GetDpiScaleForHwnd(hwnd);
    ImGui::GetStyle().ScaleAllSizes(dpi);
    io.FontGlobalScale = dpi;
    ImGui_ImplWin32_Init(hwnd);
    ImGui_ImplDX11_Init(g_device, g_context);

    auto bridge = std::make_unique<BridgeClient>(port);

    bool done = false;
    while (!done) {
        MSG msg;
        while (PeekMessage(&msg, nullptr, 0U, 0U, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessage(&msg);
            if (msg.message == WM_QUIT) done = true;
        }
        if (done) break;

        if (parent) {
            // Follow the DXLog panel: quit with it, and track its size (DXLog also resizes us).
            if (!IsWindow(parent)) break;
            RECT pr, mr;
            GetClientRect(parent, &pr);
            GetClientRect(hwnd, &mr);
            if (pr.right != mr.right || pr.bottom != mr.bottom)
                SetWindowPos(hwnd, nullptr, 0, 0, pr.right, pr.bottom, SWP_NOZORDER | SWP_NOACTIVATE);
        }

        if (g_resizeW != 0 && g_resizeH != 0) {
            CleanupRenderTarget();
            g_swapChain->ResizeBuffers(0, g_resizeW, g_resizeH, DXGI_FORMAT_UNKNOWN, 0);
            g_resizeW = g_resizeH = 0;
            CreateRenderTarget();
        }

        ImGui_ImplDX11_NewFrame();
        ImGui_ImplWin32_NewFrame();
        ImGui::NewFrame();
        DrawUI(*bridge, port);
        ImGui::Render();

        const float clear[4] = {0.09f, 0.09f, 0.11f, 1.0f};
        g_context->OMSetRenderTargets(1, &g_rtv, nullptr);
        g_context->ClearRenderTargetView(g_rtv, clear);
        ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());
        g_swapChain->Present(1, 0);  // vsync: keeps CPU low next to a busy contest logger
    }

    bridge.reset();
    ImGui_ImplDX11_Shutdown();
    ImGui_ImplWin32_Shutdown();
    ImGui::DestroyContext();
    CleanupDeviceD3D();
    if (IsWindow(hwnd)) DestroyWindow(hwnd);
    UnregisterClassW(wc.lpszClassName, hInst);
    return 0;
}
