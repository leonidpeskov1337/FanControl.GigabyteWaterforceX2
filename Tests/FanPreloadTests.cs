using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class FanPreloadTests
{
    [Fact]
    public void CurveIsLoadedBeforeModeEntryAndOriginalConfigurationIsRestored()
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        CpuSnapshot Cpu() => new(new(50, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);
        FanRampTest.RunReady(session, Fixture.Configuration, _ => Cpu(), default, _ => { },
            _ => clock.Advance(TimeSpan.FromSeconds(1)), clock: clock, preloadSinglePoint: true);
        Assert.Equal(0xE6, rig.CoolingWrites[0][1]); Assert.Equal(1500, rig.CoolingWrites[0][5] * 256 + rig.CoolingWrites[0][6]);
        Assert.Equal(new byte[] {0x99,0xE5,1,1}, rig.CoolingWrites[1][..4]);
        Assert.Equal(6, rig.FanMode); Assert.Equal(0, rig.PumpMode);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] == 0xE5 && w[2] == 2 || w[1] == 0xE6 && w[3] == 2);
    }
}
