using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;

public class X2CalibrationTests
{
    private static CpuSnapshot Cpu() => new(new(50, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);
    private static void Steps(X2TargetCoordinator c, ControlRig r, ManualClock clock, int n) { for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); } }
    private static X2TargetCoordinator Make(ControlRig r, X2Session s, ManualClock clock, double fan, double pump) =>
        new(s, Fixture.Configuration, _ => Cpu(), clock, () => { }, null, null, fan, pump);

    [Fact]
    public void PumpScaleLowersTheRequestSoTheReadingLandsOnTheNominalTarget()
    {
        var r = new ControlRig { PumpReadoutScale = 1.07 }; using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = Make(r, s, clock, 1.0, 1.07);
        c.RequestPump(60); Steps(c, r, clock, 30);       // nominal 2800 RPM
        Assert.Equal(2625, r.PumpTarget);                // 2800 / 1.07, rounded to 25
        Assert.False(c.Faulted); Assert.Equal(60, c.PumpRequestPercent);
    }

    [Fact]
    public void PumpScaleNeverRequestsBelowThe2500Floor()
    {
        var r = new ControlRig { PumpReadoutScale = 1.07 }; using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = Make(r, s, clock, 1.0, 1.07);
        c.RequestPump(0); Steps(c, r, clock, 30);
        Assert.Equal(2500, r.PumpTarget);
    }

    [Fact]
    public void FanScaleAdjustsTheFanRequestAndZeroStaysStop()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = Make(r, s, clock, 0.95, 1.0);
        c.RequestFan(50); Steps(c, r, clock, 30);         // nominal 1200 RPM
        Assert.Equal(1275, r.Target); Assert.False(c.Faulted);
        c.RequestFan(0); Steps(c, r, clock, 10);
        Assert.Equal(7, r.FanMode);
    }

    [Fact]
    public void DefaultScaleChangesNothing()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = Make(r, s, clock, 1.0, 1.0);
        c.RequestFan(50); c.RequestPump(60); Steps(c, r, clock, 30);
        Assert.Equal(1200, r.Target); Assert.Equal(2800, r.PumpTarget);
    }

    [Theory]
    [InlineData(0.79)] [InlineData(1.26)] [InlineData(double.NaN)] [InlineData(0)]
    public void CoordinatorRejectsScalesOutsideTheSupportedRange(double scale)
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true);
        Assert.Throws<ArgumentOutOfRangeException>(() => Make(r, s, new ManualClock(), scale, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Make(r, s, new ManualClock(), 1.0, scale));
    }

    [Theory]
    [InlineData("{\"EnableExperimentalX2Controls\":true,\"FanScale\":0.95,\"PumpScale\":1.07}", true)]
    [InlineData("{\"EnableExperimentalX2Controls\":true,\"PumpScale\":2}", false)]
    [InlineData("{\"EnableExperimentalX2Controls\":true,\"FanScale\":0}", false)]
    public void OptionsAcceptOnlySaneScales(string json, bool valid)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            var options = X2ControlOptions.ReadOrDisabled(path, out var warning);
            Assert.Equal(valid, warning is null); Assert.Equal(valid, options.EnableExperimentalX2Controls);
            if (valid) { Assert.Equal(0.95, options.FanScale); Assert.Equal(1.07, options.PumpScale); }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ScalesDefaultToOneWhenAbsent()
    {
        string path = Path.GetTempFileName();
        try { File.WriteAllText(path, "{\"EnableExperimentalX2Controls\":true}"); var o = X2ControlOptions.ReadOrDisabled(path, out _); Assert.Equal(1.0, o.FanScale); Assert.Equal(1.0, o.PumpScale); }
        finally { File.Delete(path); }
    }
}
