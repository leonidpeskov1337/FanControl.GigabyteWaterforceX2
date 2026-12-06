using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Runtime;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class X2ControlCoordinatorTests
{
    private static void Steps(X2ControlCoordinator controls, ControlRig rig, ManualClock clock, int count)
    { for (int i = 0; i < count; i++) { clock.Advance(TimeSpan.FromSeconds(1)); controls.Tick(rig.Rpm); } }

    [Fact]
    public void QueuedRequestsDoNoIoAndWorkerUsesProvenEntryAndBoundedSteps()
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
        controls.RequestFan(10); controls.RequestFan(100);
        Assert.Empty(rig.Transport.Writes);
        controls.Tick(rig.Rpm); Assert.Equal(1500, rig.Target);
        Steps(controls, rig, clock, 9); Assert.Equal(1500, rig.Target);
        Steps(controls, rig, clock, 1); Assert.Equal(2000, rig.Target);
        Steps(controls, rig, clock, 10); Assert.Equal(2400, rig.Target);
        Steps(controls, rig, clock, 10); Assert.False(controls.Faulted);
        Assert.Equal(100, controls.FanRequestPercent);
        Assert.Single(rig.CoolingWrites, w => w[1] == 0xE5);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }

    [Fact]
    public void RapidRequestsCoalesceToTheLatestTargetAndKeepQuantization()
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
        for (int i = 0; i < 500; i++) controls.RequestFan(i % 101);
        controls.RequestFan(78); Assert.Empty(rig.Transport.Writes);
        controls.Tick(rig.Rpm); Steps(controls, rig, clock, 30);
        Assert.Equal(2100, rig.Target); Assert.False(controls.Faulted);
        Assert.Equal(new[] { 1500, 2000, 2100 }, rig.CoolingWrites.Where(w => w[1] == 0xE6).Select(w => w[5] << 8 | w[6]).ToArray());
    }

    [Theory]
    [InlineData(-100, 1000)] [InlineData(200, 2400)]
    public void FiniteFanRequestsClampToNonzeroMechanicalEnvelope(float percent, int target)
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
        controls.RequestFan(percent); controls.Tick(rig.Rpm); Steps(controls, rig, clock, 30);
        Assert.Equal(target, rig.Target); Assert.False(controls.Faulted);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] == 0xE6 && (w[5] << 8 | w[6]) == 0);
    }

    [Theory]
    [InlineData(float.NaN)] [InlineData(float.PositiveInfinity)] [InlineData(float.NegativeInfinity)]
    public void NonfiniteRequestsAreIgnoredWithoutHardwareAccess(float value)
    {
        var rig = new ControlRig(); using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, ensureNoController: () => { });
        Assert.False(controls.RequestFan(value)); Assert.False(controls.RequestPump(value));
        controls.Tick(rig.Rpm); Assert.Empty(rig.Transport.Writes);
    }

    [Theory]
    [InlineData(-10, 0)] [InlineData(49, 0)] [InlineData(50, 4)] [InlineData(78, 4)] [InlineData(500, 4)]
    public void PumpPercentOnlySelectsBalancedOrTurbo(float value, byte mode)
    {
        var rig = new ControlRig(); using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, ensureNoController: () => { });
        controls.RequestPump(value); Assert.Empty(rig.Transport.Writes);
        controls.Tick(rig.Rpm); Assert.Equal(mode, rig.PumpMode);
        Assert.Equal(mode == 4 ? 100 : 0, controls.PumpRequestPercent);
        Assert.Single(rig.CoolingWrites);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, mode }, rig.CoolingWrites[0][..4]);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] == 0xE6);
    }

    [Fact]
    public void ResettingOneChannelPreservesTheOtherOverride()
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
        controls.RequestPump(100); controls.Tick(rig.Rpm);
        clock.Advance(TimeSpan.FromSeconds(1)); controls.RequestFan(100); controls.Tick(rig.Rpm);
        Assert.Equal(1, rig.FanMode); Assert.Equal(4, rig.PumpMode);
        int pumpWrites = rig.CoolingWrites.Count(w => w[1] == 0xE5 && w[2] == 2);
        controls.RequestReset(CoolingChannel.Fan); controls.Tick(rig.Rpm);
        Assert.Equal(6, rig.FanMode); Assert.Equal(4, rig.PumpMode);
        Assert.Null(controls.FanRequestPercent); Assert.Equal(100, controls.PumpRequestPercent);
        Assert.Equal(pumpWrites, rig.CoolingWrites.Count(w => w[1] == 0xE5 && w[2] == 2));
        controls.RequestReset(CoolingChannel.Pump); controls.Tick(rig.Rpm);
        Assert.Equal(0, rig.PumpMode); Assert.Null(controls.PumpRequestPercent);
    }

    [Fact]
    public void Captured947FaultLatchesAndRestoresWithoutRearmingOnRequests()
    {
        var rig = new ControlRig(); using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, ensureNoController: () => { });
        controls.RequestFan(100); controls.Tick(rig.Rpm);
        controls.Tick(WaterforceX2Protocol.ParseRpm(Fixture.Read("fan-transition-947.hex")));
        Assert.True(controls.Faulted); Assert.Equal(6, rig.FanMode); Assert.Null(controls.FanRequestPercent);
        int count = rig.CoolingWrites.Length; string? error = controls.Error;
        Assert.False(controls.RequestFan(50)); Assert.False(controls.RequestPump(float.NaN)); Assert.Equal(error, controls.Error);
        controls.Tick(rig.Rpm); controls.Dispose(); Assert.Equal(count, rig.CoolingWrites.Length);
    }

    [Fact]
    public void APartialFirstWriteIsRestoredEvenBeforeAppliedMetadataExists()
    {
        var rig = new ControlRig { FailNextCurve = true }; using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, ensureNoController: () => { });
        controls.RequestFan(78); controls.Tick(rig.Rpm);
        Assert.True(controls.Faulted); Assert.Equal(6, rig.FanMode); Assert.Contains("restored", controls.Error);
        Assert.Equal(5, rig.CoolingWrites.Length); // two attempted reports plus one three-report restore.
        controls.Dispose(); Assert.Equal(5, rig.CoolingWrites.Length);
    }

    [Fact]
    public void FailedRestorationIsNotRetriedDuringDisposeOrLaterPolls()
    {
        var rig = new ControlRig(); using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, ensureNoController: () => { });
        controls.RequestPump(100); controls.Tick(rig.Rpm); rig.DropInput = true;
        controls.Fail("USB input unavailable");
        Assert.Contains("UNCONFIRMED", controls.Error); Assert.True(controls.Faulted);
        int count = rig.CoolingWrites.Length;
        controls.Tick(rig.Rpm); controls.Dispose(); Assert.Equal(count, rig.CoolingWrites.Length);
    }

    [Fact]
    public void MissingFanResponseEndsTheTransitionAndRestoresOnce()
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
        controls.RequestFan(100); controls.Tick(rig.Rpm); clock.Advance(TimeSpan.FromSeconds(13));
        controls.Tick(new(1100, 2950));
        Assert.True(controls.Faulted); Assert.Equal(6, rig.FanMode);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] == 0xE6 && (w[5] << 8 | w[6]) == 2000);
    }

    [Fact]
    public void SettledResponseLossAndUnexpectedModeBothLatchOff()
    {
        foreach (bool changeMode in new[] { false, true })
        {
            var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
            using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
            controls.RequestFan(100f * 500 / 1400); controls.Tick(rig.Rpm); Steps(controls, rig, clock, 10);
            if (changeMode) rig.FanMode = 0; else rig.FanOverride = 1200;
            controls.Tick(rig.Rpm); Assert.True(controls.Faulted); Assert.Equal(6, rig.FanMode);
        }
    }

    [Fact]
    public void RepeatedResetOfAnUnusedChannelCannotStarveTheOtherControl()
    {
        var rig = new ControlRig(); using var session = rig.Open(); var clock = new ManualClock();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, clock, () => { });
        controls.RequestFan(78);
        for (int i = 0; i < 35; i++)
        {
            controls.RequestReset(CoolingChannel.Pump); controls.Tick(rig.Rpm); clock.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.False(controls.Faulted); Assert.Equal(2100, rig.Target);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] == 0xE5 && w[2] == 2);
    }

    [Fact]
    public async Task SetReturnsWhileTheWorkerIsInsideHidIo()
    {
        var rig = new ControlRig(); using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration, ensureNoController: () => { });
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var usual = rig.Transport.OnWrite;
        rig.Transport.OnWrite = report => { if (report[1] == 0xDD) { entered.Set(); release.Wait(TimeSpan.FromSeconds(2)); } usual!(report); };
        controls.RequestFan(100); var worker = Task.Run(() => controls.Tick(rig.Rpm));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));
            Assert.True(await Task.Run(() => controls.RequestFan(78)).WaitAsync(TimeSpan.FromSeconds(1)));
        }
        finally { release.Set(); await worker; }
    }

    [Fact]
    public void CompetingControllerBlocksTheFirstControlWrite()
    {
        var rig = new ControlRig(); using var session = rig.Open();
        using var controls = new X2ControlCoordinator(session, Fixture.Configuration,
            ensureNoController: () => throw new InvalidOperationException("GCC returned"));
        controls.RequestPump(78); controls.Tick(rig.Rpm);
        Assert.True(controls.Faulted); Assert.Empty(rig.CoolingWrites);
    }
}
