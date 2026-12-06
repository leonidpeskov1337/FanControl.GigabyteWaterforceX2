using FanControl.GigabyteWaterforce.Transport;
namespace FanControl.GigabyteWaterforce.Protocol;

/// <summary>Validated target packets for the V2 worker. No host telemetry or flash persistence.</summary>
internal sealed class X2TargetRuntime
{
    private readonly X2Session _session;
    private readonly X2Configuration _original;
    private readonly TimeProvider _clock;
    private long? _lastWrite;
    public CoolingMode FanMode { get; private set; }
    public CoolingMode PumpMode { get; private set; }
    public int? FanTarget { get; private set; }
    public int? PumpTarget { get; private set; }
    public bool FanTouched { get; private set; }
    public bool PumpTouched { get; private set; }
    public bool HasOverrides => FanTouched || PumpTouched;
    /// <param name="original">The cooler state observed now (modes the worker must track).</param>
    /// <param name="restoreBaseline">The user's real configuration to restore on release; defaults to <paramref name="original"/>.</param>
    public X2TargetRuntime(X2Session session, X2Configuration original, TimeProvider? clock = null, X2Configuration? restoreBaseline = null)
    {
        if (original.Identity.Firmware != new FirmwareVersion(2, 0) || original.Identity.ModelCode != 1 || original.Identity.FanQuantity != 2)
            throw new NotSupportedException("Target runtime is verified only for this ICE2.0 profile.");
        _session = session; _clock = clock ?? TimeProvider.System;
        var baseline = restoreBaseline ?? original;
        if (baseline.Identity != original.Identity) throw new ArgumentException("Restore baseline belongs to a different cooler identity.", nameof(restoreBaseline));
        _original = baseline with { FanCurve = baseline.FanCurve.ToArray(), PumpCurve = baseline.PumpCurve.ToArray() };
        WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, _original.FanCurve);
        WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Pump, _original.PumpCurve);
        WaterforceX2Protocol.SetTargetMode(new(2, 0), CoolingChannel.Fan, _original.FanMode);
        WaterforceX2Protocol.SetTargetMode(new(2, 0), CoolingChannel.Pump, _original.PumpMode);
        FanMode = original.FanMode; PumpMode = original.PumpMode;
    }
    private bool Ready => !_lastWrite.HasValue || _clock.GetElapsedTime(_lastWrite.Value) >= TimeSpan.FromSeconds(1);
    private static byte[] Mode(CoolingChannel channel, CoolingMode mode) => WaterforceX2Protocol.SetTargetMode(new(2, 0), channel, mode);
    private static byte[] Curve(CoolingChannel channel, int target) => WaterforceX2Protocol.SetCurve(new(2, 0), channel,
        new byte[] { 0, 30, 50, 65 }.Select(t => new CurvePoint(t, (ushort)target)).ToArray());
    private void Send(CancellationToken token, params byte[][] reports)
    { _session.WriteCoolingBatch(new(2, 0), token, reports); _lastWrite = _clock.GetTimestamp(); }
    public bool SetFan(int target, CancellationToken token)
    {
        if (target != 0 && target is < 1000 or > 2400) throw new ArgumentOutOfRangeException(nameof(target));
        if (!Ready || FanTarget == target) return false;
        FanTouched = true;
        if (target == 0) { Send(token, Mode(CoolingChannel.Fan, CoolingMode.ZeroRpm)); FanMode = CoolingMode.ZeroRpm; }
        else
        {
            var curve = Curve(CoolingChannel.Fan, target);
            if (FanMode == CoolingMode.Customized) Send(token, curve);
            else Send(token, curve, Mode(CoolingChannel.Fan, CoolingMode.Customized));
            FanMode = CoolingMode.Customized;
        }
        FanTarget = target; return true;
    }
    public bool SetPump(int target, CancellationToken token)
    {
        if (target is < 2500 or > 3000) throw new ArgumentOutOfRangeException(nameof(target));
        if (!Ready || PumpTarget == target) return false;
        PumpTouched = true; var curve = Curve(CoolingChannel.Pump, target);
        if (PumpMode == CoolingMode.Customized) Send(token, curve);
        else Send(token, Mode(CoolingChannel.Pump, CoolingMode.Customized), curve);
        PumpMode = CoolingMode.Customized; PumpTarget = target; return true;
    }
    public void Restore(CoolingChannel? channel = null)
    {
        if (FanTouched && channel is null or CoolingChannel.Fan)
        {
            var mode = _original.FanMode is CoolingMode.ZeroRpm or CoolingMode.Customized ? CoolingMode.Quiet : _original.FanMode;
            Send(default, Mode(CoolingChannel.Fan, mode), WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, _original.FanCurve));
            FanTouched = false; FanTarget = null; FanMode = mode;
        }
        if (PumpTouched && channel is null or CoolingChannel.Pump)
        {
            var mode = _original.PumpMode == CoolingMode.Customized ? CoolingMode.Balanced : _original.PumpMode;
            Send(default, Mode(CoolingChannel.Pump, mode), WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Pump, _original.PumpCurve));
            PumpTouched = false; PumpTarget = null; PumpMode = mode;
        }
    }
    public void EmergencyTurbo()
    {
        FanTouched = PumpTouched = true;
        Send(default, Mode(CoolingChannel.Fan, CoolingMode.Turbo), Mode(CoolingChannel.Pump, CoolingMode.Turbo));
        FanMode = PumpMode = CoolingMode.Turbo; FanTarget = PumpTarget = null;
    }
}
