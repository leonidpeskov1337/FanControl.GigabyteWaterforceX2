namespace FanControl.GigabyteWaterforce.Protocol;

public enum WaterforceGeneration { X, X2 }
public enum CoolingChannel : byte { Fan = 1, Pump = 2 }
public enum CoolingMode : byte
{
    Balanced = 0, Customized = 1, Default = 2, FixedRpm = 3,
    Turbo = 4, Performance = 5, Quiet = 6, ZeroRpm = 7
}
public readonly record struct FirmwareVersion(byte Major, byte Minor)
{
    public override string ToString() => $"{Major}.{Minor}";
    public void Validate()
    {
        if (Major is not (1 or 2)) throw new NotSupportedException($"Unverified firmware family {this}.");
    }
}
public readonly record struct CurvePoint(byte Temperature, ushort Rpm);
// FanQuantity is the raw C7 reply code; its encoding is not established as a physical count.
public sealed record X2Identity(FirmwareVersion Firmware, byte ModelCode, byte FanQuantity)
{
    public string Model => ModelCode switch
    {
        0 => "AORUS WATERFORCE X II 240",
        1 => "AORUS WATERFORCE X II 360I/ICE",
        2 => "AORUS WATERFORCE X II 360",
        _ => $"AORUS WATERFORCE X II (unknown model {ModelCode})"
    };
}
public sealed record X2Rpm(int Fan, int Pump);

/// <summary>Independent implementation of documented protocol facts. See docs/waterforce-x2-development.md.</summary>
public static class WaterforceX2Protocol
{
    public const int InputLength = 256;
    public const int OutputLength = 6144;
    public const byte ReportId = 0x99;
    public static WaterforceGeneration? Identify(int vendor, int product) => (vendor, product) switch
    {
        (0x1044, 0x7A4D) => WaterforceGeneration.X,
        (0x0414, 0x7A5E) => WaterforceGeneration.X2,
        _ => null
    };

    public static void ValidateReportLengths(int input, int output)
    {
        if (input != InputLength || output != OutputLength)
            throw new NotSupportedException($"Unexpected X II report sizes: input={input}, output={output}.");
    }

    public static byte[] Query(byte command, CoolingChannel? channel = null)
    {
        if (command == 0xD9)
        {
            ValidateChannel(channel ?? throw new ArgumentException("D9 requires a channel."));
            return Frame(command, (byte)channel.Value);
        }
        if (channel.HasValue || command is not (0xD6 or 0xDE or 0xC7 or 0xDA or 0xDD))
            throw new ArgumentException("Not an allowed read-only query.");
        return Frame(command);
    }

    internal static byte[] Frame(params byte[] payload)
    {
        if (payload.Length is < 1 or > OutputLength - 1) throw new ArgumentException("Invalid payload length.");
        var report = new byte[OutputLength];
        report[0] = ReportId;
        payload.CopyTo(report, 1);
        return report;
    }

    public static void ValidateReply(ReadOnlySpan<byte> reply, byte command)
    {
        if (reply.Length != InputLength || reply[0] != ReportId || reply[1] != command)
            throw new InvalidDataException($"Invalid or truncated reply to {command:X2} (length {reply.Length}).");
    }

    public static FirmwareVersion ParseFirmware(ReadOnlySpan<byte> reply)
    {
        ValidateReply(reply, 0xD6);
        return new(reply[2], reply[3]); // Unknown families remain readable, but cannot serialize controls.
    }

    public static byte ParseModel(ReadOnlySpan<byte> reply) { ValidateReply(reply, 0xDE); return reply[2]; }
    public static byte ParseFanQuantity(ReadOnlySpan<byte> reply) { ValidateReply(reply, 0xC7); return reply[2]; }
    public static X2Rpm ParseRpm(ReadOnlySpan<byte> reply)
    {
        ValidateReply(reply, 0xDA);
        return new(Read24(reply, 2), Read24(reply, 5));
    }
    private static int Read24(ReadOnlySpan<byte> bytes, int offset) =>
        bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16;

    public static (CoolingMode Fan, CoolingMode Pump) ParseModes(ReadOnlySpan<byte> reply)
    {
        ValidateReply(reply, 0xDD);
        if (reply[2] > 7 || reply[3] > 7) throw new InvalidDataException("Unknown operating mode.");
        // Keep raw 3: normalizing it to Balanced would lose information needed for rollback.
        return ((CoolingMode)reply[2], (CoolingMode)reply[3]);
    }

