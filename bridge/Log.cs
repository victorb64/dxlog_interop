using System;
using System.IO;

namespace DXLogBridge
{
    /// <summary>Appends to DXLogBridge.log next to the DLL. Never throws.</summary>
    internal static class Log
    {
        static readonly object Gate = new object();

        public static void Write(string msg)
        {
            try
            {
                lock (Gate)
                    File.AppendAllText(Path.Combine(BridgeConfig.Folder, "DXLogBridge.log"),
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}{Environment.NewLine}");
            }
            catch { }
        }

        public static void Error(string where, Exception ex) => Write($"ERROR {where}: {ex}");
    }
}
