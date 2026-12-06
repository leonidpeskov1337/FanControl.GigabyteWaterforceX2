namespace FanControl.GigabyteWaterforce.Protocol;

public sealed record CpuMeasurement(float Celsius, DateTimeOffset ObservedAt, string SensorId);

/// <summary>Only serialization. Nothing in the plugin transmits E0 automatically.</summary>
public static class HostTelemetry
{
    public static byte[] Serialize(FirmwareVersion firmware, CpuMeasurement? cpu, DateTimeOffset now,
        bool amd, byte threads, byte cores, float clockMhz, float utilization, ushort powerWatts)
    {
        firmware.Validate();
        if (cpu is null || string.IsNullOrWhiteSpace(cpu.SensorId) || !float.IsFinite(cpu.Celsius)
            || cpu.Celsius <= 0 || cpu.Celsius > 110 || cpu.ObservedAt > now
            || now - cpu.ObservedAt > TimeSpan.FromSeconds(3))
            throw new InvalidOperationException("A fresh, identified, genuine CPU temperature is required.");
        if (!float.IsFinite(clockMhz) || clockMhz < 0 || clockMhz > 10000
            || !float.IsFinite(utilization) || utilization < 0 || utilization > 100
            || threads == 0 || cores == 0 || cores > threads)
            throw new ArgumentOutOfRangeException(nameof(clockMhz), "Invalid CPU telemetry.");
        var report = WaterforceX2Protocol.Frame(0xE0);
        byte temperature = (byte)MathF.Round(cpu.Celsius);
        int clockTenths = (int)MathF.Round(clockMhz / 100f);
        if (firmware.Major == 1)
        {
            report[2] = amd ? (byte)0 : (byte)1; report[3] = temperature; report[4] = threads;
            report[5] = (byte)(clockTenths / 10); report[6] = (byte)(clockTenths % 10); report[7] = cores;
            // VRAM/liquid fields 8/9 remain unavailable (zero); never exposed as measured values.
            report[10] = (byte)MathF.Round(utilization); report[11] = (byte)powerWatts; report[12] = (byte)(powerWatts >> 8);
        }
        else
        {
            report[4] = temperature; report[6] = (byte)(clockTenths / 10); report[7] = (byte)(clockTenths % 10);
            report[11] = (byte)MathF.Round(utilization); report[12] = (byte)(powerWatts >> 8); report[13] = (byte)powerWatts;
            // Remaining fields through byte 23 are reserved/unavailable; no invented GPU measurements.
        }
        return report;
    }
}
