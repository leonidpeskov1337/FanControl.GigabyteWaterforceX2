using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
namespace FanControl.GigabyteWaterforce.Runtime;

/// <summary>Single-worker V2 governor. Callbacks only update a bounded mailbox.</summary>
internal sealed class X2TargetCoordinator : IX2Controls
{
    private sealed record Display(float? Fan, float? Pump);
    private sealed record Modes(CoolingMode Fan, CoolingMode Pump);
    /// <summary>A fault that can clear itself: a transient RPM report, not a thermal, telemetry or competing-controller problem.</summary>
    private sealed class RecoverableFault(string message) : IOException(message);
    private const int DeadbandRpm = 50;
    // The cooler returns bursts of false RPM values for a few seconds, also with no commands sent, so a reading must stay bad this long.
    public const int BadSamplesToFault = 10;
    private static readonly TimeSpan MinWriteInterval = TimeSpan.FromSeconds(5), RecoveryDelay = TimeSpan.FromSeconds(60), RecoveryWindow = TimeSpan.FromHours(1);
    private const int MaxRecoveriesPerWindow = 3;
    private readonly object _gate = new();
    private readonly X2Session _session;
    private readonly X2TargetRuntime _runtime;
    private readonly X2Configuration _original;
    private readonly Func<CancellationToken, CpuSnapshot> _readCpu;
    private readonly Action _conflictCheck;
    private readonly Action<string>? _trace;
    private readonly TimeProvider _clock;
    private readonly double _fanScale, _pumpScale;
    private readonly long _created;
    private float? _fanInput, _pumpInput;
    private long _revision;
    private Modes? _observed;
    private int? _fanWritten, _pumpWritten;
    private long _fanAt, _pumpAt;
    private long _hotAt;
    private CpuSnapshot? _lastCpu;
    private long _lastCpuAt;
    private int _fanGood, _pumpGood, _fanBad, _pumpBad, _coolSamples, _fanLow, _rpmOut;
    private long _faultAt;
    private bool _recoverable, _turboPending;
    private readonly Queue<long> _recoveries = new();
    private readonly Queue<(int Fan, int Pump)> _recent = new();
    // Lowest fan request the plugin writes.
    public const int MinFanRequest = 1000;
    private const int RecentSampleCount = 12;
    private bool _fanConfirmed, _pumpConfirmed, _startingFromZero, _hotOverride;
    private volatile bool _faulted, _disposed;
    private string? _error;
    private Display _display = new(null, null);
    public bool Faulted => _faulted;
    public string? Error => Volatile.Read(ref _error);
    public float? FanRequestPercent => Volatile.Read(ref _display).Fan;
    public float? PumpRequestPercent => Volatile.Read(ref _display).Pump;
    public CoolingMode? ObservedFanMode => Volatile.Read(ref _observed)?.Fan;
    public CoolingMode? ObservedPumpMode => Volatile.Read(ref _observed)?.Pump;
    public X2TargetCoordinator(X2Session session, X2Configuration original, Func<CancellationToken, CpuSnapshot> readCpu,
        TimeProvider? clock = null, Action? conflictCheck = null, Action<string>? trace = null, X2Configuration? restoreBaseline = null,
        double fanScale = 1.0, double pumpScale = 1.0)
    {
        if (!(fanScale is >= 0.8 and <= 1.25) || !(pumpScale is >= 0.8 and <= 1.25)) throw new ArgumentOutOfRangeException(nameof(fanScale), "Scales must be between 0.8 and 1.25.");
        _fanScale = fanScale; _pumpScale = pumpScale;
        _session = session; _clock = clock ?? TimeProvider.System; _created = _clock.GetTimestamp();
        _runtime = new(session, original, _clock, restoreBaseline); _readCpu = readCpu;
        var baseline = restoreBaseline ?? original;
        _original = baseline with { FanCurve = baseline.FanCurve.ToArray(), PumpCurve = baseline.PumpCurve.ToArray() };
        _conflictCheck = conflictCheck ?? KnownControllerGuard.EnsureAbsent; _trace = trace;
        Volatile.Write(ref _observed, new Modes(original.FanMode, original.PumpMode));
    }
    public bool RequestFan(float percent) => Request(percent, true);
    public bool RequestPump(float percent) => Request(percent, false);
    private bool Request(float percent, bool fan)
    {
        lock (_gate)
        {
            if (_faulted || _disposed) return false;
            if (!float.IsFinite(percent)) { Volatile.Write(ref _error, "Nonfinite target ignored."); return false; }
            if (fan) _fanInput = Math.Clamp(percent, 0, 100); else _pumpInput = Math.Clamp(percent, 0, 100);
            _revision++; return true;
        }
    }
    public bool RequestReset(CoolingChannel channel)
    {
        if (channel is not (CoolingChannel.Fan or CoolingChannel.Pump)) throw new ArgumentOutOfRangeException(nameof(channel));
        lock (_gate) { if (_faulted || _disposed) return false; if (channel == CoolingChannel.Fan) _fanInput = null; else _pumpInput = null; _revision++; return true; }
    }
    // Callbacks never wait on HID I/O, so a demand may change during the CPU read; re-evaluate on the next tick instead of writing a stale command.
    private bool Superseded(long revision) { lock (_gate) return _revision != revision || _faulted || _disposed; }
    private static void ValidateCpu(CpuSnapshot cpu)
    {
        var m = cpu.Temperature; var now = DateTimeOffset.UtcNow;
        if (!float.IsFinite(m.Celsius) || m.Celsius <= 0 || m.Celsius > 110 || string.IsNullOrWhiteSpace(m.SensorId) || m.ObservedAt > now || now - m.ObservedAt > TimeSpan.FromSeconds(3))
            throw new IOException("CPU watchdog has missing, invalid or stale telemetry.");
    }
    public static int FanTarget(float percent) => percent <= 0 ? 0 : Math.Clamp((int)Math.Round(percent * 24 / 25) * 25, MinFanRequest, 2400);
    public static int PumpTarget(float percent) => Math.Clamp((int)Math.Round((2500 + percent * 5) / 25) * 25, 2500, 3000);
    // The scale compensates a steady reading offset: the cooler reports scale x the request, so ask for target / scale.
    // Requests stay inside the verified ranges, so a scale cannot push the pump below 2500 or the fan outside MinFanRequest..2400.
    private int ScaleFan(int target) => target == 0 || _fanScale == 1.0 ? target : Math.Clamp((int)Math.Round(target / _fanScale / 25) * 25, MinFanRequest, 2400);
    private int ScalePump(int target) => _pumpScale == 1.0 ? target : Math.Clamp((int)Math.Round(target / _pumpScale / 25) * 25, 2500, 3000);
    private void Observe(CancellationToken token)
    {
        var modes = WaterforceX2Protocol.ParseModes(_session.Query(0xDD, cancellation: token));
        Volatile.Write(ref _observed, new Modes(modes.Fan, modes.Pump));
        if (modes.Fan != _runtime.FanMode || modes.Pump != _runtime.PumpMode) throw new IOException("A competing controller changed cooling modes.");
    }
    public void Tick(X2Rpm rpm, CancellationToken cancellation = default)
    {
        if (_disposed) return;
        if (_faulted) { if (!_turboPending || ConfirmTurbo()) TryRecover(cancellation); return; }
        _recent.Enqueue((rpm.Fan, rpm.Pump)); while (_recent.Count > RecentSampleCount) _recent.Dequeue();
        float? fan, pump; long revision; lock (_gate) { fan = _fanInput; pump = _pumpInput; revision = _revision; }
        if (fan is null && pump is null && !_runtime.HasOverrides) return;
        try
        {
            cancellation.ThrowIfCancellationRequested(); _conflictCheck();
            CpuSnapshot cpu;
            try
            {
                // A CPU telemetry timeout is not a cooler timeout: it must not become a recoverable fault.
                try { cpu = _readCpu(cancellation); } catch (TimeoutException ex) { throw new IOException(ex.Message, ex); }
                ValidateCpu(cpu); _lastCpu = cpu; _lastCpuAt = _clock.GetTimestamp();
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !_runtime.HasOverrides && _clock.GetElapsedTime(_created) < TimeSpan.FromSeconds(30))
            { Volatile.Write(ref _error, "Waiting for CPU watchdog before first control: " + ex.Message); return; }
            Observe(cancellation);
            // One out-of-range report is not a failure: the cooler has returned pump 0 for a single sample between normal readings.
            _rpmOut = rpm.Pump is < 2250 or > 3300 || rpm.Fan > 2640 ? _rpmOut + 1 : 0;
            if (_rpmOut >= BadSamplesToFault) throw new RecoverableFault($"RPM guard: fan {rpm.Fan}, pump {rpm.Pump} out of range for {_rpmOut} consecutive samples.");
            // A hot CPU overrides every preset, including Zero RPM; resume only after cooling below80C.
            if (cpu.Temperature.Celsius >= 85 || _hotOverride)
            {
                if (!_hotOverride)
                {
                    _runtime.EmergencyTurbo(); _hotOverride = true; _coolSamples = 0;
                    _hotAt = _clock.GetTimestamp();
                    _fanWritten = _pumpWritten = null; _fanConfirmed = _pumpConfirmed = false;
                    Volatile.Write(ref _display, new(100, 100)); Volatile.Write(ref _error, "CPU thermal override: native fan/pump Turbo.");
                    _trace?.Invoke(Error!);
                }
                _fanLow = rpm.Fan < 750 && _clock.GetElapsedTime(_hotAt) > TimeSpan.FromSeconds(8) ? _fanLow + 1 : 0;
                if (_fanLow >= BadSamplesToFault) throw new IOException("Native Turbo fan restart was not confirmed.");
                _coolSamples = cpu.Temperature.Celsius < 80 ? _coolSamples + 1 : 0;
                if (_coolSamples < 5) return;
                _hotOverride = false; _trace?.Invoke("CPU cooled; resuming requested targets.");
            }
            Volatile.Write(ref _error, null);
            if (Superseded(revision)) return;
            if (fan is null && _runtime.FanTouched)
            {
                // Releasing control at a high temperature leaves safe native Turbo rather than a stale quiet curve.
                if (cpu.Temperature.Celsius >= 65) { _runtime.EmergencyTurbo(); _hotOverride = true; _coolSamples = 0; _hotAt = _clock.GetTimestamp(); return; }
                _runtime.Restore(CoolingChannel.Fan); _fanWritten = null; _fanConfirmed = false;
                Volatile.Write(ref _display, _display with { Fan = null }); VerifyCurve(CoolingChannel.Fan, cancellation); return;
            }
            if (pump is null && _runtime.PumpTouched)
            {
                _runtime.Restore(CoolingChannel.Pump); _pumpWritten = null; _pumpConfirmed = false;
                Volatile.Write(ref _display, _display with { Pump = null }); VerifyCurve(CoolingChannel.Pump, cancellation); return;
            }
            bool stopped = _runtime.FanTarget == 0 && _runtime.FanMode == CoolingMode.ZeroRpm;
            bool starting = _startingFromZero && _fanWritten > 0 && _clock.GetElapsedTime(_fanAt) <= TimeSpan.FromSeconds(8);
            // Right after the coordinator starts, the fan may still be spinning up from a previous stop (about 6 s before RPM rises).
            // Until we have written anything, allow that for a bounded grace period; a fan that stays low is still a fault.
            bool startupGrace = !_runtime.FanTouched && _clock.GetElapsedTime(_created) < TimeSpan.FromSeconds(20);
            // One low report is not a stall: curve writes can dip the fan briefly. Require consecutive low samples.
            _fanLow = rpm.Fan < 750 && !stopped && !starting && !startupGrace ? _fanLow + 1 : 0;
            if (_fanLow >= BadSamplesToFault) throw new RecoverableFault($"Running fan RPM below 750 for {_fanLow} consecutive samples (fan {rpm.Fan}, pump {rpm.Pump}).");
            int? fanTarget = fan.HasValue ? FanTarget(fan.Value) : null;
            // Independent CPU guard enforces the threshold even if a host curve sends an outdated zero.
            if (fanTarget == 0 && cpu.Temperature.Celsius >= 65) fanTarget = MinFanRequest;
            if (_fanWritten.HasValue && !(stopped && fanTarget > 0)) CheckResponse(true, rpm.Fan);
            if (_pumpWritten.HasValue) CheckResponse(false, rpm.Pump);
            // Skip tiny or too-frequent curve rewrites; zero transitions and the range ends always go through.
            bool fanSmall = fanTarget > 0 && _fanWritten > 0 && fanTarget is not (MinFanRequest or 2400)
                && (Math.Abs(fanTarget.Value - _fanWritten!.Value) < DeadbandRpm || _clock.GetElapsedTime(_fanAt) < MinWriteInterval);
            bool needFan = fanTarget.HasValue && fanTarget != _fanWritten && !fanSmall;
            bool fanCanMove = !_fanWritten.HasValue || _fanConfirmed || stopped && fanTarget > 0;
            if (needFan && fanCanMove && !Superseded(revision))
            {
                int next = fanTarget!.Value;
                if (next > 0)
                    next = !_fanWritten.HasValue || stopped ? 1500 : Math.Clamp(next, Math.Max(MinFanRequest, _fanWritten.Value - 500), Math.Min(2400, _fanWritten.Value + 500));
                bool wasStopped = stopped || rpm.Fan < 750;
                if (_runtime.SetFan(ScaleFan(next), cancellation))
                {
                    _fanWritten = next; _fanAt = _clock.GetTimestamp(); _fanGood = _fanBad = 0; _fanConfirmed = false; _startingFromZero = wasStopped;
                    float shown = next == fanTarget ? fan!.Value : next / 24f;
                    if (fanTarget == MinFanRequest && fan == 0) shown = MinFanRequest / 24f;
                    Volatile.Write(ref _display, _display with { Fan = shown });
                    _trace?.Invoke($"Fan nominal target{next} RPM; CPU{cpu.Temperature.Celsius:F1}C."); return;
                }
            }
            if (pump.HasValue && (!_pumpWritten.HasValue || _pumpConfirmed) && !Superseded(revision))
            {
                int target = PumpTarget(pump.Value);
                bool pumpSmall = _pumpWritten.HasValue && target is not (2500 or 3000)
                    && (Math.Abs(target - _pumpWritten.Value) < DeadbandRpm || _clock.GetElapsedTime(_pumpAt) < MinWriteInterval);
                if (target != _pumpWritten && !pumpSmall && _runtime.SetPump(ScalePump(target), cancellation))
                {
                    _pumpWritten = target; _pumpAt = _clock.GetTimestamp(); _pumpGood = _pumpBad = 0; _pumpConfirmed = false;
                    Volatile.Write(ref _display, _display with { Pump = pump }); _trace?.Invoke($"Pump nominal target{target} RPM."); return;
                }
            }
            // Coalesced inputs in the same25-RPM bin are accepted without a redundant USB write.
            if (fan.HasValue && (fanTarget == _fanWritten || fanSmall) && !(fan == 0 && fanTarget > 0)) Volatile.Write(ref _display, _display with { Fan = fan });
            if (pump.HasValue && _pumpWritten.HasValue && Math.Abs(PumpTarget(pump.Value) - _pumpWritten.Value) < (PumpTarget(pump.Value) is 2500 or 3000 ? 1 : DeadbandRpm)) Volatile.Write(ref _display, _display with { Pump = pump });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) { Fail(ex.Message + RecentSamples(), ex is RecoverableFault or TimeoutException); }
    }
    // The readings leading up to a fault, oldest first, so a log shows whether the fan really stalled or a single report was off.
    private string RecentSamples() => _recent.Count == 0 ? "" : $" Last {_recent.Count} samples (fan/pump, oldest first): {string.Join(", ", _recent.Select(r => r.Fan + "/" + r.Pump))}.";
    private void CheckResponse(bool fan, int measured)
    {
        int target = (fan ? _fanWritten : _pumpWritten)!.Value;
        int tolerance = fan ? (target <= 1500 ? Math.Max(100, target * 15 / 100) : target / 10 + 25) : target / 10 + 50;
        bool matches = target == 0 ? measured == 0 : Math.Abs(measured - target) <= tolerance;
        if (fan) { _fanGood = matches ? _fanGood + 1 : 0; _fanBad = matches ? 0 : _fanBad + 1; _fanConfirmed |= _fanGood >= 3; }
        else { _pumpGood = matches ? _pumpGood + 1 : 0; _pumpBad = matches ? 0 : _pumpBad + 1; _pumpConfirmed |= _pumpGood >= 3; }
        bool confirmed = fan ? _fanConfirmed : _pumpConfirmed;
        if (!confirmed && _clock.GetElapsedTime(fan ? _fanAt : _pumpAt) > TimeSpan.FromSeconds(20)) throw new RecoverableFault($"Target RPM response deadline exceeded (target {target}, measured {measured}).");
        if (confirmed && (fan ? _fanBad : _pumpBad) >= BadSamplesToFault) throw new RecoverableFault($"Settled RPM no longer follows the nominal target (target {target}, measured {measured}).");
    }
    private void VerifyCurve(CoolingChannel channel, CancellationToken token)
    {
        var curve = WaterforceX2Protocol.ParseCurve(_session.Query(0xD9, channel, token), channel);
        Observe(token);
        if (!curve.SequenceEqual(channel == CoolingChannel.Fan ? _original.FanCurve : _original.PumpCurve)) throw new IOException("Original curve restoration readback mismatch.");
    }
    public void Fail(string reason) => Fail(reason, false);
    /// <summary>The cooler missed a reply: release to Turbo and try again later.</summary>
    public void FailTransient(string reason) => Fail(reason + RecentSamples(), true);
    // Turbo could not be confirmed when the fault happened (the cooler was not answering): repeat it until it reads back.
    private bool ConfirmTurbo()
    {
        try { _runtime.EmergencyTurbo(); Observe(default); _turboPending = false; _trace?.Invoke("Native fan/pump Turbo confirmed after the cooler answered again."); return true; }
        catch (Exception) { return false; }
    }
    private void Fail(string reason, bool recoverable)
    {
        if (_faulted || _disposed) return; _faulted = true; _faultAt = _clock.GetTimestamp(); _recoverable = recoverable; lock (_gate) { _fanInput = _pumpInput = null; }
        string recovery = "No override had been applied.";
        if (_runtime.HasOverrides)
        {
            try { _runtime.EmergencyTurbo(); Observe(default); recovery = "Native fan/pump Turbo requested and read back."; }
            catch (Exception ex) { _turboPending = true; recovery = "SAFE TURBO UNCONFIRMED: " + ex.Message; }
        }
        Volatile.Write(ref _display, new(null, null));
        Volatile.Write(ref _error, reason + " " + recovery + (recoverable ? " Control paused; it will retry after the cooler has settled." : " Control fault latched; monitoring continues.")); _trace?.Invoke(Error!);
    }
    /// <summary>After a transient fault, hand the cooler back to its original settings and accept requests again.</summary>
    private void TryRecover(CancellationToken cancellation)
    {
        if (!_recoverable || _clock.GetElapsedTime(_faultAt) < RecoveryDelay) return;
        while (_recoveries.Count > 0 && _clock.GetElapsedTime(_recoveries.Peek()) > RecoveryWindow) _recoveries.Dequeue();
        if (_recoveries.Count >= MaxRecoveriesPerWindow)
        {
            _recoverable = false; Volatile.Write(ref _error, "Repeated faults: control stays off until FanControl restarts."); _trace?.Invoke(Error!); return;
        }
        try
        {
            _conflictCheck();
            var cpu = _readCpu(cancellation); ValidateCpu(cpu);
            if (cpu.Temperature.Celsius >= 60) return;
            _recoveries.Enqueue(_clock.GetTimestamp());
            bool fanTouched = _runtime.FanTouched, pumpTouched = _runtime.PumpTouched;
            if (_runtime.HasOverrides) _runtime.Restore();
            Observe(cancellation);
            if (fanTouched) VerifyCurve(CoolingChannel.Fan, cancellation);
            if (pumpTouched) VerifyCurve(CoolingChannel.Pump, cancellation);
            _fanWritten = _pumpWritten = null; _fanConfirmed = _pumpConfirmed = _startingFromZero = _hotOverride = false; _fanLow = _rpmOut = 0;
            Volatile.Write(ref _error, null);
            lock (_gate) { _revision++; _faulted = false; }
            _trace?.Invoke("Recovered from a transient fault; original settings restored and control resumes with the next request.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _faultAt = _clock.GetTimestamp();
            try { if (_runtime.HasOverrides) { _runtime.EmergencyTurbo(); Observe(default); } } catch { _turboPending = true; }
            Volatile.Write(ref _error, "Recovery failed: " + ex.Message); _trace?.Invoke(Error!);
        }
    }
    public void Dispose()
    {
        if (_disposed) return;
        if (!_faulted && _runtime.HasOverrides)
        {
            try
            {
                CpuSnapshot cpu;
                try { cpu = _readCpu(default); ValidateCpu(cpu); }
                // When FanControl is exiting its sensor pipe is already gone; the worker's own reading from the last few seconds still proves the CPU was cool.
                catch (Exception) when (_lastCpu is { } cached && _clock.GetElapsedTime(_lastCpuAt) <= TimeSpan.FromSeconds(5) && cached.Temperature.Celsius < 60)
                { cpu = cached; _trace?.Invoke("Shutdown used the CPU reading taken within the last 5 seconds."); }
                if (cpu.Temperature.Celsius >= 65) { _runtime.EmergencyTurbo(); Observe(default); }
                else
                {
                    bool fan = _runtime.FanTouched, pump = _runtime.PumpTouched;
                    _runtime.Restore(); Observe(default);
                    if (fan) VerifyCurve(CoolingChannel.Fan, default); if (pump) VerifyCurve(CoolingChannel.Pump, default);
                }
            }
            catch (Exception ex)
            {
                string message = ex.Message;
                try { _runtime.EmergencyTurbo(); Observe(default); } catch (Exception recovery) { message += "; safe Turbo unconfirmed: " + recovery.Message; }
                Volatile.Write(ref _error, "Shutdown: " + message); _trace?.Invoke(Error!);
            }
        }
        _disposed = true;
    }
}
