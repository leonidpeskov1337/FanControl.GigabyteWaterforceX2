using System.Text.Json;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using HidSharp;

internal static class Pump2500ProbeCommand
{
    public static void Run(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--approve-live-pump2500-probe") { options.Add(args[i], "true"); continue; }
            if (args[i] is not ("--bench-token" or "--cpu-sensor" or "--fancontrol-directory" or "--log") || i + 1 >= args.Length)
                throw new ArgumentException("Unknown/incomplete pump2500 option: " + args[i]);
            options.Add(args[i], args[++i]);
        }
        if (!options.ContainsKey("--approve-live-pump2500-probe"))
        {
            Console.WriteLine("PLAN ONLY; no IPC, HID, log file or cooling access. One isolated pump2500 probe, no fan/E0/B6 writes.");
            Console.WriteLine("Stable CPU preflight; originalICE2.0 Quiet/Balanced profile; fan1000..1300 and pump2900..3100 baseline.");
            Console.WriteLine("Source-backed pump E5 Customized + E6 flat2500 at0/30/50/65C. Ten samples within12sec; CPU75/+10C, pump2500..3300, fan750..1600 guards.");
            Console.WriteLine("Final3 pump readings within10% of2500 and at least100 below baseline. Restore Balanced and original pump curve, verify full original profile and settled RPM. Any fault stops without retry.");
            Console.WriteLine("Live requires fresh approval, acknowledged bench token, genuine CPU sensor and a new log path. No2800/3000 targets or plugin installation.");
            return;
        }
        if (!options.TryGetValue("--bench-token", out string? tokenText)
            || !options.TryGetValue("--cpu-sensor", out string? sensor)
            || !options.TryGetValue("--log", out string? path))
            throw new ArgumentException("Live probe requires --bench-token, --cpu-sensor and --log.");
        var token = X2BenchObserver.ParseToken(tokenText);
        void CheckObserver() { X2BenchObserver.RequirePaused(token); CoolingTestSafety.EnsureNoCompetingControllers(); }
        CheckObserver(); // Before CPU IPC, HID, or any cooling-capable session.
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        void Record(object value) => output.WriteLine(JsonSerializer.Serialize(value));
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            var cpu = new FanControlIpcReader(options.GetValueOrDefault("--fancontrol-directory", @"C:\Program Files (x86)\FanControl"), sensor);
            var devices = DeviceList.Local.GetHidDevices(0x0414, 0x7A5E).ToArray();
            if (devices.Length != 1) throw new IOException("Expected exactly one X II device.");
            var transport = new HidReportTransport(devices[0]);
            X2Session session;
            try { session = new(transport, allowPump2500Probe: true); } catch { transport.Dispose(); throw; }
            using (session)
            {
                session.Report += (direction, bytes) => Record(new { kind = "report", timestamp = DateTimeOffset.UtcNow, direction, length = bytes.Length, hex = Convert.ToHexString(bytes) });
                var original = session.ReadConfiguration(stop.Token);
                Record(new { kind = "pump2500-original", timestamp = DateTimeOffset.UtcNow, original });
                Pump2500Probe.Run(session, original, cpu, stop.Token, Record, CheckObserver);
            }
        }
        catch (Exception ex)
        {
            Record(new { kind = "pump2500-command-failed", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
            Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1;
        }
        finally { Console.CancelKeyPress -= handler; }
    }
}
