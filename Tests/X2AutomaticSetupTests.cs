using System.Text.Json.Nodes;
using FanControl.GigabyteWaterforce.Setup;
using FanControl.GigabyteWaterforce.Telemetry;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class X2AutomaticSetupTests
{
    [Fact]
    public void FirstMigrationCreatesEnabledDefaultsAndRepairPreservesUserEdits()
    {
        var source=JsonNode.Parse("""{"__VERSION__":"287","FanControl":{"Controls":[],"FanCurves":[]}}""")!.AsObject();
        var first=X2ProfileSetup.PrepareForRuntime(source,"/amdcpu/0/temperature/2",true);
        var fan=first["FanControl"]!["Controls"]![0]!;Assert.True(fan["Enable"]!.GetValue<bool>());Assert.False(fan["ManualControl"]!.GetValue<bool>());
        fan["Enable"]=false;fan["ManualControl"]=true;fan["ManualControlValue"]=78;fan["SelectedOffset"]=12;
        first["FanControl"]!["FanCurves"]![1]!["Points"]![0]="0,50";
        first["FanControl"]!["FanCurves"]!.AsArray().RemoveAt(6);
        var repaired=X2ProfileSetup.PrepareForRuntime(first,"/amdcpu/0/temperature/2",false);
        Assert.False(repaired["FanControl"]!["Controls"]![0]!["Enable"]!.GetValue<bool>());
        Assert.True(repaired["FanControl"]!["Controls"]![0]!["ManualControl"]!.GetValue<bool>());
        Assert.Equal(12,repaired["FanControl"]!["Controls"]![0]!["SelectedOffset"]!.GetValue<int>());
        Assert.Equal("0,50",repaired["FanControl"]!["FanCurves"]![1]!["Points"]![0]!.GetValue<string>());
        Assert.Equal(7,repaired["FanControl"]!["FanCurves"]!.AsArray().Count);
    }
    [Fact]
    public void CpuSelectionRequiresOneValidPrimarySourceWithoutInventingAReading()
    {
        var readings=new[]{new FanControlSensorReading("/amdcpu/0/temperature/2","Core (Tctl/Tdie)",50),new FanControlSensorReading("/gpu/0/temperature/0","GPU Core",60)};
        Assert.Equal(readings[0].Identifier,CpuSourceSelection.Select(readings));
        Assert.Throws<IOException>(()=>CpuSourceSelection.Select(new[]{readings[0] with{Value=null}}));
        Assert.Throws<IOException>(()=>CpuSourceSelection.Select(new[]{readings[0],readings[0] with{Identifier="/amdcpu/1/temperature/2"}}));
    }
}
