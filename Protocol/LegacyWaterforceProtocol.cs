namespace FanControl.GigabyteWaterforce.Protocol;

public sealed record LegacyReading(int FanRpm, int PumpRpm, byte FanDuty, byte PumpDuty, float LiquidTemperature);

/// <summary>Original 1044:7A4D layouts, kept separate from X II. B6 is deliberately excluded from runtime.</summary>
public static class LegacyWaterforceProtocol
{
    public static LegacyReading ParseStatus(ReadOnlySpan<byte> report)
    {
        if (report.Length < 15 || report[0] != 0x99 || report[1] != 0xDA)
            throw new InvalidDataException("Invalid Waterforce X status reply.");
        return new(report[2] | report[3] << 8, report[5] | report[6] << 8, report[8], report[9], report[13] + report[14] / 10f);
    }
    public static byte[] FanReport(int rpm, int outputLength)
    {
        if (outputLength < 16 || outputLength > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(outputLength));
        rpm = Math.Clamp(rpm, 750, 2799);
        var report = new byte[outputLength]; report[0] = 0x99; report[1] = 0xE6; report[2] = 1; report[3] = 1;
        byte[] temperatures = { 0, 30, 50, 65 };
        for (int i = 0; i < 4; i++)
        {
            report[4 + i * 3] = temperatures[i]; report[5 + i * 3] = (byte)(rpm >> 8); report[6 + i * 3] = (byte)rpm;
        }
        return report;
    }
    public static byte[][] PumpReports(bool turbo, int outputLength)
    {
        if (outputLength < 4 || outputLength > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(outputLength));
        var mode = new byte[outputLength]; var parameter = new byte[outputLength];
        mode[0] = parameter[0] = 0x99; mode[1] = parameter[1] = 0xE5;
        mode[2] = 1; mode[3] = turbo ? (byte)6 : (byte)5;
        parameter[2] = 2; parameter[3] = turbo ? (byte)4 : (byte)0;
        return new[] { mode, parameter };
    }
}
