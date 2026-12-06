using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;

internal static class CoolingTestSafety
{
    internal static void EnsureNoCompetingControllers()
    {
        foreach (string name in new[] { "GCC", "AorusLcdService", "RGBFusion", "SignalRgb", "OpenRGB" })
        {
            var processes = System.Diagnostics.Process.GetProcessesByName(name);
            try
            {
                if (processes.Length != 0) throw new InvalidOperationException("Competing cooling controller is running: " + name);
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
    }

    // Read-only preflight; never substitutes a temperature or changes an abort threshold.
    internal static CpuSnapshot WaitForStableCpu(Func<CpuSnapshot> readCpu, CancellationToken cancellation,
        Action<object> record, Action<CancellationToken> wait)
    {
        var window = new Queue<CpuSnapshot>();
        // Up to 20 one-second observations; the caller's 20-second cancellation budget is authoritative.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sample = readCpu(); ValidateCpu(sample);
            record(new { kind = "cpu-preflight", timestamp = DateTimeOffset.UtcNow, cpu = sample });
            if (sample.Temperature.Celsius >= 65) window.Clear();
            else
            {
                window.Enqueue(sample);
                if (window.Count > 5) window.Dequeue();
                if (window.Count == 5 && window.Max(s => s.Temperature.Celsius) - window.Min(s => s.Temperature.Celsius) <= 3)
                    return sample; // Baseline is the most recent real reading, not a maximum or fabricated value.
            }
            if (attempt < 19) wait(cancellation);
        }
        throw new InvalidOperationException("CPU did not stabilize: need five sub-65C readings within a 3C range. No cooling writes permitted.");
    }

    internal static string[] RunFaults(CpuSnapshot baselineCpu, X2Rpm baselineRpm, CpuSnapshot cpu, X2Rpm rpm,
        double pumpFraction, int maximumPump, int maximumFan)
    {
        var faults = new List<string>();
        if (cpu.Temperature.Celsius > 75) faults.Add($"CPU {cpu.Temperature.Celsius:F2}C exceeds 75C");
        float rise = cpu.Temperature.Celsius - baselineCpu.Temperature.Celsius;
        if (rise > 10) faults.Add($"CPU rise {rise:F2}C above baseline {baselineCpu.Temperature.Celsius:F2}C exceeds 10C");
        double minimumPump = Math.Max(2500, baselineRpm.Pump * pumpFraction);
        if (rpm.Pump < minimumPump) faults.Add($"Pump {rpm.Pump} RPM below {minimumPump:F0} RPM threshold");
        if (rpm.Pump > maximumPump) faults.Add($"Pump {rpm.Pump} RPM exceeds {maximumPump} RPM threshold");
        if (rpm.Fan < 750) faults.Add($"Fan {rpm.Fan} RPM below 750 RPM threshold");
        if (rpm.Fan > maximumFan) faults.Add($"Fan {rpm.Fan} RPM exceeds {maximumFan} RPM threshold");
        return faults.ToArray();
    }

    public static void ValidateOriginal(X2Configuration original)
        => X2ReviewedProfile.ValidateOriginal(original);

    public static void ValidateCpu(CpuSnapshot cpu)
    {
        var now = DateTimeOffset.UtcNow;
        if (!float.IsFinite(cpu.Temperature.Celsius) || cpu.Temperature.Celsius <= 0 || cpu.Temperature.Celsius > 110
            || string.IsNullOrWhiteSpace(cpu.Temperature.SensorId) || cpu.Temperature.ObservedAt > now
            || now - cpu.Temperature.ObservedAt > TimeSpan.FromSeconds(3))
            throw new InvalidOperationException("CPU temperature is missing, invalid or stale.");
    }
}
