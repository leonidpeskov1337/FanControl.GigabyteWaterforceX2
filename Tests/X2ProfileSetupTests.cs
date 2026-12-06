using System.Globalization;
using System.Text.Json.Nodes;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Setup;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class X2ProfileSetupTests
{
    private const string Cpu = "/amdcpu/0/temperature/2";
    private static JsonObject Profile() => JsonNode.Parse("""
        {"__VERSION__":"287","UnknownSetting":{"keep":[1,2]},"FanControl":{
          "Controls":[{"Identifier":"/motherboard/control/0","Enable":true,"ManualControl":true,"ManualControlValue":78}],
          "FanCurves":[{"Name":"My curve","Percent":37,"CommandMode":0}],
          "FanSensors":[{"Identifier":"/motherboard/fan/0","NickName":"Keep me"}]}}
        """)!.AsObject();

    [Fact]
    public void AddsAllPresetsAndMappingsWithoutMutatingSourceOrUnrelatedSettings()
    {
        var source = Profile(); string original = source.ToJsonString();
        var prepared = X2ProfileSetup.Prepare(source, Cpu);
        Assert.Equal(original, source.ToJsonString());
        Assert.True(JsonNode.DeepEquals(source["UnknownSetting"], prepared["UnknownSetting"]));
        Assert.True(JsonNode.DeepEquals(source["FanControl"]!["Controls"]![0], prepared["FanControl"]!["Controls"]![0]));
        Assert.True(JsonNode.DeepEquals(source["FanControl"]!["FanSensors"], prepared["FanControl"]!["FanSensors"]));
        Assert.Equal(8, prepared["FanControl"]!["FanCurves"]!.AsArray().Count);
        var controls = prepared["FanControl"]!["Controls"]!.AsArray().OfType<JsonObject>().Skip(1).ToArray();
        Assert.Equal(2, controls.Length);
        foreach (var control in controls)
        {
            Assert.False(control["Enable"]!.GetValue<bool>()); Assert.False(control["ManualControl"]!.GetValue<bool>());
            Assert.StartsWith("GigabyteWaterforce/GigabyteWaterforce/", control["PairedFanSensor"]!["Identifier"]!.GetValue<string>());
            Assert.NotNull(control["SelectedFanCurve"]);
        }
    }

    [Fact]
    public void RepeatedSetupAfterJsonRoundTripDoesNotDuplicateAnything()
    {
        var first = X2ProfileSetup.Prepare(Profile(), Cpu);
        var second = X2ProfileSetup.Prepare(JsonNode.Parse(first.ToJsonString())!.AsObject(), Cpu);
        Assert.True(JsonNode.DeepEquals(first, second));
    }

    [Fact]
    public void ExistingOwnControlKeepsNicknameAndCurveButCannotReplayActiveManualRequest()
    {
        var source = Profile();
        source["FanControl"]!["Controls"]!.AsArray().Add(new JsonObject
        {
            ["Identifier"] = X2ProfileSetup.FanId, ["NickName"] = "My radiator", ["Enable"] = true,
            ["ManualControl"] = true, ["ManualControlValue"] = 78,
            ["SelectedOffset"] = 20, ["MinimumPercent"] = 90, ["MaximumPercent"] = 95,
            ["ForceApply"] = true, ["Calibration"] = new JsonObject { ["old"] = true },
            ["SelectedFanCurve"] = new JsonObject { ["Name"] = "My curve" }
        });
        var control = X2ProfileSetup.Prepare(source, Cpu)["FanControl"]!["Controls"]![1]!;
        Assert.Equal("My radiator", control["NickName"]!.GetValue<string>());
        Assert.Equal("My curve", control["SelectedFanCurve"]!["Name"]!.GetValue<string>());
        Assert.Equal(78, control["ManualControlValue"]!.GetValue<int>());
        Assert.False(control["Enable"]!.GetValue<bool>()); Assert.False(control["ManualControl"]!.GetValue<bool>());
        Assert.Equal(0, control["SelectedOffset"]!.GetValue<int>());
        Assert.Equal(0, control["MinimumPercent"]!.GetValue<int>());
        Assert.Equal(100, control["MaximumPercent"]!.GetValue<int>());
        Assert.Null(control["Calibration"]); Assert.False(control["ForceApply"]!.GetValue<bool>());
    }

    [Fact]
    public void EditedOrDuplicateManagedCurveFailsWithoutChangingInput()
    {
        var source = X2ProfileSetup.Prepare(Profile(), Cpu);
        source["FanControl"]!["FanCurves"]![1]!["IdleFanSpeed"] = 99;
        string before = source.ToJsonString();
        Assert.Throws<InvalidDataException>(() => X2ProfileSetup.Prepare(source, Cpu));
        Assert.Equal(before, source.ToJsonString());
        var duplicate = X2ProfileSetup.Prepare(Profile(), Cpu);
        var curves = duplicate["FanControl"]!["FanCurves"]!.AsArray(); curves.Add(curves[1]!.DeepClone());
        Assert.Throws<InvalidDataException>(() => X2ProfileSetup.Prepare(duplicate, Cpu));
    }

    [Theory]
    [InlineData("286")] [InlineData("288")]
    public void UninspectedHostSchemaFailsClosed(string version)
    {
        var source = Profile(); source["__VERSION__"] = version;
        Assert.Throws<NotSupportedException>(() => X2ProfileSetup.Prepare(source, Cpu));
    }

    [Fact]
    public void TriggerStartsAtExactly65EvenWithHostsStrictInitialComparison()
    {
        var trigger = X2ProfileSetup.Prepare(Profile(), Cpu)["FanControl"]!["FanCurves"]![1]!;
        double threshold = trigger["LoadTemperature"]!.GetValue<double>();
        Assert.False((double)MathF.BitDecrement(65f) > threshold);
        Assert.True(65d > threshold);
        Assert.Equal(0, trigger["IdleFanSpeed"]!.GetValue<int>());
        // Proposed runtime quantization converts the integer42% host trigger output to1000 RPM.
        double rpm = trigger["LoadFanSpeed"]!.GetValue<int>() * 24d;
        Assert.Equal(1000d, Math.Round(rpm / 25) * 25);
    }

    [Fact]
    public void GraphPointFormatRemainsInvariantAndDraftCannotClaimToBeInstallable()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var draft = X2ProfileSetup.CreateDraft(Profile(), Cpu);
            Assert.False(draft["Installable"]!.GetValue<bool>());
            Assert.Null(draft["FanControl"]); // A draft is intentionally not an importable FanControl profile.
            var points = draft["Profile"]!["FanControl"]!["FanCurves"]![2]!["Points"]!.AsArray();
            Assert.Equal("0,41.666666666666664", points[0]!.GetValue<string>());
            Assert.Equal(X2ProfileSetup.RequiredControlContract, draft["RequiredControlContract"]!.GetValue<string>());
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData(CoolingChannel.Pump, 0)] [InlineData(CoolingChannel.Pump, 2499)]
    [InlineData(CoolingChannel.Pump, 3001)] [InlineData(CoolingChannel.Fan, 999)] [InlineData(CoolingChannel.Fan, 2401)]
    public void ProposedMappingRejectsUnsafeTargets(CoolingChannel channel, int rpm) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => X2ProfileSetup.TargetPercent(channel, rpm));

    [Fact]
    public void InstalledV1MappingCanBePreparedWithoutAddingIncompatibleCurves()
    {
        var source = Profile(); string original = source.ToJsonString();
        var paired = X2ProfileSetup.PrepareCurrentSensorMapping(source);
        Assert.Equal(original, source.ToJsonString());
        Assert.True(JsonNode.DeepEquals(source["FanControl"]!["FanCurves"], paired["FanControl"]!["FanCurves"]));
        Assert.True(JsonNode.DeepEquals(paired, X2ProfileSetup.PrepareCurrentSensorMapping(paired)));
        foreach (var control in paired["FanControl"]!["Controls"]!.AsArray().Skip(1))
        {
            Assert.False(control!["Enable"]!.GetValue<bool>()); Assert.False(control["ManualControl"]!.GetValue<bool>());
            Assert.Equal(0, control["ManualControlValue"]!.GetValue<int>()); Assert.Null(control["SelectedFanCurve"]);
        }
    }
}
