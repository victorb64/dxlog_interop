# DXLog.net plugin panels (ImGui + Electron)

Add your own windows ("pages") to DXLog.net, written in **C++/Dear ImGui** or **Electron/HTML**,
the same way custom forms (e.g. an amplifier controller) appear inside DXLog.

![Electron and ImGui panels running inside DXLog](docs/screenshots/both-panels.png)

| ImGui panel | Electron panel |
|---|---|
| ![ImGui panel inside DXLog](docs/screenshots/imgui-panel.png) | ![Electron panel inside DXLog](docs/screenshots/electron-panel.png) |

```
bridge/          C# DXLog custom form (DXLogBridge.dll). This is the plugin DXLog loads.
imgui-panel/     C++ Dear ImGui app (Win32 + DX11), embedded inside a DXLog window
electron-panel/  Electron app, embedded inside a DXLog window
dxlog-app/       DXLog 2.6.40 admin-extracted from the MSI (local test copy, not installed)
```

## How it works

DXLog only loads .NET plugins, so the plugin is a thin C# bridge and your UI runs as its own process:

```
DXLog.net.exe (32-bit, .NET 4.8)
 └─ CustomForms\DXLogBridge.dll
     ├─ "ImGui Panel" / "Electron Panel" windows: start the app, embed its window in the DXLog window
     └─ TCP 127.0.0.1:52100, newline-delimited JSON
           ├─ state → app   (on connect + whenever freq/band/mode/TX/focus changes)
           └─ cmd   ← app   (e.g. set frequency)
```

The panels show up under DXLog's **Custom** menu (*ImGui Panel*, *Electron Panel*, *Bridge (feed only)*).
They move, resize, and close with DXLog like any built-in window.
*Bridge (feed only)* runs just the TCP feed for apps you start yourself (dev mode, web UI, remote control).

### Protocol

```jsonc
// bridge → app
{"type":"state","focusedRadio":1,"activeRadio":1,"txRadio":1,"operator":"",
 "radios":[{"radio":1,"freq":28400.0,"band":"10","mode":"CW","vfo":"A","tx":false},
           {"radio":2,"freq":28000.0,"band":"10","mode":"CW","vfo":"A","tx":false}]}
{"type":"error","message":"unknown cmd: foo"}

// app → bridge   (freq in kHz)
{"cmd":"getState"}
{"cmd":"setFreq","radio":1,"vfo":"A","freq":14025.0}
```

To add a command, add a `case` in `BridgeServer.Execute` (`bridge/BridgeServer.cs`). It runs on DXLog's UI
thread with access to `ContestData` and `FrmMain`, e.g. `SendKeyCommand`, `SetCallFrequency`.
To add state, extend `BridgeServer.BuildState`.

## Build

| Part | Command | Output |
|---|---|---|
| bridge | `cd bridge && dotnet build -c Release` | `DXLogBridge.dll`, auto-copied to `<DXLog>\CustomForms` |
| imgui-panel | `cmake -S imgui-panel -B imgui-panel/build -G "Visual Studio 17 2022" -A x64` then `cmake --build imgui-panel/build --config Release` | `imgui-panel/build/Release/dxlog_imgui_panel.exe` |
| electron-panel | `cd electron-panel && npm install` | `node_modules/electron/dist/electron.exe` |

- The bridge builds against `dxlog-app\PFiles\DXLog.net` by default. For a real install use
  `dotnet build -c Release -p:DXLogDir="C:\Program Files (x86)\DXLog.net"`. **Close DXLog first**, because it locks the DLL.
- ImGui is fetched by CMake (v1.91.5). To use a local copy, pass `-DIMGUI_DIR=C:/dev/imgui`.
- App paths and the port are set in `CustomForms\DXLogBridge.ini`. Relative paths resolve from that folder.

## Run / develop

1. Start `dxlog-app\PFiles\DXLog.net\DXLog.net.exe`, open or create a contest.
2. **Custom → ImGui Panel** or **Custom → Electron Panel**.
3. For UI work without restarting DXLog, open **Custom → Bridge (feed only)** and run the app standalone:
   - `imgui-panel\build\Release\dxlog_imgui_panel.exe --port 52100`
   - `cd electron-panel && npm start`

   Rebuilding an app only needs that panel closed and reopened. Rebuilding the bridge needs DXLog restarted.
4. Diagnostics: `CustomForms\DXLogBridge.log`.

## DXLog custom-form rules (2.6.x, found by inspecting DXLog.net.exe)

These aren't documented anywhere; each one cost a failed attempt:

- The DLL goes in `<DXLog>\CustomForms\` (DXLog also scans `%APPDATA%\DXLog.net\CustomForms\`).
- The class must **directly** inherit `DXLog.net.KForm`, because DXLog checks `BaseType.Name == "KForm"`.
- The class must be in **`namespace DXLog.net`**. DXLog resolves it as `GetType("DXLog.net." + ClassName)`.
- It needs `public static string CusWinName` (menu text) and `public static int CusFormID` (unique; used for saved layout).
- It needs a public constructor taking `(ContestData)`.
- It must **override `InitializeLayout()`**. The base implementation throws `"Not implemented yet!"`, and when the open fails
  DXLog's main window is left hidden (its `SuspendDrawing` never gets resumed).
- `Form.Load` never fires. DXLog shows custom windows with native `ShowWindow`, so use `HandleCreated`.
- DXLog is 32-bit. Don't round-trip window styles through `IntPtr` (`new IntPtr(0x80000000L)` overflows).

## Embedding notes

- **DirectX apps must create their window as a child of the panel** (the bridge passes `--parent <hwnd>`) and use a
  **flip-model** swap chain. Re-parenting a window that already has a swap chain, or using the old blt model, hangs `Present()`
  because DXLog's top-level window belongs to another, 32-bit process.
- Electron can't be created as a child of a foreign window, so the bridge re-parents its frameless top-level window
  (`--embedded`). Chromium handles that fine.
- Frequencies are in kHz. `setFreq` uses `FrmMain.SetFrequency`, which updates DXLog's own state and band and also sends CAT to the rig.
