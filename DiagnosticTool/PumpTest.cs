using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;

internal static class PumpTest
{
    // Requires its own explicit live approval; fan-test authorization never enables this operation.
    public static void Run(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action? checkObserver = null, bool requireSettledResponse = false)
    {
        CpuSnapshot ReadCpu(CancellationToken token)
        {
            CoolingTestSafety.EnsureNoCompetingControllers(); checkObserver?.Invoke();
            return cpu.Read(token);
        }
        CpuSnapshot baseline;
        using (var preflight = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            preflight.CancelAfter(TimeSpan.FromSeconds(20));
            baseline = CoolingTestSafety.WaitForStableCpu(() => ReadCpu(preflight.Token), preflight.Token, record,
                token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); });
            CoolingTestSafety.ValidateOriginal(session.ReadConfiguration(preflight.Token));
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        Run(session, original, () => ReadCpu(limit.Token), limit.Token, record,
            token => { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); }, baseline, requireSettledResponse, checkObserver);
    }

    internal static void Run(X2Session session, X2Configuration original, Func<CpuSnapshot> readCpu,
        CancellationToken cancellation, Action<object> record, Action<CancellationToken> wait,
        CpuSnapshot? preparedBaseline = null, bool requireSettledResponse = false, Action? checkObserver = null)
    {
        CoolingTestSafety.ValidateOriginal(original);
        var baselineCpu = preparedBaseline ?? readCpu(); CoolingTestSafety.ValidateCpu(baselineCpu);
        var baselineRpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
        if (baselineCpu.Temperature.Celsius >= 65 || baselineRpm.Pump < 2500 || baselineRpm.Pump > 3300
            || baselineRpm.Fan < 1000 || baselineRpm.Fan > 1300)
            throw new InvalidOperationException("Baseline is outside the proposed pump-test window (CPU <65C, pump 2500..3300, fan 1000..1300).");
        record(new { kind = "pump-test-baseline", timestamp = DateTimeOffset.UtcNow, rpm = baselineRpm, cpu = baselineCpu });
        if (requireSettledResponse && baselineRpm.Pump > 3200)
            throw new InvalidOperationException("Insufficient safe headroom to establish a 100-RPM pump response below 3300 RPM.");
        var control = new X2RuntimeControl(session, original);
        var readings = new List<int>(10);
        try
        {
            checkObserver?.Invoke();
            if (!control.TrySetMode(CoolingChannel.Pump, CoolingMode.Turbo, cancellation)) throw new InvalidOperationException("Pump test did not start.");
            for (int i = 0; i < 10; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var temperature = readCpu(); CoolingTestSafety.ValidateCpu(temperature);
                var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: cancellation));
                readings.Add(rpm.Pump);
                record(new { kind = "pump-test", timestamp = DateTimeOffset.UtcNow, rpm, cpu = temperature,
                    fanMode = modes.Fan.ToString(), pumpMode = modes.Pump.ToString() });
                Console.WriteLine($"Pump test {i + 1}/10: CPU={temperature.Temperature.Celsius:F1}C fan={rpm.Fan} pump={rpm.Pump}, modes={modes.Fan}/{modes.Pump}");
                if (modes.Fan != original.FanMode || modes.Pump != CoolingMode.Turbo)
                    throw new IOException("Requested pump mode did not apply or fan mode changed; no flash-save fallback is permitted.");
                var faults = CoolingTestSafety.RunFaults(baselineCpu, baselineRpm, temperature, rpm, 0.95, 3300, 1600);
                if (faults.Length > 0) throw new InvalidOperationException("ABORT: " + string.Join("; ", faults));
                wait(cancellation);
            }
            if (requireSettledResponse)
            {
                cancellation.ThrowIfCancellationRequested();
                int minimum = baselineRpm.Pump + 100;
                var finalReadings = readings.TakeLast(3).ToArray();
                if (finalReadings.Length != 3 || finalReadings.Any(r => r < minimum || r > 3300))
                    throw new InvalidOperationException("Pump speed response not established: final three readings must all be at least 100 RPM above baseline and <=3300 RPM.");
                record(new { kind = "pump-response-verified", timestamp = DateTimeOffset.UtcNow, baselinePumpRpm = baselineRpm.Pump, minimum, finalReadings });
            }
        }
        catch (Exception ex)
        {
            record(new { kind = "pump-test-aborted", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
            throw;
        }
        finally
        {
            try
            {
                control.Restore(); // Only pump E5 type=2 Balanced; no curve or fan writes.
                var restored = session.ReadConfiguration();
                bool matches = restored.Identity == original.Identity && restored.FanMode == original.FanMode
                    && restored.PumpMode == original.PumpMode && restored.FanCurve.SequenceEqual(original.FanCurve)
                    && restored.PumpCurve.SequenceEqual(original.PumpCurve);
                record(new { kind = "pump-rollback", timestamp = DateTimeOffset.UtcNow, restored = matches, configuration = restored });
                if (!matches) throw new IOException("Pump rollback/configuration readback mismatch.");
                Console.WriteLine("Original pump mode and both curves/modes read back unchanged. Physical RPM/temperature still require observation.");
            }
            catch (Exception ex)
            {
                record(new { kind = "pump-rollback-failed", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
                Console.Error.WriteLine("ROLLBACK FAILED. Original pump state is unconfirmed: watch RPM/CPU. If cooling cannot be restored or USB is lost and CPU rises, shut down normally. Keep pump power connected.");
                throw;
            }
        }
    }
}
