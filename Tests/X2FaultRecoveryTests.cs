using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;

public class X2FaultRecoveryTests
{
    private static CpuSnapshot Cpu(float t = 50) => new(new(t, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);
    private static void Steps(X2TargetCoordinator c, ControlRig r, ManualClock clock, int n) { for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); } }
    private static void LowFan(X2TargetCoordinator c, ControlRig r, ManualClock clock, int n)
    { for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(new X2Rpm(600, r.Rpm.Pump)); } }

    [Fact]
    public void OneOrTwoLowFanSamplesDoNotFaultButThreeDoAndReportTheRpm()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        LowFan(c, r, clock, 2); Assert.False(c.Faulted);
        Steps(c, r, clock, 1);                     // a normal sample resets the count
        LowFan(c, r, clock, 2); Assert.False(c.Faulted);
        LowFan(c, r, clock, 1); Assert.True(c.Faulted);
        Assert.Contains("fan 600", c.Error); Assert.Equal(4, r.FanMode);
    }

    [Fact]
    public void FaultMessageListsTheLastRpmSamples()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        LowFan(c, r, clock, 3);
        Assert.True(c.Faulted);
        Assert.Contains("Last 12 samples (fan/pump, oldest first)", c.Error);
        Assert.Contains(", 600/", c.Error);
    }

    [Theory]
    [InlineData(1147, 0)] [InlineData(1147, 3400)] [InlineData(2700, 2700)]
    public void RpmGuardNeedsThreeOutOfRangeSamplesAndThenRecovers(int fan, int pump)
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        void Bad(int n) { for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(new X2Rpm(fan, pump)); } }
        Bad(2); Steps(c, r, clock, 1); Bad(2); Assert.False(c.Faulted);
        Bad(1); Assert.True(c.Faulted); Assert.Contains("RPM guard", c.Error); Assert.Equal(4, r.FanMode);
        Steps(c, r, clock, 61); Assert.False(c.Faulted);
    }

    [Theory]
    [InlineData(1)] [InlineData(5)] [InlineData(40)]
    public void RequestedFanSpeedNeverDropsBelowTheMinimum(float percent)
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(percent); Steps(c, r, clock, 30);
        Assert.Equal(X2TargetCoordinator.MinFanRequest, r.Target); Assert.False(c.Faulted);
    }

    [Fact]
    public void SmallOrFrequentFanChangesAreNotWrittenButLargeOnesAre()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30); Assert.Equal(1200, r.Target);
        int writes = r.CoolingWrites.Length;
        c.RequestFan(51); Steps(c, r, clock, 10);   // 1225 RPM, inside the 50 RPM deadband
        Assert.Equal(writes, r.CoolingWrites.Length); Assert.Equal(51, c.FanRequestPercent);
        c.RequestFan(55); Steps(c, r, clock, 10);   // 1325 RPM
        Assert.Equal(1325, r.Target); Assert.False(c.Faulted);
    }

    [Fact]
    public void SmallPumpChangesAreNotWrittenButLargeOnesAre()
    {
        var r = new ControlRig { PumpReadoutScale = 1 }; using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestPump(20); Steps(c, r, clock, 30); Assert.Equal(2600, r.PumpTarget);
        int writes = r.CoolingWrites.Length;
        c.RequestPump(25); Steps(c, r, clock, 10);  // 2625 RPM, inside the deadband
        Assert.Equal(writes, r.CoolingWrites.Length);
        c.RequestPump(40); Steps(c, r, clock, 10);  // 2700 RPM
        Assert.Equal(2700, r.PumpTarget);
    }

    [Fact]
    public void TransientFaultRecoversToOriginalSettingsAfterACoolDelayAndAcceptsNewRequests()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock(); float t = 50;
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(t), clock, () => { });
        c.RequestFan(50); c.RequestPump(20); Steps(c, r, clock, 30);
        LowFan(c, r, clock, 3); Assert.True(c.Faulted); Assert.Equal(4, r.FanMode);
        t = 70; Steps(c, r, clock, 70); Assert.True(c.Faulted);        // too hot to resume
        t = 55; Steps(c, r, clock, 1);
        Assert.False(c.Faulted); Assert.Equal(6, r.FanMode); Assert.Equal(0, r.PumpMode); Assert.Null(c.Error);
        Assert.True(c.RequestFan(50)); Steps(c, r, clock, 30); Assert.Equal(1200, r.Target); Assert.False(c.Faulted);
    }

    [Fact]
    public void RecoveryWaitsAtLeastAMinute()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30); LowFan(c, r, clock, 3);
        Steps(c, r, clock, 50); Assert.True(c.Faulted);
        Steps(c, r, clock, 15); Assert.False(c.Faulted);
    }

    [Fact]
    public void FourthFaultInAnHourStaysLatched()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        for (int i = 0; i < 3; i++)
        {
            c.RequestFan(50); Steps(c, r, clock, 30); LowFan(c, r, clock, 3); Assert.True(c.Faulted);
            Steps(c, r, clock, 65); Assert.False(c.Faulted);
        }
        c.RequestFan(50); Steps(c, r, clock, 30); LowFan(c, r, clock, 3); Assert.True(c.Faulted);
        Steps(c, r, clock, 120); Assert.True(c.Faulted); Assert.Contains("Repeated faults", c.Error);
    }

    [Fact]
    public void CpuTelemetryLossStillLatchesPermanently()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock(); bool missing = false;
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => missing ? throw new IOException("CPU lost") : Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30); missing = true; Steps(c, r, clock, 1); Assert.True(c.Faulted);
        missing = false; Steps(c, r, clock, 300); Assert.True(c.Faulted); Assert.Equal(4, r.FanMode);
    }
}
