using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;

internal static class RemainingControlTest
{
    public static void EnsureLiveAllowed() => throw new NotSupportedException(
        "Remaining fan group is blocked after the captured 947-RPM abort at2400. No automatic retry or pump continuation; review the transition before another fan group.");

    public static void Run(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action checkObserver)
    {
        EnsureLiveAllowed();
        CoolingTestSafety.ValidateOriginal(original);
        foreach (int target in new[] { 2000, 2400 })
        {
            record(new { kind = "remaining-group-phase", timestamp = DateTimeOffset.UtcNow, phase = "fan", targetRpm = target });
            FanTest.RunReviewedHigherPoint(session, original, cpu, cancellation, record, target, checkObserver);
            ObserveRestoration(session, original, cpu, cancellation, record, checkObserver);
        }
        record(new { kind = "remaining-group-phase", timestamp = DateTimeOffset.UtcNow, phase = "pump-turbo" });
        PumpTest.Run(session, original, cpu, cancellation, record, checkObserver, requireSettledResponse: true);
        ObserveRestoration(session, original, cpu, cancellation, record, checkObserver);
        record(new { kind = "remaining-group-complete", timestamp = DateTimeOffset.UtcNow });
    }

    internal static void ObserveRestoration(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action checkObserver)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        WaitForRestoration(() =>
        {
            checkObserver(); CoolingTestSafety.EnsureNoCompetingControllers();
            var temperature = cpu.Read(limit.Token);
            var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: limit.Token));
            var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: limit.Token));
            if (modes.Fan != original.FanMode || modes.Pump != original.PumpMode) throw new IOException("Restored modes changed during settling.");
            return (temperature, rpm);
        }, limit.Token, record, token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); });
        CoolingTestSafety.ValidateOriginal(session.ReadConfiguration(limit.Token));
    }

    internal static void WaitForRestoration(Func<(CpuSnapshot Cpu, X2Rpm Rpm)> read,
        CancellationToken cancellation, Action<object> record, Action<CancellationToken> wait)
    {
        int ready = 0;
        for (int i = 0; i < 20; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sample = read(); cancellation.ThrowIfCancellationRequested(); CoolingTestSafety.ValidateCpu(sample.Cpu);
            record(new { kind = "restoration-observation", timestamp = DateTimeOffset.UtcNow, cpu = sample.Cpu, rpm = sample.Rpm });
            if (sample.Cpu.Temperature.Celsius > 75 || sample.Rpm.Fan < 950 || sample.Rpm.Fan > 2640
                || sample.Rpm.Pump < 2500 || sample.Rpm.Pump > 3300)
                throw new InvalidOperationException("Unsafe telemetry after restoration; remaining group stopped.");
            ready = sample.Cpu.Temperature.Celsius < 65 && sample.Rpm.Fan is >= 1000 and <= 1300 && sample.Rpm.Pump <= 3100 ? ready + 1 : 0;
            if (ready >= 3) return;
            if (i < 19) wait(cancellation);
        }
        throw new InvalidOperationException("Original operating range did not return within the settling window; no further control test permitted.");
    }
}
