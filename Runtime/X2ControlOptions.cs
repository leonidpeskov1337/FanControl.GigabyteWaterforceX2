using System.Text.Json;
using System.Text.Json.Serialization;

namespace FanControl.GigabyteWaterforce.Runtime;

public sealed record X2ControlOptions
{
    public bool EnableExperimentalX2Controls { get; init; }
    public string? ControlContract { get; init; }
    public string? CpuSensorId { get; init; }
    public string? HostDirectory { get; init; }
    public int SetupSchemaVersion { get; init; }
    /// <summary>Measured fan RPM divided by requested RPM on this cooler; the request is divided by it so the reading lands on the target.</summary>
    public double FanScale { get; init; } = 1.0;
    /// <summary>Same for the pump. Requests are still limited to 2500..3000 RPM.</summary>
    public double PumpScale { get; init; } = 1.0;
    [JsonIgnore]
    public bool UseTargetRpm => ControlContract == Setup.X2ProfileSetup.RequiredControlContract;

    public static X2ControlOptions ReadOrDisabled(string path, out string? warning)
    {
        warning = null;
        try
        {
            if (!File.Exists(path)) return new();
            if (new FileInfo(path).Length > 4096) throw new IOException("Plugin options exceed4096 bytes.");
            var options = JsonSerializer.Deserialize<X2ControlOptions>(File.ReadAllText(path), new JsonSerializerOptions
            { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow }) ?? throw new JsonException("Null plugin options.");
            if (options.ControlContract is not null && !options.UseTargetRpm) throw new JsonException("Unknown control contract.");
            if (options.UseTargetRpm && options.CpuSensorId is not (null or "auto") && !(options.CpuSensorId.StartsWith("/amdcpu/", StringComparison.Ordinal) || options.CpuSensorId.StartsWith("/intelcpu/", StringComparison.Ordinal)))
                throw new JsonException("V2 requires an identified CPU temperature sensor.");
            if (options.SetupSchemaVersion is < 0 or > 2) throw new JsonException("Unknown setup schema version.");
            if (!(options.FanScale is >= 0.8 and <= 1.25) || !(options.PumpScale is >= 0.8 and <= 1.25)) throw new JsonException("FanScale and PumpScale must be between 0.8 and 1.25.");
            return options;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = "X II controls disabled: plugin options could not be validated: " + ex.Message;
            return new();
        }
    }
}
