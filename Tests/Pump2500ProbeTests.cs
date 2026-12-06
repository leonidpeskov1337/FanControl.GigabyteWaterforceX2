using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class Pump2500ProbeTests
{
    [Fact]
    public void LowerBoundRequiresDecreasedResponseAndRestoresOriginalCurve()
    {
        var rig = new ControlRig { PumpReadoutScale = 1.07 };
        using var session = new X2Session(rig.Transport, allowPump2500Probe: true);
        CpuSnapshot Cpu() => new(new(50, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);
        Pump2500Probe.Run(session, Fixture.Configuration, Cpu(), Cpu, default, _ => { }, _ => { });
        Assert.True(session.PumpProbeRestored); Assert.Equal(0, rig.PumpMode);
        Assert.Equal(2500, rig.CoolingWrites[1][5] * 256 + rig.CoolingWrites[1][6]);
        Assert.Equal(2800, rig.CoolingWrites[3][5] * 256 + rig.CoolingWrites[3][6]);
    }
}
