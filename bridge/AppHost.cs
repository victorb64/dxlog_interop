using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DXLogBridge
{
    /// <summary>
    /// Launches an external GUI process and embeds its window in <see cref="Panel"/> so it
    /// behaves like a native DXLog window: it moves, resizes and closes with the DXLog form.
    ///
    /// Two ways to embed:
    ///  1. Preferred: the app creates its window as a WS_CHILD of the panel. "{parent}" in the
    ///     argument string is replaced by the panel HWND; we then find the child and size it.
    ///     Required for DirectX apps: re-parenting a window that already owns a DXGI swap chain
    ///     into another process hangs Present() (DwmpDxGetWindowSharedSurface).
    ///  2. Fallback: wait for the app's top-level main window and SetParent() it into the panel.
    /// </summary>
    internal sealed class AppHost : IDisposable
    {
        public readonly Panel Panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 24, 28) };
        readonly Label _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Gainsboro };
        readonly Timer _attachTimer = new Timer { Interval = 100 };
        Process _proc;
        IntPtr _child;
        DateTime _deadline;
        bool _embed;

        public AppHost()
        {
            Panel.Controls.Add(_status);
            Panel.Resize += (s, e) => FitChild();
            _attachTimer.Tick += (s, e) =>
            {
                // Never let an exception escape into DXLog's message loop.
                try { TryAttach(); }
                catch (Exception ex) { _attachTimer.Stop(); Log.Error("attach", ex); ShowError("Embedding failed: " + ex.Message); }
            };
        }

        public void ShowError(string message)
        {
            _status.Visible = true;
            _status.ForeColor = Color.Salmon;
            _status.Text = message;
        }

        public void Start(string exe, string args, bool embed)
        {
            _embed = embed;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                _status.Text = "App not found:\n" + exe + "\n\nBuild it, or fix the path in\n" +
                               Path.Combine(BridgeConfig.Folder, "DXLogBridge.ini");
                return;
            }

            _status.Text = "Starting " + Path.GetFileName(exe) + "…";
            args = args.Replace("{parent}", embed ? Panel.Handle.ToInt64().ToString() : "0");
            _proc = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe),
            });
            Log.Write($"started {exe} {args} (pid {_proc.Id})");
            if (!embed) { _status.Text = "Running in its own window."; return; }

            _deadline = DateTime.UtcNow.AddSeconds(20);
            _attachTimer.Start();
        }

        void TryAttach()
        {
            if (_proc == null || _proc.HasExited || DateTime.UtcNow > _deadline)
            {
                _attachTimer.Stop();
                if (_child == IntPtr.Zero)
                {
                    _status.Text = "App window did not appear.";
                    Log.Write("attach failed: " + (_proc == null ? "no process" : _proc.HasExited ? $"process exited (code {_proc.ExitCode})" : "timeout"));
                }
                return;
            }
            // 1. Did the app create its window directly inside our panel?
            var hwnd = FindChildOfProcess(Panel.Handle, _proc.Id);
            if (hwnd != IntPtr.Zero)
            {
                Adopt(hwnd, "child window");
                return;
            }

            // 2. Otherwise re-parent its top-level main window.
            _proc.Refresh();
            hwnd = _proc.MainWindowHandle;
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return;

            long style = GetStyle(hwnd);
            style &= ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU);
            style |= WS_CHILD | WS_VISIBLE;
            SetStyle(hwnd, style);
            SetParent(hwnd, Panel.Handle);
            Adopt(hwnd, "re-parented top-level window");
        }

        void Adopt(IntPtr hwnd, string how)
        {
            _attachTimer.Stop();
            _child = hwnd;
            _status.Visible = false;
            FitChild();
            Log.Write($"embedded {how} 0x{hwnd.ToInt64():X}");

        }

        static IntPtr FindChildOfProcess(IntPtr parent, int pid)
        {
            for (var h = GetWindow(parent, GW_CHILD); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
            {
                GetWindowThreadProcessId(h, out uint owner);
                if (owner == pid) return h;
            }
            return IntPtr.Zero;
        }

        void FitChild()
        {
            if (_child == IntPtr.Zero) return;
            SetWindowPos(_child, IntPtr.Zero, 0, 0, Panel.ClientSize.Width, Panel.ClientSize.Height,
                         SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        }

        public void Dispose()
        {
            _attachTimer.Stop();
            if (_proc == null) return;
            try
            {
                if (!_proc.HasExited)
                {
                    if (_child != IntPtr.Zero) PostMessage(_child, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    else _proc.CloseMainWindow();
                    if (!_proc.WaitForExit(2000)) _proc.Kill();
                }
            }
            catch { }
            _proc.Dispose();
            _proc = null;
        }

        // ---------------------------------------------------------------- Win32

        const int GWL_STYLE = -16;
        const long WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_POPUP = 0x80000000L,
                   WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000,
                   WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000;
        const uint SWP_NOZORDER = 0x0004, SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;
        const uint WM_CLOSE = 0x0010;

        const uint GW_HWNDNEXT = 2, GW_CHILD = 5;
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        // GetWindowLongPtr only exists as an export on 64-bit user32; DXLog runs 32-bit.
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong32(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] static extern IntPtr GetWindowLong64(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong32(IntPtr h, int i, int v);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] static extern IntPtr SetWindowLong64(IntPtr h, int i, IntPtr v);

        // Window styles are 32-bit values; keep them in a long and never round-trip through
        // IntPtr on 32-bit (new IntPtr(0x80000000L) throws OverflowException there).
        static long GetStyle(IntPtr h) =>
            IntPtr.Size == 8 ? GetWindowLong64(h, GWL_STYLE).ToInt64() & 0xFFFFFFFFL
                             : unchecked((uint)GetWindowLong32(h, GWL_STYLE));
        static void SetStyle(IntPtr h, long style)
        {
            if (IntPtr.Size == 8) SetWindowLong64(h, GWL_STYLE, new IntPtr(style));
            else SetWindowLong32(h, GWL_STYLE, unchecked((int)(uint)style));
        }
    }
}
