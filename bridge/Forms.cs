using System;
using System.Drawing;
using System.Windows.Forms;
using DXLogBridge;

// DXLog's loader rules (DXLog.net 2.6.x, FrmMain.InitializeCustomForms / openForm):
//   * DLL in <DXLog>\CustomForms; openForm() resolves the class as
//     Assembly.LoadFrom(dll).GetType("DXLog.net." + ClassName)  -> namespace MUST be DXLog.net
//   * public class whose DIRECT base class is named "KForm"  (so no shared base class here)
//   * public static string CusWinName  -> name shown in DXLog's "Custom" menu
//   * public static int    CusFormID   -> unique id, used to save the window layout
//   * public constructor (ContestData) -> DXLog passes its ContestData instance
//   * override InitializeLayout()      -> the base implementation throws

namespace DXLog.net
{
    /// <summary>Hosts the Dear ImGui panel (imgui-panel/) inside DXLog.</summary>
    public class FrmImGuiPanel : KForm
    {
        public static string CusWinName => "ImGui Panel";
        public static int CusFormID => 52101;

        public FrmImGuiPanel() { }

        // Required: KForm.InitializeLayout() throws "Not implemented yet!" and DXLog calls it after construction.
        public override void InitializeLayout() { }

        public FrmImGuiPanel(ContestData cdata)
        {
            PanelSetup.Attach(this, cdata, CusWinName, (cfg, port) =>
                (cfg.ImGuiExe, $"--port {port}" + (cfg.Embed ? " --parent {parent}" : "")));
        }
    }

    /// <summary>Hosts the Electron panel (electron-panel/) inside DXLog.</summary>
    public class FrmElectronPanel : KForm
    {
        public static string CusWinName => "Electron Panel";
        public static int CusFormID => 52102;

        public FrmElectronPanel() { }

        // Required: KForm.InitializeLayout() throws "Not implemented yet!" and DXLog calls it after construction.
        public override void InitializeLayout() { }

        public FrmElectronPanel(ContestData cdata)
        {
            PanelSetup.Attach(this, cdata, CusWinName, (cfg, port) =>
                (cfg.ElectronExe, $"\"{cfg.ElectronApp}\" --port={port}" + (cfg.Embed ? " --embedded" : "")));
        }
    }

    /// <summary>
    /// Headless option: a tiny DXLog window that only runs the JSON feed, for apps you start
    /// yourself (an Electron app in dev mode, a web dashboard, a remote-control server, etc.).
    /// </summary>
    public class FrmBridgeOnly : KForm
    {
        public static string CusWinName => "Bridge (feed only)";
        public static int CusFormID => 52100;

        public FrmBridgeOnly() { }

        // Required: KForm.InitializeLayout() throws "Not implemented yet!" and DXLog calls it after construction.
        public override void InitializeLayout() { }

        public FrmBridgeOnly(ContestData cdata)
        {
            Text = CusWinName;
            ClientSize = new Size(260, 60);
            var label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
            Controls.Add(label);
            try
            {
                var server = BridgeServer.Acquire(cdata);
                var t = new Timer { Interval = 1000 };
                t.Tick += (s, e) => label.Text = $"tcp://127.0.0.1:{server.Port}\n{server.ClientCount} client(s)";
                t.Start();
                label.Text = $"tcp://127.0.0.1:{server.Port}";
                bool cleaned = false;
                void Cleanup() { if (cleaned) return; cleaned = true; t.Dispose(); BridgeServer.Release(); }
                FormClosed += (s, e) => Cleanup();
                Disposed += (s, e) => Cleanup();
            }
            catch (Exception ex)
            {
                Log.Error(CusWinName, ex);
                label.Text = "Bridge failed: " + ex.Message;
            }
        }
    }
}

namespace DXLogBridge
{
    using DXLog.net;

    /// <summary>Shared wiring for the forms that host an external app window.</summary>
    internal static class PanelSetup
    {
        public static void Attach(KForm form, ContestData cdata, string name,
                                  Func<BridgeConfig, int, (string exe, string args)> command)
        {
            TraceExceptionsBriefly(name);
            var host = new AppHost();
            form.Text = name;
            form.ClientSize = new Size(520, 300);
            form.Controls.Add(host.Panel);

            try
            {
                var server = BridgeServer.Acquire(cdata);
                var cfg = BridgeConfig.Load();
                var (exe, args) = command(cfg, server.Port);
                Log.Write($"{name}: created, port {server.Port}, exe '{exe}', embed={cfg.Embed}");

                // Not Form.Load: DXLog shows custom windows via native ShowWindow
                // (FrmMain.ShowInactiveTopmost), so WinForms never raises Load for them.
                bool started = false;
                form.HandleCreated += (s, e) =>
                {
                    if (started) return; // handle can be re-created (style changes)
                    started = true;
                    form.BeginInvoke((Action)(() =>
                    {
                        try { host.Start(exe, args, cfg.Embed); }
                        catch (Exception ex) { Log.Error(name + " start", ex); host.ShowError(ex.Message); }
                    }));
                };
                bool cleaned = false;
                void Cleanup()
                {
                    if (cleaned) return;
                    cleaned = true;
                    host.Dispose();
                    BridgeServer.Release();
                    Log.Write($"{name}: closed");
                }
                form.FormClosed += (s, e) => Cleanup();
                form.Disposed += (s, e) => Cleanup();
            }
            catch (Exception ex)
            {
                Log.Error(name, ex);
                host.ShowError(ex.Message);
            }
        }

        /// <summary>
        /// DXLog swallows errors raised while it opens a custom window. Log every first-chance
        /// exception for a few seconds after a panel is created so failures are diagnosable.
        /// </summary>
        static void TraceExceptionsBriefly(string name)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> h = null;
            h = (s, e) =>
            {
                if (DateTime.UtcNow > until) { AppDomain.CurrentDomain.FirstChanceException -= h; return; }
                Log.Write($"{name}: first-chance {e.Exception.GetType().Name}: {e.Exception.Message}\n{Environment.StackTrace}");
            };
            AppDomain.CurrentDomain.FirstChanceException += h;
        }
    }
}