    public static CurvePoint[] ParseCurve(ReadOnlySpan<byte> reply, CoolingChannel channel)
    {
        ValidateChannel(channel);
        ValidateReply(reply, 0xD9);
        if (reply[2] != (byte)channel) throw new InvalidDataException("Wrong custom curve channel.");
        var points = new CurvePoint[4];
        for (int i = 0; i < 4; i++)
        {
            int offset = 4 + 3 * i;
            points[i] = new(reply[offset], (ushort)(reply[offset + 1] << 8 | reply[offset + 2]));
        }
        return points; // Preserve observed configuration, even if it is outside our write policy.
    }

    public static byte[] SetMode(FirmwareVersion firmware, CoolingChannel channel, CoolingMode mode)
    {
        firmware.Validate(); ValidateChannel(channel);
        bool supported = channel == CoolingChannel.Pump
            ? mode is CoolingMode.Balanced or CoolingMode.Turbo
            : mode is CoolingMode.Balanced or CoolingMode.Customized or CoolingMode.Default
                or CoolingMode.Turbo or CoolingMode.Performance or CoolingMode.Quiet;
        if (!supported) throw new ArgumentOutOfRangeException(nameof(mode), "Mode is not enabled by the verified command policy.");
        return Frame(0xE5, (byte)channel, (byte)mode);
    }

    public static byte[] SetTargetMode(FirmwareVersion firmware, CoolingChannel channel, CoolingMode mode)
    {
        if (firmware != new FirmwareVersion(2, 0)) throw new NotSupportedException("Target control requires verified ICE firmware2.0.");
        ValidateChannel(channel);
        bool allowed = channel == CoolingChannel.Pump
            ? mode is CoolingMode.Balanced or CoolingMode.Turbo or CoolingMode.Customized
            : mode is CoolingMode.Balanced or CoolingMode.Turbo or CoolingMode.Customized or CoolingMode.Quiet or CoolingMode.ZeroRpm or CoolingMode.Default or CoolingMode.Performance;
        if (!allowed) throw new ArgumentOutOfRangeException(nameof(mode));
        return Frame(0xE5, (byte)channel, (byte)mode);
    }

    public static byte[] SetCurve(FirmwareVersion firmware, CoolingChannel channel, IReadOnlyList<CurvePoint> points)
    {
        firmware.Validate(); ValidateChannel(channel);
        if (points.Count != 4) throw new ArgumentException("Exactly four curve points are required.");
        var payload = new byte[15]; payload[0] = 0xE6; payload[2] = (byte)channel;
        for (int i = 0; i < 4; i++)
        {
            var point = points[i];
            if (point.Temperature > 100 || (i > 0 && point.Temperature <= points[i - 1].Temperature))
                throw new ArgumentException("Temperatures must be strictly increasing in 0..100 C.");
            // These are the researched protocol envelope, NOT mechanical ratings or validated pump minima.
            // ICE runtime fan targets are capped at 2400 in X2RuntimeControl. This serializer also
            // preserves the originally captured vendor curve's 2500-RPM point for exact rollback.
            // Pump curves are serialized for offline analysis only; runtime policy refuses their transmission.
            int minimum = channel == CoolingChannel.Fan ? 1000 : 2500;
            int maximum = channel == CoolingChannel.Fan ? 2800 : 3000;
            if (point.Rpm < minimum || point.Rpm > maximum) throw new ArgumentOutOfRangeException(nameof(points));
            int offset = 3 + i * 3;
            payload[offset] = point.Temperature;
            payload[offset + 1] = (byte)(point.Rpm >> 8);
            payload[offset + 2] = (byte)point.Rpm;
        }
        return Frame(payload);
    }

    public static int FanPercentToTarget(float percent)
    {
        ValidatePercent(percent);
        // Normalized target-RPM demand, not measured electrical PWM duty or calibrated physical response.
        return 1000 + (int)MathF.Round(percent * 14f); // Conservative ICE request range; not calibrated PWM duty.
    }
    public static void ValidatePercent(float percent)
    {
        if (!float.IsFinite(percent) || percent < 0 || percent > 100)
            throw new ArgumentOutOfRangeException(nameof(percent));
    }
    internal static void ValidateChannel(CoolingChannel channel)
    {
        if (channel is not (CoolingChannel.Fan or CoolingChannel.Pump)) throw new ArgumentOutOfRangeException(nameof(channel));
    }
}
