using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;

namespace FanControl.GigabyteWaterforce.Runtime;

// Set/Reset only change a bounded mailbox. Tick/Dispose run on the single HID polling worker.
internal sealed class X2ControlCoordinator : IX2Controls
{
    private sealed record Display(float? Fan, float? Pump);
    private sealed record Modes(CoolingMode Fan, CoolingMode Pump);
    private readonly object _requests = new();
    private readonly X2Session _session;
    private readonly X2Configuration _original;
    private readonly X2RuntimeControl _runtime;
    private readonly TimeProvider _clock;
    private readonly Action _ensureNoController;
    private readonly Action<string>? _trace;
    private int? _fanDesired;
    private CoolingMode? _pumpDesired;
    private bool _resetFan, _resetPump;
    private long _fanRevision, _pumpRevision, _fanRequestedAt;
    private int? _fanWritten;
    private CoolingMode? _pumpWritten;
    private long _fanWrittenAt;
    private int _fanResponseCount;
    private bool _fanConfirmed;
    private int? _initialPump;
    private volatile bool _faulted, _disposed;
    private bool _restorationAttempted;
    private string? _error;
    private Display _display = new(null, null);
    private Modes? _observedModes;
    public bool Faulted => _faulted;
    public string? Error => Volatile.Read(ref _error);
    public float? FanRequestPercent => Volatile.Read(ref _display).Fan;
    public float? PumpRequestPercent => Volatile.Read(ref _display).Pump;
    public CoolingMode? ObservedFanMode => Volatile.Read(ref _observedModes)?.Fan;
    public CoolingMode? ObservedPumpMode => Volatile.Read(ref _observedModes)?.Pump;

    public X2ControlCoordinator(X2Session session, X2Configuration original, TimeProvider? clock = null,
        Action? ensureNoController = null, Action<string>? trace = null)
    {
        X2ReviewedProfile.ValidateOriginal(original);
        _original = original with { FanCurve = original.FanCurve.ToArray(), PumpCurve = original.PumpCurve.ToArray() };
        _session = session; _clock = clock ?? TimeProvider.System;
        _runtime = new(session, _original, _clock);
        _ensureNoController = ensureNoController ?? KnownControllerGuard.EnsureAbsent; _trace = trace;
    }

    public bool RequestFan(float percent)
    {
        lock (_requests)
        {
            if (_faulted || _disposed) return false;
            if (!float.IsFinite(percent)) { Volatile.Write(ref _error, "Nonfinite fan request ignored."); return false; }
            int target = WaterforceX2Protocol.FanPercentToTarget(Math.Clamp(percent, 0, 100));
            target = (int)Math.Round(target / 25d) * 25;
            if (!_fanDesired.HasValue) _fanRequestedAt = _clock.GetTimestamp();
            _fanDesired = target; _resetFan = false; _fanRevision++; Volatile.Write(ref _error, null); return true;
        }
    }
    public bool RequestPump(float percent)
    {
        lock (_requests)
        {
            if (_faulted || _disposed) return false;
            if (!float.IsFinite(percent)) { Volatile.Write(ref _error, "Nonfinite pump request ignored."); return false; }
            var mode = Math.Clamp(percent, 0, 100) < 50 ? CoolingMode.Balanced : CoolingMode.Turbo;
            _pumpDesired = mode; _resetPump = false; _pumpRevision++; Volatile.Write(ref _error, null); return true;
        }
    }
    public bool RequestReset(CoolingChannel channel)
    {
        WaterforceX2Protocol.ValidateChannel(channel);
        lock (_requests)
        {
            if (_faulted || _disposed) return false;
            var display = Volatile.Read(ref _display);
            if (channel == CoolingChannel.Fan && !_fanDesired.HasValue && display.Fan is null) return true;
            if (channel == CoolingChannel.Pump && !_pumpDesired.HasValue && display.Pump is null) return true;
            if (channel == CoolingChannel.Fan) { _fanDesired = null; _resetFan = true; _fanRevision++; }
            else { _pumpDesired = null; _resetPump = true; _pumpRevision++; }
            return true;
        }
    }

