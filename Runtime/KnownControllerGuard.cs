using System.Diagnostics;

namespace FanControl.GigabyteWaterforce.Runtime;

internal static class KnownControllerGuard
{
    public static void EnsureAbsent()
    {
        foreach (string name in new[] { "GCC", "AorusLcdService", "RGBFusion", "SignalRgb", "OpenRGB" })
        {
            var processes = Process.GetProcessesByName(name);
            try { if (processes.Length != 0) throw new InvalidOperationException("Competing cooler controller: " + name); }
            finally { foreach (var process in processes) process.Dispose(); }
        }
    }
}
