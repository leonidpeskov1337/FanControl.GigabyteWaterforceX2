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
    public void NineLowFanSamplesDoNotFaultButTenDoAndReportTheRpm()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        LowFan(c, r, clock, 9); Assert.False(c.Faulted);
        Steps(c, r, clock, 1);                     // a normal sample resets the count
        LowFan(c, r, clock, 9); Assert.False(c.Faulted);
        LowFan(c, r, clock, 1); Assert.True(c.Faulted);
        Assert.Contains("fan 600", c.Error); Assert.Equal(4, r.FanMode);
    }

    [Fact]
    public void FaultMessageListsTheLastRpmSamples()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        LowFan(c, r, clock, 10);
        Assert.True(c.Faulted);
        Assert.Contains("Last 12 samples (fan/pump, oldest first)", c.Error);
        Assert.Contains(", 600/", c.Error);
    }

    [Theory]
    [InlineData(1147, 0)] [InlineData(1147, 3400)] [InlineData(2700, 2700)]
    public void RpmGuardNeedsTenOutOfRangeSamplesAndThenRecovers(int fan, int pump)
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        void Bad(int n) { for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(new X2Rpm(fan, pump)); } }
        Bad(9); Steps(c, r, clock, 1); Bad(9); Assert.False(c.Faulted);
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
        LowFan(c, r, clock, 10); Assert.True(c.Faulted); Assert.Equal(4, r.FanMode);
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
        c.RequestFan(50); Steps(c, r, clock, 30); LowFan(c, r, clock, 10);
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
            c.RequestFan(50); Steps(c, r, clock, 30); LowFan(c, r, clock, 10); Assert.True(c.Faulted);
            Steps(c, r, clock, 65); Assert.False(c.Faulted);
        }
        c.RequestFan(50); Steps(c, r, clock, 30); LowFan(c, r, clock, 10); Assert.True(c.Faulted);
        Steps(c, r, clock, 120); Assert.True(c.Faulted); Assert.Contains("Repeated faults", c.Error);
    }

    [Fact]
    public void FalseReadingBurstSeenOnTheCoolerDoesNotFault()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30);
        foreach (int fan in new[] { 1770, 457, 0, 271 }) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(new X2Rpm(fan, r.Rpm.Pump)); }
        Steps(c, r, clock, 5); Assert.False(c.Faulted);
    }

    [Fact]
    public void CpuTelemetryTimeoutStillLatches()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock(); bool slow = false;
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => slow ? throw new TimeoutException("IPC") : Cpu(), clock, () => { });
        c.RequestFan(50); Steps(c, r, clock, 30); slow = true; Steps(c, r, clock, 1); Assert.True(c.Faulted);
        slow = false; Steps(c, r, clock, 300); Assert.True(c.Faulted);
    }

    private static WaterforceX2Device Device(ControlRig r, ManualClock clock) => new(() => new X2Session(r.Transport, allowTargetRpmControls: true), clock,
        new X2ControlOptions { EnableExperimentalX2Controls = true, ControlContract = FanControl.GigabyteWaterforce.Setup.X2ProfileSetup.RequiredControlContract },
        () => { }, _ => Cpu());
    private static void Poll(WaterforceX2Device d, ManualClock clock, int n) { for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromSeconds(1)); Assert.True(d.Update()); } }

    [Fact]
    public void AShortSilenceReleasesToTurboAndRecoversWithoutReconnecting()
    {
        var r = new ControlRig(); var clock = new ManualClock(); using var d = Device(r, clock);
        Assert.True(d.Connect()); d.SetFanDuty(50); Poll(d, clock, 30);
        r.DropInput = true; Poll(d, clock, 2); Assert.True(d.ControlsFaulted); Assert.Contains("did not answer", d.LastError);
        r.DropInput = false; r.FanMode = 1;          // the Turbo write was lost: it has to be repeated
        Poll(d, clock, 1); Assert.Equal(4, r.FanMode);
        Poll(d, clock, 65); Assert.False(d.ControlsFaulted); Assert.True(d.ControlsReady); Assert.Equal(6, r.FanMode);
    }

    [Fact]
    public void ACoolerThatStaysSilentIsReconnectedAndStaysLatched()
    {
        var r = new ControlRig(); var clock = new ManualClock(); using var d = Device(r, clock);
        Assert.True(d.Connect()); d.SetFanDuty(50); Poll(d, clock, 30);
        r.DropInput = true; Poll(d, clock, 4); Assert.False(d.Update());
        Assert.True(d.ControlsFaulted); Assert.Contains("stopped answering", d.LastError);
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
