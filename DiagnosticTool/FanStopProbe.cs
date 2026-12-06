using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
internal static class FanStopProbe
{
    public static void Run(X2Session session, X2Configuration original, FanControlIpcReader cpu,
        CancellationToken cancellation, Action<object> record, Action checkObserver)
    {
        CpuSnapshot Read(CancellationToken t) { checkObserver(); CoolingTestSafety.EnsureNoCompetingControllers(); return cpu.Read(t); }
        using (var preflight = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            preflight.CancelAfter(TimeSpan.FromSeconds(45));
            var ready = new Queue<float>();
            for (int i = 0; ; i++)
            {
                preflight.Token.ThrowIfCancellationRequested(); var sample = Read(preflight.Token); CoolingTestSafety.ValidateCpu(sample);
                record(new { kind = "fan-stop-preflight", timestamp = DateTimeOffset.UtcNow, cpu = sample });
                if (sample.Temperature.Celsius >= 55) ready.Clear();
                else { ready.Enqueue(sample.Temperature.Celsius); if (ready.Count > 5) ready.Dequeue(); }
                if (ready.Count == 5 && ready.Max() - ready.Min() <= 3) break;
                Wait(preflight.Token);
            }
        }
        RunReady(session, original, Read, cancellation, record, Wait);
    }
    private static void Wait(CancellationToken t) { if (t.WaitHandle.WaitOne(1000)) t.ThrowIfCancellationRequested(); }
    internal static void RunReady(X2Session session, X2Configuration original, Func<CancellationToken,CpuSnapshot> readCpu,
        CancellationToken cancellation, Action<object> record, Action<CancellationToken> wait, TimeProvider? clock = null)
    {
        CoolingTestSafety.ValidateOriginal(original);
        CoolingTestSafety.ValidateOriginal(session.ReadConfiguration(cancellation));
        var baseline = readCpu(cancellation); CoolingTestSafety.ValidateCpu(baseline);
        var first = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: cancellation));
        if (baseline.Temperature.Celsius >= 55 || first.Fan is < 1000 or > 1300 || first.Pump is < 2500 or > 3100)
            throw new InvalidOperationException("Fan-stop test requires stable CPU<55C and original idle RPM.");
        bool touched = false;
        void Check(CpuSnapshot cpu, X2Rpm rpm, bool stopHeadroom, bool requireSpinning)
        {
            CoolingTestSafety.ValidateCpu(cpu);
            float maximum = stopHeadroom ? Math.Min(60, baseline.Temperature.Celsius + 5) : Math.Min(75, baseline.Temperature.Celsius + 10);
            if (cpu.Temperature.Celsius >= maximum || rpm.Pump is < 2500 or > 3300 || rpm.Fan > 2640 || requireSpinning && rpm.Fan < 750)
                throw new IOException("Fan-stop CPU/RPM guard; restore immediately.");
        }
        int[] Observe(string phase, CoolingMode mode, bool stop, bool restart, CancellationToken token)
        {
            var values = new List<int>();
            for (int i = 0; i < 10; i++)
            {
                token.ThrowIfCancellationRequested(); var cpu = readCpu(token);
                var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: token));
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: token));
                record(new { kind = "fan-stop-sample", phase, timestamp = DateTimeOffset.UtcNow, cpu, rpm, fanMode = modes.Fan, pumpMode = modes.Pump });
                Check(cpu, rpm, stop || restart, !stop && (!restart || i >= 8));
                if (modes.Fan != mode || modes.Pump != original.PumpMode) throw new IOException("Fan-stop mode readback changed.");
                values.Add(rpm.Fan); if (i < 9) wait(token);
            }
            return values.TakeLast(3).ToArray();
        }
        void SetNative(CoolingMode mode, CancellationToken token)
        { touched = true; session.WriteCoolingBatch(new(2, 0), token, WaterforceX2Protocol.SetTargetMode(new(2, 0), CoolingChannel.Fan, mode)); }
        void Restore()
        {
            session.WriteCoolingBatch(new(2, 0), WaterforceX2Protocol.SetTargetMode(new(2, 0), CoolingChannel.Fan, original.FanMode),
                WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, original.FanCurve));
        }
        void Settle()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(20));
            int settled = 0;
            for (int i = 0; i < 20; i++)
            {
                var cpu = readCpu(timeout.Token); var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: timeout.Token));
                Check(cpu, rpm, false, i >= 8);
                record(new { kind="fan-stop-restoration",timestamp=DateTimeOffset.UtcNow,cpu,rpm });
                settled = cpu.Temperature.Celsius < 65 && rpm.Fan is >= 1000 and <= 1300 && rpm.Pump <= 3100 ? settled + 1 : 0;
                if (settled >= 3) return;
                wait(timeout.Token);
            }
            throw new IOException("Original fan RPM did not settle after fan-stop probe.");
        }
        try
        {
            using (var phase = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                phase.CancelAfter(TimeSpan.FromSeconds(15)); SetNative(CoolingMode.Turbo, phase.Token);
                var final = Observe("native-turbo-fallback", CoolingMode.Turbo, false, false, phase.Token);
                if (final.Any(v => v < 2000 || v > 2640)) throw new IOException("Native fan Turbo fallback not proven; no fan-stop phase.");
                record(new {kind="fan-native-turbo-verified",final});
            }
            Restore(); Settle(); CoolingTestSafety.ValidateOriginal(session.ReadConfiguration(cancellation));
            using (var phase = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                phase.CancelAfter(TimeSpan.FromSeconds(15));
                var cpu = readCpu(phase.Token); if (cpu.Temperature.Celsius >= 55) throw new IOException("CPU no longer below55C; no fan stop.");
                var current = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: phase.Token)); Check(cpu, current, true, true);
                SetNative(CoolingMode.ZeroRpm, phase.Token);
                var final = Observe("stop", CoolingMode.ZeroRpm, true, false, phase.Token);
                if (final.Any(v => v != 0)) throw new IOException("Fan stop not established; no unverified zero-RPM curve will be sent.");
                record(new {kind="fan-zero-verified",final});
            }
            var runtime = new X2TargetRuntime(session, original, clock);
            foreach (int target in new[]{1500,1000})
            {
                using var phase = CancellationTokenSource.CreateLinkedTokenSource(cancellation); phase.CancelAfter(TimeSpan.FromSeconds(15));
                if (!runtime.SetFan(target, phase.Token)) throw new IOException("Restart command not sent; no retry.");
                var final = Observe("restart-"+target, CoolingMode.Customized, false, target==1500, phase.Token);
                if (final.Any(v => Math.Abs(v-target)>target*0.15)) throw new IOException("Fan restart target response unproven.");
                record(new {kind="fan-restart-verified",target,final});
            }
        }
        finally
        {
            if (touched) { Restore(); CoolingTestSafety.ValidateOriginal(session.ReadConfiguration()); Settle(); record(new {kind="fan-stop-original-restored",timestamp=DateTimeOffset.UtcNow}); }
        }
        record(new {kind="fan-stop-complete",timestamp=DateTimeOffset.UtcNow});
    }
}