    public void Tick(X2Rpm rpm, CancellationToken cancellation = default)
    {
        if (_faulted || _disposed) return;
        int? desiredFan; CoolingMode? desiredPump; bool resetFan, resetPump; long fanRevision, pumpRevision, requestedAt;
        lock (_requests)
        {
            desiredFan = _fanDesired; desiredPump = _pumpDesired; resetFan = _resetFan; resetPump = _resetPump;
            fanRevision = _fanRevision; pumpRevision = _pumpRevision; requestedAt = _fanRequestedAt;
        }
        if (!desiredFan.HasValue && !desiredPump.HasValue && !resetFan && !resetPump && !_runtime.HasOverrides) return;
        try
        {
            cancellation.ThrowIfCancellationRequested(); _ensureNoController();
            int minimumFan = _fanWritten.HasValue && _fanWritten < 1500 ? 750 : 950;
            double minimumPump = Math.Max(2500, (_initialPump ?? rpm.Pump) * 0.95);
            if (rpm.Fan < minimumFan || rpm.Fan > 2640 || rpm.Pump < minimumPump || rpm.Pump > 3300)
                throw new IOException($"Control RPM guard: fan{rpm.Fan}, pump{rpm.Pump}; minimums{minimumFan}/{minimumPump:F0}.");
            VerifyModes(cancellation);
            if (resetFan || resetPump)
            {
                if (resetFan)
                {
                    Restore(CoolingChannel.Fan);
                    lock (_requests) { if (_fanRevision == fanRevision) _resetFan = false; }
                }
                if (resetPump)
                {
                    Restore(CoolingChannel.Pump);
                    lock (_requests) { if (_pumpRevision == pumpRevision) _resetPump = false; }
                }
                if (!_runtime.HasOverrides) _initialPump = null;
                return;
            }
            if (!_runtime.HasOverrides && (rpm.Fan is < 1000 or > 1300 || rpm.Pump > 3100))
            {
                if (desiredFan.HasValue && _clock.GetElapsedTime(requestedAt) > TimeSpan.FromSeconds(20))
                    throw new IOException("Original operating range did not settle before fan entry.");
                return; // Read-only deferral; no control was attempted.
            }
            _initialPump ??= rpm.Pump;
            if (desiredPump.HasValue && desiredPump != _pumpWritten && _runtime.TrySetMode(CoolingChannel.Pump, desiredPump.Value, cancellation))
            {
                _pumpWritten = desiredPump;
                Volatile.Write(ref _display, _display with { Pump = desiredPump == CoolingMode.Turbo ? 100 : 0 });
                Emit("Pump preset requested: " + desiredPump);
            }
            if (!desiredFan.HasValue) return;
            if (_fanWritten.HasValue)
            {
                int tolerance = _fanWritten <= 1500 ? 15 : 10;
                bool matches = Math.Abs(rpm.Fan - _fanWritten.Value) <= _fanWritten.Value * tolerance / 100;
                if (_fanConfirmed && !matches) throw new IOException("Settled fan response no longer matches the requested target.");
                if (!_fanConfirmed)
                {
                    _fanResponseCount = matches ? _fanResponseCount + 1 : 0;
                    var elapsed = _clock.GetElapsedTime(_fanWrittenAt);
                    if (elapsed > TimeSpan.FromSeconds(12)) throw new IOException("Fan target response exceeded12-second window.");
                    _fanConfirmed = elapsed >= TimeSpan.FromSeconds(10) && _fanResponseCount >= 3;
                    if (!_fanConfirmed) return;
                }
            }
            int next = !_fanWritten.HasValue ? 1500 : Math.Clamp(desiredFan.Value, Math.Max(1000, _fanWritten.Value - 500), Math.Min(2400, _fanWritten.Value + 500));
            if (next == _fanWritten || !_runtime.TrySetFanTarget(next, cancellation)) return;
            _fanWritten = next; _fanWrittenAt = _clock.GetTimestamp(); _fanResponseCount = 0; _fanConfirmed = false;
            Volatile.Write(ref _display, _display with { Fan = (next - 1000) / 14f });
            Emit($"Fan target requested: {next} RPM; mode entry at1500, <=500-RPM steps after10-second response windows.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) { Fail(ex.Message); }
    }

    private void VerifyModes(CancellationToken cancellation = default)
    {
        var modes = WaterforceX2Protocol.ParseModes(_session.Query(0xDD, cancellation: cancellation));
        Volatile.Write(ref _observedModes, new(modes.Fan, modes.Pump));
        if (modes.Fan != (_fanWritten.HasValue ? CoolingMode.Customized : _original.FanMode)
            || modes.Pump != (_pumpWritten ?? _original.PumpMode))
            throw new IOException("Unexpected cooling modes; control writes are stopped.");
    }
    private void Restore(CoolingChannel? channel = null)
    {
        bool fanChanged = (channel is null or CoolingChannel.Fan) && _runtime.IsOverridden(CoolingChannel.Fan);
        _runtime.Restore(channel);
        if (channel is null or CoolingChannel.Fan) { _fanWritten = null; _fanConfirmed = false; Volatile.Write(ref _display, _display with { Fan = null }); }
        if (channel is null or CoolingChannel.Pump) { _pumpWritten = null; Volatile.Write(ref _display, _display with { Pump = null }); }
        VerifyModes();
        if (fanChanged && !WaterforceX2Protocol.ParseCurve(_session.Query(0xD9, CoolingChannel.Fan), CoolingChannel.Fan).SequenceEqual(_original.FanCurve))
            throw new IOException("Original fan curve readback mismatch.");
        Emit(channel.HasValue ? $"Original {channel} settings restored and read back." : "Original modified channels restored and read back.");
    }
    public void Fail(string reason)
    {
        if (_faulted || _disposed) return;
        _faulted = true;
        lock (_requests) { _fanDesired = null; _pumpDesired = null; _resetFan = false; _resetPump = false; }
        string recovery = "No override had been applied.";
        if (!_restorationAttempted && _runtime.HasOverrides)
        {
            _restorationAttempted = true;
            try { Restore(); recovery = "Original modified channels restored and read back."; }
            catch (Exception ex) { recovery = "RESTORATION UNCONFIRMED: " + ex.Message; }
        }
        Volatile.Write(ref _display, new(null, null));
        Volatile.Write(ref _error, reason + " " + recovery + " X II writes latched off; inspect cooling, then refresh plugin explicitly to rearm.");
        Emit(Error!);
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_restorationAttempted && _runtime.HasOverrides)
        {
            _restorationAttempted = true;
            try { Restore(); }
            catch (Exception ex) { Volatile.Write(ref _error, "Shutdown restoration unconfirmed: " + ex.Message); Emit(Error!); }
        }
        Volatile.Write(ref _display, new(null, null));
    }
    private void Emit(string message) { try { _trace?.Invoke(message); } catch { /* Logging must never interrupt control cleanup. */ } }
}
