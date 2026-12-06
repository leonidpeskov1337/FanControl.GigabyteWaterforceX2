namespace FanControl.GigabyteWaterforce.Protocol;

/// <summary>Offline requirements for the next control revision. Not a hardware write policy.</summary>
public sealed record X2PresetDefinition(string Name, CoolingChannel Channel, bool FanStop,
    IReadOnlyList<CurvePoint> Points, string Evidence, double? FanRestartCelsius = null);

public static class X2PresetPlan
{
    // Facts from the pinned protocol reference; see docs/waterforce-x2-presets.md.
    // No packet serialization, transport, or installed-control behavior is changed here.
    public static IReadOnlyList<X2PresetDefinition> Presets { get; } = Array.AsReadOnly(new[]
    {
        new X2PresetDefinition("Fans - Zero RPM", CoolingChannel.Fan, true,
            Array.AsReadOnly(new[] { new CurvePoint(65, 1000) }),
            "User CPU threshold: stop below65 C; request1000 RPM at65 C and above. Hardware stop/restart unverified.", 65),
        Curve("Fans - Quiet", CoolingChannel.Fan, new ushort[] { 1000, 1000, 1000, 1500 }, "Reference GCC curve; software reproduction pending."),
        Curve("Fans - Balanced", CoolingChannel.Fan, new ushort[] { 1200, 1200, 1400, 1800 }, "Reference GCC curve; software reproduction pending."),
        Curve("Fans - Turbo", CoolingChannel.Fan, new ushort[] { 2300, 2300, 2300, 2400 }, "Reference GCC curve; software reproduction pending."),
        Curve("Pump - Quiet", CoolingChannel.Pump, new ushort[] { 2500, 2500, 2650, 2800 }, "User Quiet curve, not a manufacturer preset; variable pump control unverified."),
        Curve("Pump - Balanced", CoolingChannel.Pump, new ushort[] { 2500, 2500, 2500, 3000 }, "Reference GCC curve; native mode tested, variable targets unverified."),
        Curve("Pump - Turbo", CoolingChannel.Pump, new ushort[] { 3000, 3000, 3000, 3000 }, "Reference nominal targets; native mode tested, actual RPM has tolerance.")
    });

    private static X2PresetDefinition Curve(string name, CoolingChannel channel, ushort[] rpm, string evidence)
    {
        byte[] temperatures = { 0, 30, 50, 65 };
        return new(name, channel, false, Array.AsReadOnly(temperatures.Select((t, i) => new CurvePoint(t, rpm[i])).ToArray()), evidence);
    }

    public static int EvaluateTarget(X2PresetDefinition preset, double cpuCelsius)
    {
        // Even a flat or stopped preset must not mask a failed temperature source.
        if (!double.IsFinite(cpuCelsius) || cpuCelsius is < 0 or > 125)
            throw new ArgumentOutOfRangeException(nameof(cpuCelsius));
        if (!Presets.Contains(preset)) throw new ArgumentException("Use a catalog preset.", nameof(preset));
        // A step at65, with no interpolation or added hysteresis. This is a fan-only
        // stop/restart policy, never a zero-RPM curve to serialize into the pump.
        if (preset.FanStop) return cpuCelsius < preset.FanRestartCelsius!.Value ? 0 : preset.Points[0].Rpm;
        var points = preset.Points;
        if (cpuCelsius <= points[0].Temperature) return points[0].Rpm;
        for (int i = 1; i < points.Count; i++)
        {
            if (cpuCelsius > points[i].Temperature) continue;
            var a = points[i - 1]; var b = points[i];
            return (int)Math.Round(a.Rpm + (b.Rpm - a.Rpm) * (cpuCelsius - a.Temperature) / (b.Temperature - a.Temperature));
        }
        return points[^1].Rpm;
    }
}
