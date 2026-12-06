using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class Pump3000ProbeTests
{
    private static CpuSnapshot Cpu() => new(new(50, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 10, 30);
    [Fact]
    public void DistinctTargetMustIncreaseMeasuredSpeedAndRestoreOriginal2800Curve()
    {
        var rig = new ControlRig { PumpReadoutScale = 1.07 };
        using var session = new X2Session(rig.Transport, allowPump3000Probe: true);
        Pump3000Probe.Run(session, Fixture.Configuration, Cpu(), Cpu, default, _ => { }, _ => { });
        Assert.True(session.PumpProbeRestored); Assert.Equal(0, rig.PumpMode);
        Assert.Equal(3000, rig.CoolingWrites[1][5] * 256 + rig.CoolingWrites[1][6]);
        Assert.Equal(2800, rig.CoolingWrites[3][5] * 256 + rig.CoolingWrites[3][6]);
        Assert.Throws<InvalidOperationException>(() => session.EnterPump2800Probe(() => { }, default));
    }
    [Theory]
    [InlineData(2950)] [InlineData(3301)]
    public void AbsentResponseOrOverspeedRestoresWithoutRetry(int reported)
    {
        var rig = new ControlRig(); using var session = new X2Session(rig.Transport, allowPump3000Probe: true);
        Assert.ThrowsAny<Exception>(() => Pump3000Probe.Run(session, Fixture.Configuration, Cpu(),
            () => { if (rig.PumpMode == 1) rig.PumpOverride = reported; return Cpu(); }, default, _ => { }, _ => { }));
        Assert.True(session.PumpProbeRestored); Assert.Equal(4, rig.CoolingWrites.Length);
    }
}
