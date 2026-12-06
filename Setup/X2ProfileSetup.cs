using System.Globalization;
using System.Text.Json.Nodes;
using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce.Setup;

/// <summary>Pure V287 profile preparation. Never writes a profile or accesses a device.</summary>
public static class X2ProfileSetup
{
    public const string RequiredControlContract = "X2TargetRpmV2";
    public const string CurvePrefix = "Waterforce X II / ";
    public const string FanId = "GigabyteWaterforce/GigabyteWaterforce/X2FanTarget";
    public const string PumpId = "GigabyteWaterforce/GigabyteWaterforce/X2PumpPreset";

    // Compatible with the installed V1 DLL. No new curves or changed percentage meanings.
    public static JsonObject PrepareCurrentSensorMapping(JsonObject original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original["__VERSION__"]?.ToString() != "287") throw new NotSupportedException("Only V287 is supported.");
        var result = (JsonObject)original.DeepClone();
        var controls = result["FanControl"]?["Controls"] as JsonArray ?? throw new InvalidDataException("Controls must be an array.");
        ConfigureControl(controls, FanId, "Radiator Fan Target", "GigabyteWaterforce/GigabyteWaterforce/FanRpm", null);
        ConfigureControl(controls, PumpId, "Pump Preset (0 Balanced / 100 Turbo)", "GigabyteWaterforce/GigabyteWaterforce/PumpRpm", null);
        return result;
    }

    public static JsonObject Prepare(JsonObject original, string cpuSensorId, bool preserveEditedPresets = false)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (string.IsNullOrWhiteSpace(cpuSensorId) || !cpuSensorId.StartsWith('/') || cpuSensorId.Contains('\n'))
            throw new ArgumentException("An explicit verified CPU sensor identifier is required.", nameof(cpuSensorId));
        if (original["__VERSION__"]?.ToString() != "287")
            throw new NotSupportedException("Only the inspected FanControl V287 profile schema is supported.");
        var result = (JsonObject)original.DeepClone();
        var settings = result["FanControl"] as JsonObject ?? throw new InvalidDataException("FanControl settings missing.");
        var curves = settings["FanCurves"] as JsonArray ?? throw new InvalidDataException("FanCurves must be an array.");
        var controls = settings["Controls"] as JsonArray ?? throw new InvalidDataException("Controls must be an array.");
        foreach (var preset in X2PresetPlan.Presets)
        {
            var curve = CreateCurve(preset, cpuSensorId);
            var existing = curves.OfType<JsonObject>().Where(c => c["Name"]?.GetValue<string>() == curve["Name"]!.GetValue<string>()).ToArray();
            if (existing.Length > 1 || (existing.Length == 1 && !preserveEditedPresets && !JsonNode.DeepEquals(existing[0], curve)))
                throw new InvalidDataException("Managed preset name conflicts with an existing or edited curve: " + curve["Name"]);
            if (existing.Length == 0) curves.Add(curve);
        }
        ConfigureControl(controls, FanId, "Radiator Fan Target", "GigabyteWaterforce/GigabyteWaterforce/FanRpm", "Fans - Quiet");
        ConfigureControl(controls, PumpId, "Pump Target", "GigabyteWaterforce/GigabyteWaterforce/PumpRpm", "Pump - Balanced");
        return result;
    }

    public static JsonObject PrepareForRuntime(JsonObject original, string cpuSensorId, bool firstMigration)
    {
        var result = Prepare(original, cpuSensorId, preserveEditedPresets: true);
        foreach (var control in result["FanControl"]!["Controls"]!.AsArray().OfType<JsonObject>())
        {
            string? id = control["Identifier"]?.GetValue<string>();
            if (id is not (FanId or PumpId)) continue;
            control["Enable"] = true; control["ManualControl"] = false;
            if (!firstMigration)
            {
                var previous = original["FanControl"]!["Controls"]!.AsArray().OfType<JsonObject>().SingleOrDefault(c => c["Identifier"]?.GetValue<string>() == id);
                if (previous is not null)
                    foreach (string property in new[] { "Enable", "ManualControl", "ManualControlValue", "SelectedFanCurve", "SelectedOffset", "SelectedStart", "SelectedStop", "MinimumPercent", "MaximumPercent", "SelectedCommandStepUp", "SelectedCommandStepDown", "Calibration", "ForceApply" })
                        if (previous.ContainsKey(property)) control[property] = previous[property]?.DeepClone();
            }
            if (firstMigration) control["SelectedFanCurve"] = new JsonObject { ["Name"] = CurvePrefix + (id == FanId ? "Fans - Quiet" : "Pump - Balanced") };
            if (id == PumpId && control["NickName"]?.GetValue<string>() == "Pump Preset (0 Balanced / 100 Turbo)") control["NickName"] = "Pump RPM Target";
        }
        return result;
    }

    private static void ConfigureControl(JsonArray controls, string id, string name, string speedId, string? defaultPreset)
    {
        var matches = controls.OfType<JsonObject>().Where(c => c["Identifier"]?.GetValue<string>() == id).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("Duplicate Waterforce control identifier: " + id);
        JsonObject control;
        if (matches.Length == 0)
        {
            control = new JsonObject
            {
                ["NickName"] = name,
                ["Identifier"] = id,
                ["IsHidden"] = false,
                ["SelectedOffset"] = 0,
                ["SelectedStart"] = 0,
                ["SelectedStop"] = 0,
                ["MinimumPercent"] = 0,
                ["MaximumPercent"] = 100,
                ["SelectedCommandStepUp"] = 100,
                ["SelectedCommandStepDown"] = 100,
                ["ManualControlValue"] = defaultPreset is null ? 0 : 50,
                ["ForceApply"] = false,
                ["Calibration"] = null,
                ["SelectedFanCurve"] = null
            };
            controls.Add(control);
        }
        else control = matches[0];
        // A prepared profile must not replay old active78% requests or start a cooling test.
        // Activation belongs to a separately verified V2 runtime/deployment, not provisioning.
        control["Enable"] = false;
        control["ManualControl"] = false;
        // V1 calibration/offsets and host ramp limits cannot be reused with the proposed V2 mapping.
        // Normalize only our two cards; leave motherboard/GPU controls and their calibration intact.
        if (defaultPreset is not null)
        {
            control["SelectedOffset"] = 0;
            control["SelectedStart"] = 0; control["SelectedStop"] = 0;
            control["MinimumPercent"] = 0; control["MaximumPercent"] = 100;
            control["SelectedCommandStepUp"] = 100; control["SelectedCommandStepDown"] = 100;
            control["ForceApply"] = false; control["Calibration"] = null;
        }
        control["PairedFanSensor"] = new JsonObject { ["Identifier"] = speedId };
        if (defaultPreset is not null) control["SelectedFanCurve"] ??= new JsonObject { ["Name"] = CurvePrefix + defaultPreset };
    }

    public static double TargetPercent(CoolingChannel channel, int rpm)
    {
        // Proposed V2 logical request contract, NOT installed V1 mapping or measured PWM.
        if (channel == CoolingChannel.Fan && (rpm == 0 || rpm is >= 1000 and <= 2400)) return rpm / 24d;
        if (channel == CoolingChannel.Pump && rpm is >= 2500 and <= 3000) return (rpm - 2500) / 5d;
        throw new ArgumentOutOfRangeException(nameof(rpm), "Target is outside the proposed channel envelope.");
    }

    private static JsonObject CreateCurve(X2PresetDefinition preset, string cpuSensorId)
    {
        var curve = new JsonObject
        {
            ["Name"] = CurvePrefix + preset.Name,
            ["IsHidden"] = false,
            ["CommandMode"] = 0,
            ["SelectedTempSource"] = new JsonObject { ["Identifier"] = cpuSensorId }
        };
        if (preset.FanStop)
        {
            // Host startup uses a strict '>' comparison with a float temperature source.
            // The preceding double makes65.0f restart immediately while every float below65 stays off.
            double threshold = Math.BitDecrement(preset.FanRestartCelsius!.Value);
            curve["LoadTemperature"] = threshold; curve["IdleTemperature"] = threshold;
            curve["LoadFanSpeed"] = (int)Math.Ceiling(TargetPercent(CoolingChannel.Fan, 1000));
            curve["IdleFanSpeed"] = 0;
            curve["ResponseTimeConfig"] = new JsonObject { ["ResponseTimeUp"] = 0, ["ResponseTimeDown"] = 0 };
        }
        else
        {
            curve["Points"] = new JsonArray(preset.Points.Select(p => (JsonNode?)JsonValue.Create(
                p.Temperature.ToString(CultureInfo.InvariantCulture) + "," + TargetPercent(preset.Channel, p.Rpm).ToString("R", CultureInfo.InvariantCulture))).ToArray());
            curve["MinimumTemperature"] = 0; curve["MaximumTemperature"] = 125; curve["MaximumCommand"] = 100;
            curve["HysteresisConfig"] = new JsonObject
            {
                ["HysteresisValueUp"] = 0,
                ["HysteresisValueDown"] = 0,
                ["IgnoreHysteresisAtLimits"] = true,
                ["ResponseTimeUp"] = 0,
                ["ResponseTimeDown"] = 0
            };
        }
        return curve;
    }

    public static JsonObject CreateDraft(JsonObject original, string cpuSensorId) => new()
    {
        ["Status"] = "blocked-pending-verified-runtime",
        ["Installable"] = false,
        ["RequiredControlContract"] = RequiredControlContract,
        ["Reason"] = "Installed V1 uses different percentage meanings. V2 fan stop/restart, pump targets, CPU watchdog and runtime transition handling are not verified. Do not import this draft into FanControl.",
        ["Profile"] = Prepare(original, cpuSensorId)
    };
}
