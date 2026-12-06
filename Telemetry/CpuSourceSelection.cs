namespace FanControl.GigabyteWaterforce.Telemetry;
public static class CpuSourceSelection
{
    public static string Select(IReadOnlyCollection<FanControlSensorReading> readings)
    {
        var candidates = readings.Where(r => r.Value.HasValue && float.IsFinite(r.Value.Value) && r.Value > 0 && r.Value <= 110 &&
            (r.Identifier.StartsWith("/amdcpu/", StringComparison.Ordinal) || r.Identifier.StartsWith("/intelcpu/", StringComparison.Ordinal)) &&
            (r.Name.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) || r.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (candidates.Length != 1) throw new IOException("A unique primary CPU temperature source is not available yet.");
        return candidates[0].Identifier;
    }
}
