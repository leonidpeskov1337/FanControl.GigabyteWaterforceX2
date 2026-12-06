using FanControl.GigabyteWaterforce.Transport;

namespace FanControl.GigabyteWaterforce.Protocol;

/// <summary>Experimental runtime operations for approved bounded tests. Not registered as FanControl controls yet.</summary>
public sealed class X2RuntimeControl
{
    private readonly X2Session _session;
    private readonly X2Configuration _original;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private long? _lastWrite;
    private int? _fanTarget;
    private CoolingMode? _fanMode, _pumpMode;
    private bool _fanTouched, _pumpTouched, _faulted;
    private readonly bool _preloadFanCurve;

    public X2RuntimeControl(X2Session session, X2Configuration original, TimeProvider? clock = null, bool preloadFanCurve = false)
    {
        original.Identity.Firmware.Validate();
        if (original.Identity.ModelCode != 1 || original.Identity.Firmware != new FirmwareVersion(2, 0))
            throw new NotSupportedException("Runtime control is restricted to the physically tested ICE model on firmware 2.0.");
        // Refuse to start a test if its original state cannot be restored by our command policy.
        WaterforceX2Protocol.SetMode(original.Identity.Firmware, CoolingChannel.Fan, original.FanMode);
        WaterforceX2Protocol.SetMode(original.Identity.Firmware, CoolingChannel.Pump, original.PumpMode);
        WaterforceX2Protocol.SetCurve(original.Identity.Firmware, CoolingChannel.Fan, original.FanCurve);
        _session = session;
        _original = original with { FanCurve = original.FanCurve.ToArray(), PumpCurve = original.PumpCurve.ToArray() };
        _clock = clock ?? TimeProvider.System;
        _preloadFanCurve = preloadFanCurve;
    }
    public bool TrySetFanTarget(int rpm, CancellationToken cancellation = default)
    {
        // Official ICE fan rating is 800..2400 RPM +/-10%; retain a conservative 1000-RPM request floor.
        if (rpm < 1000 || rpm > 2400) throw new ArgumentOutOfRangeException(nameof(rpm));
        rpm = (int)Math.Round(rpm / 25d) * 25;
        lock (_gate)
        {
            cancellation.ThrowIfCancellationRequested();
            if (_fanTarget == rpm || !Ready()) return false;
            var points = new byte[] { 0, 30, 50, 80 }.Select(t => new CurvePoint(t, (ushort)rpm)).ToArray();
            var curve = WaterforceX2Protocol.SetCurve(_original.Identity.Firmware, CoolingChannel.Fan, points);
            var mode = WaterforceX2Protocol.SetMode(_original.Identity.Firmware, CoolingChannel.Fan, CoolingMode.Customized);
            _fanTouched = true;
            // Once this session entered Customized, update its curve without reselecting the mode.
            // This avoids redundant mode transitions during future continuous control; it is not proof of a dip's cause.
            if (_fanMode == CoolingMode.Customized) Send(cancellation, curve);
            else if (_preloadFanCurve) Send(cancellation, curve, mode);
            else Send(cancellation, mode, curve);
            _fanTarget = rpm; _fanMode = CoolingMode.Customized; return true;
        }
    }
    public bool TrySetMode(CoolingChannel channel, CoolingMode mode, CancellationToken cancellation = default)
    {
        // Customized mode is entered only together with a complete validated flat fan curve.
        if (mode == CoolingMode.Customized) throw new ArgumentException("Use a validated fan target for custom mode.");
        var report = WaterforceX2Protocol.SetMode(_original.Identity.Firmware, channel, mode);
        lock (_gate)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((channel == CoolingChannel.Fan ? _fanMode : _pumpMode) == mode || !Ready()) return false;
            if (channel == CoolingChannel.Fan) _fanTouched = true; else _pumpTouched = true;
            Send(cancellation, report);
            if (channel == CoolingChannel.Fan) { _fanMode = mode; _fanTarget = null; } else _pumpMode = mode;
            return true;
        }
    }
    private bool Ready()
    {
        if (_faulted) throw new InvalidOperationException("A write failed; verify hardware state and explicitly recover before further control.");
        return _lastWrite is null || _clock.GetElapsedTime(_lastWrite.Value) >= TimeSpan.FromSeconds(1);
    }
    private void Send(CancellationToken cancellation, params byte[][] reports)
    {
        try { _session.WriteCoolingBatch(_original.Identity.Firmware, cancellation, reports); _lastWrite = _clock.GetTimestamp(); }
        catch { _faulted = true; throw; } // Never retry a partially applied cooling batch automatically.
    }
    public bool HasOverrides { get { lock (_gate) return _fanTouched || _pumpTouched; } }
    public bool IsOverridden(CoolingChannel channel)
    {
        WaterforceX2Protocol.ValidateChannel(channel);
        lock (_gate) return channel == CoolingChannel.Fan ? _fanTouched : _pumpTouched;
    }

    public void Restore(CoolingChannel? channel = null)
    {
        if (channel.HasValue) WaterforceX2Protocol.ValidateChannel(channel.Value);
        lock (_gate)
        {
            if (_fanTouched && (channel is null or CoolingChannel.Fan))
            {
                Send(CancellationToken.None, WaterforceX2Protocol.SetMode(_original.Identity.Firmware, CoolingChannel.Fan, CoolingMode.Customized),
                    WaterforceX2Protocol.SetCurve(_original.Identity.Firmware, CoolingChannel.Fan, _original.FanCurve),
                    WaterforceX2Protocol.SetMode(_original.Identity.Firmware, CoolingChannel.Fan, _original.FanMode));
                _fanTouched = false;
                _fanTarget = null; _fanMode = null;
            }
            if (_pumpTouched && (channel is null or CoolingChannel.Pump))
            {
                Send(CancellationToken.None, WaterforceX2Protocol.SetMode(_original.Identity.Firmware, CoolingChannel.Pump, _original.PumpMode));
                _pumpTouched = false;
                _pumpMode = null;
            }
            if (channel is null) { _fanTarget = null; _fanMode = null; _pumpMode = null; }
            // This is a best-effort volatile rollback, not a hardware safety guarantee or acknowledgement.
        }
    }
}
