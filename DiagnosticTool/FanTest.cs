using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;

internal static class FanTest
{
    // Only the explicit CLI approval flag reaches this method. No automated test opens hardware.
    public static void Run(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, int targetRpm = 1200, Action? checkObserver = null)
    {
        if (targetRpm >= 1500)
            throw new NotSupportedException("Higher-target live fan tests are blocked after repeated low-RPM reports. Compare a targeted GCC USB capture before re-enabling them.");
        RunLive(session, original, token => cpu.Read(token), cancellation, record, targetRpm, checkObserver: checkObserver);
    }

    // Separate operation after exact-hardware E5/E6 capture; never enables 2000/2400 or changes guards.
    public static void RunReviewedTransition(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action? checkObserver = null)
    {
        RunLive(session, original, token => cpu.Read(token), cancellation, record, 1500, requireSettledResponse: true, checkObserver: checkObserver);
        var restored = session.ReadConfiguration(cancellation);
        CoolingTestSafety.ValidateOriginal(restored);
        record(new { kind = "reviewed-transition-final-configuration", timestamp = DateTimeOffset.UtcNow, restored = true, configuration = restored });
    }

    // Available only through the separately approved remaining-control group after the recorded 1500 success.
    public static void RunReviewedHigherPoint(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, int targetRpm, Action checkObserver)
    {
        if (targetRpm is not (2000 or 2400)) throw new ArgumentOutOfRangeException(nameof(targetRpm));
        RunLive(session, original, token => cpu.Read(token), cancellation, record, targetRpm,
            requireSettledResponse: true, checkObserver: checkObserver, reviewedHigherPoint: true);
        CoolingTestSafety.ValidateOriginal(session.ReadConfiguration(cancellation));
    }

