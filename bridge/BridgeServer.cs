using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DXLog.net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DXLogBridge
{
    /// <summary>
    /// Process-wide singleton: TCP server on 127.0.0.1 that streams DXLog radio state as
    /// newline-delimited JSON and executes commands sent back by clients.
    /// Shared by every bridge window; started by the first one, stopped by the last.
    ///
    /// Server -> client:  {"type":"state", ...}   (on connect and whenever something changes)
    /// Client -> server:  {"cmd":"setFreq","radio":1,"vfo":"A","freq":14025.0}   (kHz)
    ///                    {"cmd":"getState"}
    /// </summary>
    internal sealed class BridgeServer
    {
        static BridgeServer _instance;
        static int _refCount;

        public static BridgeServer Acquire(ContestData cdata)
        {
            if (_instance == null)
            {
                _instance = new BridgeServer(cdata, BridgeConfig.Load().Port);
                _instance.Start();
            }
            _refCount++;
            return _instance;
        }

        public static void Release()
        {
            if (--_refCount > 0 || _instance == null) return;
            _instance.Stop();
            _instance = null;
        }

        readonly ContestData _cdata;
        readonly int _port;
        readonly List<Client> _clients = new List<Client>();
        readonly SynchronizationContext _ui;
        TcpListener _listener;
        System.Windows.Forms.Timer _poll;
        string _lastState = "";

        public int Port => _port;
        public int ClientCount { get { lock (_clients) return _clients.Count; } }

        BridgeServer(ContestData cdata, int port)
        {
            _cdata = cdata;
            _port = port;
            // Created from a form constructor, so this is DXLog's UI thread.
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        }

        void Start()
        {
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Start();
            Log.Write($"bridge listening on 127.0.0.1:{_port}");
            new Thread(AcceptLoop) { IsBackground = true, Name = "DXLogBridge.Accept" }.Start();

            // Poll on the UI thread: ContestData is not thread-safe and polling catches every
            // change (freq, mode, TX, focus) without depending on which events DXLog raises when.
            _poll = new System.Windows.Forms.Timer { Interval = 100 };
            _poll.Tick += (s, e) => PublishIfChanged();
            _poll.Start();

            _cdata.FocusedRadioChanged += PublishIfChanged;
            _cdata.RadioTXStatusChanged += OnRadioEvent;
        }

        void Stop()
        {
            _cdata.FocusedRadioChanged -= PublishIfChanged;
            _cdata.RadioTXStatusChanged -= OnRadioEvent;
            _poll?.Stop();
            _poll?.Dispose();
            try { _listener?.Stop(); } catch { }
            lock (_clients)
            {
                foreach (var c in _clients) c.Close();
                _clients.Clear();
            }
        }

        void OnRadioEvent(int radio) => _ui.Post(_ => PublishIfChanged(), null);

        // ---------------------------------------------------------------- state

        JObject BuildState()
        {
            JObject Radio(int n) => n == 1
                ? new JObject
                {
                    ["radio"] = 1,
                    ["freq"] = _cdata.Radio1_ActiveFreq,
                    ["band"] = _cdata.Radio1_ActiveBand,
                    ["mode"] = _cdata.Radio1_ActiveMode,
                    ["vfo"] = _cdata.Radio1_ActiveVFO,
                    ["tx"] = _cdata.Radio1_TXStatus,
                }
                : new JObject
                {
                    ["radio"] = 2,
                    ["freq"] = _cdata.Radio2_ActiveFreq,
                    ["band"] = _cdata.Radio2_ActiveBand,
                    ["mode"] = _cdata.Radio2_ActiveMode,
                    ["vfo"] = _cdata.Radio2_ActiveVFO,
                    ["tx"] = _cdata.Radio2_TXStatus,
                };

            return new JObject
            {
                ["type"] = "state",
                ["focusedRadio"] = _cdata.FocusedRadio,
                ["activeRadio"] = _cdata.ActiveRadio,
                ["txRadio"] = _cdata.TXOnRadio,
                ["operator"] = _cdata.ActiveOperator ?? "",
                ["radios"] = new JArray(Radio(1), Radio(2)),
            };
        }

        void PublishIfChanged()
        {
            string json;
            try { json = BuildState().ToString(Formatting.None); }
            catch { return; } // contest not fully loaded yet
            if (json == _lastState) return;
            _lastState = json;
            Broadcast(json);
        }

        void Broadcast(string line)
        {
            Client[] snapshot;
            lock (_clients) snapshot = _clients.ToArray();
            foreach (var c in snapshot)
                if (!c.Send(line)) Remove(c);
        }

        void Remove(Client c)
        {
            lock (_clients) _clients.Remove(c);
            c.Close();
        }

        // ---------------------------------------------------------------- networking

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient tcp;
                try { tcp = _listener.AcceptTcpClient(); }
                catch { return; } // listener stopped

                var c = new Client(tcp);
                Log.Write("client connected " + tcp.Client.RemoteEndPoint);
                lock (_clients) _clients.Add(c);
                if (_lastState.Length > 0) c.Send(_lastState);
                new Thread(() => ReadLoop(c)) { IsBackground = true, Name = "DXLogBridge.Client" }.Start();
            }
        }

        void ReadLoop(Client c)
        {
            try
            {
                string line;
                while ((line = c.Reader.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    JObject msg;
                    try { msg = JObject.Parse(line); }
                    catch { c.Send(Error("invalid json")); continue; }
                    // All DXLog calls happen on its UI thread.
                    _ui.Post(_ => Execute(c, msg), null);
                }
            }
            catch { }
            Remove(c);
        }

        void Execute(Client c, JObject msg)
        {
            var cmd = (string)msg["cmd"];
            try
            {
                switch (cmd)
                {
                    case "getState":
                        c.Send(BuildState().ToString(Formatting.None));
                        break;

                    case "setFreq":
                        {
                            int radio = (int?)msg["radio"] ?? _cdata.FocusedRadio;
                            string vfo = (string)msg["vfo"] ?? "A";
                            double freq = (double)msg["freq"];
                            var main = MainForm;
                            if (main == null) { c.Send(Error("DXLog main window not found")); break; }
                            // SetFrequency updates DXLog's own freq/band (works without a rig)
                            // and then sends the CAT command (SetCATFrequency) to the radio.
                            main.SetFrequency((decimal)freq, radio, vfo);
                            break;
                        }

                    default:
                        c.Send(Error("unknown cmd: " + cmd));
                        break;
                }
            }
            catch (Exception ex)
            {
                c.Send(Error(cmd + ": " + ex.Message));
            }
        }

        static FrmMain MainForm => Application.OpenForms.OfType<FrmMain>().FirstOrDefault();

        static string Error(string text) =>
            new JObject { ["type"] = "error", ["message"] = text }.ToString(Formatting.None);

        sealed class Client
        {
            readonly TcpClient _tcp;
            readonly StreamWriter _writer;
            public readonly StreamReader Reader;

            public Client(TcpClient tcp)
            {
                _tcp = tcp;
                _tcp.NoDelay = true;
                var s = tcp.GetStream();
                Reader = new StreamReader(s, new UTF8Encoding(false));
                _writer = new StreamWriter(s, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            }

            public bool Send(string line)
            {
                try { lock (_writer) _writer.WriteLine(line); return true; }
                catch { return false; }
            }

            public void Close()
            {
                try { _tcp.Close(); } catch { }
            }
        }
    }
}
