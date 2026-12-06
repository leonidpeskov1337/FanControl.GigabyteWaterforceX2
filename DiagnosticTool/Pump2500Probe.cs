using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;

internal static class Pump2500Probe
{
    public static void Run(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action checkObserver)
    {
        CpuSnapshot ReadCpu(CancellationToken token)
        {
            checkObserver(); CoolingTestSafety.EnsureNoCompetingControllers(); return cpu.Read(token);
        }
        CpuSnapshot baseline;
        using (var preflight = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            preflight.CancelAfter(TimeSpan.FromSeconds(20));
            baseline = CoolingTestSafety.WaitForStableCpu(() => ReadCpu(preflight.Token), preflight.Token, record, Wait);
        }
        try
        {
            using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            active.CancelAfter(TimeSpan.FromSeconds(12));
            Run(session, original, baseline, () => ReadCpu(active.Token), active.Token, record, Wait);
        }
        catch (Exception ex)
        {
            record(new { kind = "pump2500-aborted", timestamp = DateTimeOffset.UtcNow, message = ex.Message }); throw;
        }
        finally
        {
            if (session.PumpProbeRestored) RemainingControlTest.ObserveRestoration(session, original, cpu, cancellation, record, checkObserver);
        }
        record(new { kind = "pump2500-complete", timestamp = DateTimeOffset.UtcNow });
    }

    private static void Wait(CancellationToken token) { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); }

    internal static void Run(X2Session session, X2Configuration original, CpuSnapshot baseline,
        Func<CpuSnapshot> readCpu, CancellationToken cancellation, Action<object> record, Action<CancellationToken> wait)
    {
        CoolingTestSafety.ValidateOriginal(original); CoolingTestSafety.ValidateCpu(baseline);
        var initial = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
        if (baseline.Temperature.Celsius >= 65 || initial.Fan is < 1000 or > 1300 || initial.Pump is < 2900 or > 3100)
            throw new InvalidOperationException("Probe requires CPU<65C, fan1000..1300, pump2900..3100 and original Quiet/Balanced profile.");
        try
        {
            var temperature = readCpu(); Check(baseline, temperature, initial);
            cancellation.ThrowIfCancellationRequested();
            session.EnterPump2500Probe(() =>
            {
                var freshCpu = readCpu();
                var freshRpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
                Check(baseline, freshCpu, freshRpm);
            }, cancellation);
            var targetCurve = new byte[] { 0, 30, 50, 65 }.Select(t => new CurvePoint(t, 2500)).ToArray();
            if (!WaterforceX2Protocol.ParseCurve(session.Query(0xD9, CoolingChannel.Pump, cancellation), CoolingChannel.Pump).SequenceEqual(targetCurve))
                throw new IOException("Pump probe curve readback mismatch.");
            var readings = new List<int>();
            for (int i = 0; i < 10; i++)
            {
                cancellation.ThrowIfCancellationRequested(); temperature = readCpu();
                var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: cancellation));
                record(new { kind = "pump2500-sample", timestamp = DateTimeOffset.UtcNow, cpu = temperature, rpm, modes = new { modes.Fan, modes.Pump } });
                Check(baseline, temperature, rpm);
                if (modes.Fan != original.FanMode || modes.Pump != CoolingMode.Customized)
                    throw new IOException("Pump Customized mode not confirmed or fan mode changed.");
                readings.Add(rpm.Pump);
                if (i < 9) wait(cancellation);
            }
            if (readings.TakeLast(3).Any(r => r < 2250 || r > 2750 || r > initial.Pump - 100))
                throw new IOException("Pump target response unproven: final three must be within10% of2500 and at least100 RPM below baseline.");
            record(new { kind = "pump2500-response", timestamp = DateTimeOffset.UtcNow, baseline = initial, finalReadings = readings.TakeLast(3).ToArray() });
        }
        finally
        {
            if (session.PumpProbeTouched)
            {
                // Cleanup is intentionally independent of the cancelled active-test token.
                // Neither a failed sample nor failed restoration retries this experiment.
                session.RestorePump2500Probe(original);
                var restored = session.ReadConfiguration();
                CoolingTestSafety.ValidateOriginal(restored);
                record(new { kind = "pump2500-restored", timestamp = DateTimeOffset.UtcNow, restored });
            }
        }
    }

    private static void Check(CpuSnapshot baseline, CpuSnapshot cpu, X2Rpm rpm)
    {
        CoolingTestSafety.ValidateCpu(cpu);
        if (cpu.Temperature.Celsius > 75 || cpu.Temperature.Celsius > baseline.Temperature.Celsius + 10
            || rpm.Pump is < 2500 or > 3300 || rpm.Fan is < 750 or > 1600)
            throw new InvalidOperationException("Pump2500 CPU/RPM guard failed; stop and restore without retry.");
    }
}