    internal static void RunLive(X2Session session, X2Configuration original,
        Func<CancellationToken, CpuSnapshot> readCpu, CancellationToken cancellation, Action<object> record, int targetRpm,
        bool requireSettledResponse = false, Action? checkObserver = null, bool reviewedHigherPoint = false)
    {
        if (reviewedHigherPoint && (targetRpm is not (2000 or 2400) || !requireSettledResponse))
            throw new ArgumentException("Reviewed higher points require a 2000/2400 target and settled-response verification.");
        if (!reviewedHigherPoint && targetRpm is not (1000 or 1200 or 1500))
            throw new NotSupportedException("This live test entry supports only 1000/1200 and the separately reviewed 1500 transition.");
        CpuSnapshot ReadMonitoredCpu(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            checkObserver?.Invoke();
            CoolingTestSafety.EnsureNoCompetingControllers();
            return readCpu(token);
        }
        // A stopped group is never retried automatically. This preflight applies only to a newly approved run.
        CoolingTestSafety.ValidateOriginal(original);
        CpuSnapshot baseline;
        using (var preflight = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            preflight.CancelAfter(TimeSpan.FromSeconds(20));
            baseline = CoolingTestSafety.WaitForStableCpu(() => ReadMonitoredCpu(preflight.Token), preflight.Token, record,
                token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); });
            // Recheck hardware after the read-only warm-up, before permitting any cooling write.
            var current = session.ReadConfiguration(preflight.Token);
            CoolingTestSafety.ValidateOriginal(current);
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        record(new { kind = "fan-test-window", timestamp = DateTimeOffset.UtcNow, targetRpm,
            cancellationDeadlineSeconds = 12, samples = 10,
            note = "Cancellation is checked between bounded I/O calls; cleanup has its own uncancelled bounded I/O. This is not a hardware watchdog." });
        Run(session, original, () => ReadMonitoredCpu(limit.Token), limit.Token, record,
            token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); }, targetRpm, baseline, requireSettledResponse, checkObserver, reviewedHigherPoint);
    }

    internal static void Run(X2Session session, X2Configuration original, Func<CpuSnapshot> readCpu,
        CancellationToken cancellation, Action<object> record, Action<CancellationToken> wait, int targetRpm = 1200,
        CpuSnapshot? preparedBaseline = null, bool requireSettledResponse = false, Action? checkObserver = null, bool reviewedHigherPoint = false)
    {
        if (reviewedHigherPoint && (targetRpm is not (2000 or 2400) || !requireSettledResponse))
            throw new ArgumentException("Reviewed higher points require a 2000/2400 target and settled-response verification.");
        if (requireSettledResponse && targetRpm != 1500 && !reviewedHigherPoint)
            throw new ArgumentException("The reviewed response criterion applies only to the 1500-RPM diagnostic.");
        if (targetRpm is not (1000 or 1200 or 1500 or 2000 or 2400))
            throw new ArgumentOutOfRangeException(nameof(targetRpm), "Only specifically proposed bench targets are available.");
        CoolingTestSafety.ValidateOriginal(original);
        var baselineCpu = preparedBaseline ?? readCpu();
        CoolingTestSafety.ValidateCpu(baselineCpu);
        var baselineRpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
        int maximumPump = targetRpm >= 1500 ? 3300 : 4000;
        if (baselineCpu.Temperature.Celsius >= 65 || baselineRpm.Pump < 2500 || baselineRpm.Pump > maximumPump
            || baselineRpm.Fan < 1000 || baselineRpm.Fan > 1300)
            throw new InvalidOperationException($"Baseline is outside the approved fan-only test window (CPU <65C, pump 2500..{maximumPump}, fan 1000..1300).");
        record(new { kind = "fan-test-baseline", timestamp = DateTimeOffset.UtcNow, targetRpm, rpm = baselineRpm, cpu = baselineCpu });
        var control = new X2RuntimeControl(session, original);
        var readings = new List<X2Rpm>(10);
        try
        {
            // Revalidate the observer immediately before the first control write, including prepared baselines.
            checkObserver?.Invoke();
            if (!control.TrySetFanTarget(targetRpm, cancellation)) throw new InvalidOperationException("Fan test did not start.");
            var appliedModes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: cancellation));
            if (appliedModes.Fan != CoolingMode.Customized || appliedModes.Pump != original.PumpMode)
                throw new IOException("Requested fan mode did not apply or pump mode changed. No flash-save fallback is permitted.");
            for (int i = 0; i < 10; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var temperature = readCpu();
                CoolingTestSafety.ValidateCpu(temperature);
                var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: cancellation));
                readings.Add(rpm);
                record(new { kind = "fan-test", timestamp = DateTimeOffset.UtcNow, targetRpm, rpm, cpu = temperature,
                    fanMode = modes.Fan.ToString(), pumpMode = modes.Pump.ToString() });
                if (modes.Fan != CoolingMode.Customized || modes.Pump != original.PumpMode)
                    throw new IOException("Cooling modes changed during the fan test.");
                Console.WriteLine($"Test {i + 1}/10: CPU={temperature.Temperature.Celsius:F1}C fan={rpm.Fan} pump={rpm.Pump}");
                if (targetRpm >= 1500 && rpm.Fan < 950)
                    throw new InvalidOperationException($"ABORT: fan {rpm.Fan} RPM fell below the conservative 950-RPM floor during a higher-target test.");
                var faults = CoolingTestSafety.RunFaults(baselineCpu, baselineRpm, temperature, rpm, 0.9, maximumPump, reviewedHigherPoint ? 2640 : 3200);
                if (faults.Length > 0) throw new InvalidOperationException("ABORT: " + string.Join("; ", faults));
                wait(cancellation);
            }
            if (requireSettledResponse)
            {
                cancellation.ThrowIfCancellationRequested();
                int tolerancePercent = reviewedHigherPoint ? 10 : 15;
                int minimum = Math.Max(targetRpm - targetRpm * tolerancePercent / 100, baselineRpm.Fan + 100);
                int maximum = targetRpm + targetRpm * tolerancePercent / 100;
                int[] finalReadings = readings.TakeLast(3).Select(r => r.Fan).ToArray();
                if (finalReadings.Length != 3 || finalReadings.Any(r => r < minimum || r > maximum))
                    throw new InvalidOperationException($"ABORT: target response not established. All final three fan readings must be {minimum}..{maximum} RPM; observed {string.Join(", ", finalReadings)}.");
                record(new { kind = "fan-target-verified", timestamp = DateTimeOffset.UtcNow, targetRpm,
                    baselineFanRpm = baselineRpm.Fan, minimum, maximum, finalReadings });
            }
        }
        catch (Exception ex)
        {
            record(new { kind = "test-aborted", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
            throw;
        }
        finally
        {
            // Attempt even after cancellation. No automatic retries or flash saves.
            try
            {
                control.Restore();
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD));
                var curve = WaterforceX2Protocol.ParseCurve(session.Query(0xD9, CoolingChannel.Fan), CoolingChannel.Fan);
                bool restored = modes.Fan == original.FanMode && modes.Pump == original.PumpMode && curve.SequenceEqual(original.FanCurve);
                record(new { kind = "rollback", timestamp = DateTimeOffset.UtcNow, restored, modes.Fan, modes.Pump });
                if (!restored) throw new IOException("Rollback readback mismatch.");
                Console.WriteLine("Original fan curve and fan/pump mode readback restored; physical cooling still requires observation.");
            }
            catch (Exception ex)
            {
                record(new { kind = "rollback-failed", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
                Console.Error.WriteLine("ROLLBACK FAILED. Original cooling state is unconfirmed: watch RPM/CPU. If cooling cannot be restored or communication is lost and CPU rises, shut down normally. Do not disconnect pump power.");
                throw;
            }
        }
    }
}

