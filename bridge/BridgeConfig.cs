using System;
using System.Collections.Generic;
using System.IO;

namespace DXLogBridge
{
    /// <summary>Reads DXLogBridge.ini (key=value) from the folder containing DXLogBridge.dll.</summary>
    internal sealed class BridgeConfig
    {
        public int Port = 52100;
        public bool Embed = true;
        public string ImGuiExe = "";
        public string ElectronExe = "";
        public string ElectronApp = "";

        public static string Folder => Path.GetDirectoryName(typeof(BridgeConfig).Assembly.Location);

        public static BridgeConfig Load()
        {
            var cfg = new BridgeConfig();
            var path = Path.Combine(Folder, "DXLogBridge.ini");
            if (!File.Exists(path)) return cfg;

            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                int eq = line.IndexOf('=');
                if (eq > 0) kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }

            if (kv.TryGetValue("port", out var p) && int.TryParse(p, out var port)) cfg.Port = port;
            if (kv.TryGetValue("embed", out var e)) cfg.Embed = !e.Equals("false", StringComparison.OrdinalIgnoreCase) && e != "0";
            if (kv.TryGetValue("imgui.exe", out var ie)) cfg.ImGuiExe = Resolve(ie);
            if (kv.TryGetValue("electron.exe", out var ee)) cfg.ElectronExe = Resolve(ee);
            if (kv.TryGetValue("electron.app", out var ea)) cfg.ElectronApp = Resolve(ea);
            return cfg;
        }

        static string Resolve(string p) =>
            Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Folder, p));
    }
}
