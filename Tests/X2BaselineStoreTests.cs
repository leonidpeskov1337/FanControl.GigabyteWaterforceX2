using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class X2BaselineStoreTests
{
    private static string Temp() => Path.Combine(Path.GetTempPath(), "wf-baseline-" + Guid.NewGuid().ToString("N"), "x2-baseline.json");
    private static X2Configuration Leftover(CoolingMode fan = CoolingMode.Turbo, CoolingMode pump = CoolingMode.Turbo) => Fixture.Configuration with
    { FanMode = fan, PumpMode = pump, FanCurve = new[] { new CurvePoint(0, 1125), new CurvePoint(30, 1125), new CurvePoint(50, 1125), new CurvePoint(65, 1125) } };
    private static CpuSnapshot Cpu(float t = 50) => new(new(t, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);
    [Fact]
    public void UserConfigurationIsPersistedAndReturned()
    {
        string path = Temp();
        var chosen = X2BaselineStore.Choose(Fixture.Configuration, path);
        Assert.Equal(CoolingMode.Quiet, chosen.FanMode); Assert.True(File.Exists(path));
    }
    [Fact]
    public void LeftoverTurboStateRestoresFromTheSavedBaseline()
    {
        string path = Temp(); X2BaselineStore.Choose(Fixture.Configuration, path);
        var chosen = X2BaselineStore.Choose(Leftover(), path);
        Assert.Equal(CoolingMode.Quiet, chosen.FanMode); Assert.Equal(CoolingMode.Balanced, chosen.PumpMode);
        Assert.Equal(Fixture.Configuration.FanCurve, chosen.FanCurve);
    }
    [Fact]
    public void LeftoverStateWithoutBaselineIsNotPersistedOrInvented()
    {
        string path = Temp(); var observed = Leftover();
        var chosen = X2BaselineStore.Choose(observed, path);
        Assert.Equal(CoolingMode.Turbo, chosen.FanMode); Assert.False(File.Exists(path));
    }
    [Fact]
    public void CorruptOrForeignBaselineIsIgnoredAndDisabledPathDoesNothing()
    {
        string path = Temp(); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{not json");
        Assert.Equal(CoolingMode.Turbo, X2BaselineStore.Choose(Leftover(), path).FanMode);
        var other = Fixture.Configuration with { Identity = new(new(2, 0), 1, 3) };
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(other));
        Assert.Equal(CoolingMode.Turbo, X2BaselineStore.Choose(Leftover(), path).FanMode);
        Assert.Equal(CoolingMode.Turbo, X2BaselineStore.Choose(Leftover(), null).FanMode);
    }
    [Fact]
    public void ReleaseWhileCoolerIsInTurboRestoresTheUsersQuietAndBalancedModes()
    {
        var r = new ControlRig { FanMode = 4, PumpMode = 4 }; using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Leftover(), _ => Cpu(), clock, () => { }, restoreBaseline: Fixture.Configuration);
        c.RequestFan(50); c.RequestPump(50);
        for (int i = 0; i < 40; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.False(c.Faulted);
        c.RequestReset(CoolingChannel.Fan); c.RequestReset(CoolingChannel.Pump);
        for (int i = 0; i < 6; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.False(c.Faulted); Assert.Equal(6, r.FanMode); Assert.Equal(0, r.PumpMode);
    }
    [Fact]
    public void ShutdownWithHostSensorsGoneUsesTheRecentWorkerReadingAndRestoresOriginals()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock(); bool gone = false;
        var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => gone ? throw new IOException("host IPC closed") : Cpu(50), clock, () => { });
        c.RequestFan(50); c.RequestPump(50);
        for (int i = 0; i < 40; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.Equal(1, r.FanMode); gone = true;
        c.Dispose();
        Assert.Equal(6, r.FanMode); Assert.Equal(0, r.PumpMode);
    }
    [Fact]
    public void ShutdownWithoutAnyRecentCpuReadingFallsBackToNativeTurbo()
    {
        var r = new ControlRig(); using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock(); bool gone = false;
        var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => gone ? throw new IOException("host IPC closed") : Cpu(50), clock, () => { });
        c.RequestFan(50); c.RequestPump(50);
        for (int i = 0; i < 40; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        gone = true; clock.Advance(TimeSpan.FromSeconds(30));
        c.Dispose();
        Assert.Equal(4, r.FanMode); Assert.Equal(4, r.PumpMode);
    }
    [Fact]
    public void FanStillSpinningUpAtStartupDoesNotLatchAFaultButAPersistentlyLowFanStillDoes()
    {
        var r = new ControlRig { FanOverride = 0 }; using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestFan(0); c.RequestPump(0);
        for (int i = 0; i < 6; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.False(c.Faulted);                       // spin-up window: low fan, nothing written to the fan yet or fan 0 requested
        r.FanOverride = null;
        for (int i = 0; i < 5; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.False(c.Faulted);
    }
    [Fact]
    public void UnrequestedLowFanBeyondTheStartupGraceStillFaults()
    {
        var r = new ControlRig { FanOverride = 300 }; using var s = new X2Session(r.Transport, allowTargetRpmControls: true); var clock = new ManualClock();
        using var c = new X2TargetCoordinator(s, Fixture.Configuration, _ => Cpu(), clock, () => { });
        c.RequestPump(50);
        for (int i = 0; i < 10; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.False(c.Faulted);
        for (int i = 0; i < 20; i++) { clock.Advance(TimeSpan.FromSeconds(1)); c.Tick(r.Rpm); }
        Assert.True(c.Faulted);
    }
}
