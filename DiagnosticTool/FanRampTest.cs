using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;

internal static class FanRampTest
{
    public static void Run(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action checkObserver, bool preloadSinglePoint = false)
    {
        CpuSnapshot ReadCpu(CancellationToken token)
        {
            checkObserver(); CoolingTestSafety.EnsureNoCompetingControllers();
            return cpu.Read(token);
        }
        CoolingTestSafety.ValidateOriginal(original);
        using (var preflight = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            preflight.CancelAfter(TimeSpan.FromSeconds(20));
            CoolingTestSafety.WaitForStableCpu(() => ReadCpu(preflight.Token), preflight.Token, record,
                token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); });
            CoolingTestSafety.ValidateOriginal(session.ReadConfiguration(preflight.Token));
        }
        RunReady(session, original, ReadCpu, cancellation, record,
            token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); }, checkObserver, preloadSinglePoint: preloadSinglePoint);
        RemainingControlTest.ObserveRestoration(session, original, cpu, cancellation, record, checkObserver);
    }

    internal static void RunReady(X2Session session, X2Configuration original, Func<CancellationToken, CpuSnapshot> readCpu,
        CancellationToken cancellation, Action<object> record, Action<CancellationToken> wait,
        Action? checkObserver = null, TimeProvider? clock = null, bool preloadSinglePoint = false)
    {
        CoolingTestSafety.ValidateOriginal(original);
        var baselineCpu = readCpu(cancellation); CoolingTestSafety.ValidateCpu(baselineCpu);
        var baselineRpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
        if (baselineCpu.Temperature.Celsius >= 65 || baselineRpm.Fan is < 1000 or > 1300 || baselineRpm.Pump is < 2500 or > 3300)
            throw new InvalidOperationException("Ramp baseline outside CPU<65C, fan1000..1300, pump2500..3300 window.");
        var control = new X2RuntimeControl(session, original, clock, preloadFanCurve: preloadSinglePoint);
        record(new { kind = "fan-ramp-baseline", timestamp = DateTimeOffset.UtcNow, cpu = baselineCpu, rpm = baselineRpm });
        int? previousTarget = null;
        try
        {
            foreach (int target in preloadSinglePoint ? new[] { 1500 } : new[] { 1500, 2000, 2400 })
            {
                using var phase = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                phase.CancelAfter(TimeSpan.FromSeconds(12));
                var token = phase.Token;
                token.ThrowIfCancellationRequested(); checkObserver?.Invoke();
                var startCpu = readCpu(token); CoolingTestSafety.ValidateCpu(startCpu);
                if (startCpu.Temperature.Celsius >= 65) throw new InvalidOperationException("CPU outside starting window for next ramp point.");
                var startRpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: token));
                ValidateTelemetry(baselineCpu, baselineRpm, startCpu, startRpm);
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: token));
                var expectedMode = previousTarget.HasValue ? CoolingMode.Customized : original.FanMode;
                if (modes.Fan != expectedMode || modes.Pump != original.PumpMode) throw new IOException("Modes changed before ramp point.");
                if (previousTarget.HasValue)
                {
                    int tolerance = previousTarget == 1500 ? 15 : 10;
                    if (Math.Abs(startRpm.Fan - previousTarget.Value) > previousTarget.Value * tolerance / 100)
                        throw new InvalidOperationException("Previous target response no longer holds; no next ramp command.");
                }
                token.ThrowIfCancellationRequested(); checkObserver?.Invoke();
                if (!control.TrySetFanTarget(target, token)) throw new InvalidOperationException("Ramp point was not sent; no retry.");
                record(new { kind = "fan-ramp-phase", timestamp = DateTimeOffset.UtcNow, targetRpm = target,
                    modeSelection = previousTarget.HasValue ? "unchanged Customized; E6 only" : preloadSinglePoint ? "E6 preloaded before E5 Customized" : "E5 Customized plus E6",
                    cancellationDeadlineSeconds = 12 });
                var readings = new List<int>(10);
                for (int i = 0; i < 10; i++)
                {
                    token.ThrowIfCancellationRequested(); checkObserver?.Invoke();
                    var temperature = readCpu(token); CoolingTestSafety.ValidateCpu(temperature);
                    var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: token));
                    modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: token));
                    record(new { kind = "fan-ramp", timestamp = DateTimeOffset.UtcNow, targetRpm = target, cpu = temperature, rpm,
                        fanMode = modes.Fan.ToString(), pumpMode = modes.Pump.ToString() });
                    readings.Add(rpm.Fan);
                    ValidateTelemetry(baselineCpu, baselineRpm, temperature, rpm);
                    if (modes.Fan != CoolingMode.Customized || modes.Pump != original.PumpMode) throw new IOException("Modes changed during ramp.");
                    Console.WriteLine($"Ramp {target} {i + 1}/10: CPU={temperature.Temperature.Celsius:F1}C fan={rpm.Fan} pump={rpm.Pump}");
                    wait(token);
                }
                token.ThrowIfCancellationRequested();
                int percent = target == 1500 ? 15 : 10;
                int minimum = Math.Max(target - target * percent / 100, baselineRpm.Fan + 100);
                int maximum = target + target * percent / 100;
                var final = readings.TakeLast(3).ToArray();
                if (final.Length != 3 || final.Any(r => r < minimum || r > maximum))
                    throw new InvalidOperationException($"Ramp target{target} response unconfirmed: all final3 must be {minimum}..{maximum}, observed {string.Join(",", final)}.");
                record(new { kind = "fan-ramp-response-verified", timestamp = DateTimeOffset.UtcNow, targetRpm = target, minimum, maximum, finalReadings = final });
                previousTarget = target;
            }
        }
        catch (Exception ex)
        {
            record(new { kind = "fan-ramp-aborted", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
            throw;
        }
        finally
        {
            control.Restore(); // Bounded uncancelled restore of fan only, even after a phase abort.
            var restored = session.ReadConfiguration(); CoolingTestSafety.ValidateOriginal(restored);
            record(new { kind = "fan-ramp-rollback", timestamp = DateTimeOffset.UtcNow, restored = true, configuration = restored });
        }
    }

    private static void ValidateTelemetry(CpuSnapshot baselineCpu, X2Rpm baselineRpm, CpuSnapshot cpu, X2Rpm rpm)
    {
        if (rpm.Fan < 950) throw new InvalidOperationException($"ABORT: fan {rpm.Fan} RPM below unchanged950 floor.");
        var faults = CoolingTestSafety.RunFaults(baselineCpu, baselineRpm, cpu, rpm, 0.9, 3300, 2640);
        if (faults.Length > 0) throw new InvalidOperationException("ABORT: " + string.Join("; ", faults));
    }
}
