using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class FanStopProbeTests
{
    private static CpuSnapshot Cpu(float t=50) => new(new(t,DateTimeOffset.UtcNow,"/amdcpu/0/temperature/2"),4000,5,30);
    [Fact]
    public void SyntheticStopRestartRestoresFanOnlyAndProvesFallbackBeforeStopping()
    {
        var rig=new ControlRig(); using var s=new X2Session(rig.Transport,allowTargetRpmControls:true); var clock=new ManualClock();
        FanStopProbe.RunReady(s,Fixture.Configuration,_=>Cpu(),default,_=>{},_=>clock.Advance(TimeSpan.FromSeconds(1)),clock);
        Assert.Equal(4,rig.CoolingWrites[0][3]);
        Assert.Contains(rig.CoolingWrites,w=>w[1]==0xE5&&w[2]==1&&w[3]==7);
        Assert.DoesNotContain(rig.CoolingWrites,w=>w[1]==0xE5&&w[2]==2||w[1]==0xE6&&w[3]==2);
        Assert.Equal(6,rig.FanMode); Assert.Equal(0,rig.PumpMode);
    }
    [Fact]
    public void TemperatureRiseWhileStoppedImmediatelyRestoresOriginalFan()
    {
        var rig=new ControlRig(); using var s=new X2Session(rig.Transport,allowTargetRpmControls:true);var clock=new ManualClock();
        Assert.Throws<IOException>(()=>FanStopProbe.RunReady(s,Fixture.Configuration,_=>Cpu(rig.FanMode==7?61:50),default,_=>{},_=>clock.Advance(TimeSpan.FromSeconds(1)),clock));
        Assert.Equal(6,rig.FanMode);
    }
    [Fact]
    public void PumpZeroModeAndZeroPumpCurvesRemainForbiddenInTargetRole()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>WaterforceX2Protocol.SetTargetMode(new(2,0),CoolingChannel.Pump,CoolingMode.ZeroRpm));
        Assert.Throws<ArgumentOutOfRangeException>(()=>WaterforceX2Protocol.SetCurve(new(2,0),CoolingChannel.Pump,new byte[]{0,30,50,65}.Select(t=>new CurvePoint(t,0)).ToArray()));
    }
}
