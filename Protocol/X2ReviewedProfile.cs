using FanControl.GigabyteWaterforce.Transport;

namespace FanControl.GigabyteWaterforce.Protocol;

public static class X2ReviewedProfile
{
    public static void ValidateOriginal(X2Configuration original)
    {
        var fan = new[] { new CurvePoint(0, 1000), new CurvePoint(30, 1000), new CurvePoint(50, 1500), new CurvePoint(80, 2500) };
        var pump = new[] { new CurvePoint(0, 2800), new CurvePoint(30, 2800), new CurvePoint(50, 2800), new CurvePoint(80, 2800) };
        if (original.Identity.Firmware != new FirmwareVersion(2, 0) || original.Identity.ModelCode != 1
            || original.Identity.FanQuantity != 2 || original.FanMode != CoolingMode.Quiet || original.PumpMode != CoolingMode.Balanced
            || !original.FanCurve.SequenceEqual(fan) || !original.PumpCurve.SequenceEqual(pump))
            throw new InvalidOperationException("Configuration differs from the reviewed ICE 2.0 test proposal; review and approval must be updated before testing.");
    }
}
