using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class FanRampTestTests
{
    private static CpuSnapshot Cpu() => new(new(50, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);
    private static FakeTransport Rig(Func<int, int>? observed = null, Action<int>? onTarget = null)
    {
        var fake = new FakeTransport(); byte mode = 6; int target = 1100;
        fake.OnWrite = report =>
        {
            if (report[1] == 0xE5) mode = report[3];
            if (report[1] == 0xE6) { target = report[5] << 8 | report[6]; onTarget?.Invoke(target); }
            if (report[1] == 0xDA)
            {
                int fan = mode == 6 ? 1100 : observed?.Invoke(target) ?? target;
                fake.Replies.Enqueue(FakeTransport.Reply(0xDA, (byte)fan, (byte)(fan >> 8), 0, 0x86, 0x0B, 0));
            }
            else if (report[1] == 0xDD) fake.Replies.Enqueue(FakeTransport.Reply(0xDD, mode, 0));
            else if (report[1] == 0xD6) fake.Replies.Enqueue(Fixture.Read("firmware.hex"));
            else if (report[1] == 0xDE) fake.Replies.Enqueue(Fixture.Read("model.hex"));
            else if (report[1] == 0xC7) fake.Replies.Enqueue(Fixture.Read("quantity.hex"));
            else if (report[1] == 0xD9) fake.Replies.Enqueue(Fixture.Read(report[2] == 1 ? "fan-curve.hex" : "pump-curve.hex"));
        };
        return fake;
    }
    private static int[] Targets(FakeTransport fake) => fake.Writes.Where(w => w[1] == 0xE6).Select(w => w[5] << 8 | w[6]).ToArray();

    [Fact]
    public void SuccessfulRampChangesOnlyCurvesBetweenProvenModeEntryAndRestoration()
    {
        var fake = Rig(); using var session = new X2Session(fake, true); var clock = new ManualClock();
        var records = new List<object>();
        FanRampTest.RunReady(session, Fixture.Configuration, _ => Cpu(), default, records.Add,
            _ => clock.Advance(TimeSpan.FromSeconds(1)), clock: clock);
        Assert.Equal(new[] { 1500, 2000, 2400, 1000 }, Targets(fake));
        Assert.Equal(new byte[] { 1, 1, 6 }, fake.Writes.Where(w => w[1] == 0xE5).Select(w => w[3]).ToArray());
        Assert.Equal(30, records.Count(r => (string?)r.GetType().GetProperty("kind")?.GetValue(r) == "fan-ramp"));
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }

    [Fact]
    public void Captured947ValueStillAbortsTheNewApproachWithoutFiltering()
    {
        int captured = WaterforceX2Protocol.ParseRpm(Fixture.Read("fan-transition-947.hex")).Fan;
        var fake = Rig(t => t == 2400 ? captured : t); using var session = new X2Session(fake, true); var clock = new ManualClock();
        var error = Assert.Throws<InvalidOperationException>(() => FanRampTest.RunReady(session, Fixture.Configuration,
            _ => Cpu(), default, _ => { }, _ => clock.Advance(TimeSpan.FromSeconds(1)), clock: clock));
        Assert.Contains("947", error.Message); Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
        Assert.Single(Targets(fake), t => t == 2400);
    }

    [Fact]
    public void MissingSecondResponsePrevents2400AndRestoresOriginalFan()
    {
        var fake = Rig(t => t == 2000 ? 1500 : t); using var session = new X2Session(fake, true); var clock = new ManualClock();
        Assert.Throws<InvalidOperationException>(() => FanRampTest.RunReady(session, Fixture.Configuration,
            _ => Cpu(), default, _ => { }, _ => clock.Advance(TimeSpan.FromSeconds(1)), clock: clock));
        Assert.DoesNotContain(2400, Targets(fake)); Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void CurveWriteFailureStopsRemainingPointsAndRestoresWithoutRetry()
    {
        var fake = Rig(onTarget: t => { if (t == 2000) throw new IOException("USB fault"); });
        using var session = new X2Session(fake, true); var clock = new ManualClock();
        Assert.Throws<IOException>(() => FanRampTest.RunReady(session, Fixture.Configuration,
            _ => Cpu(), default, _ => { }, _ => clock.Advance(TimeSpan.FromSeconds(1)), clock: clock));
        Assert.Single(Targets(fake), t => t == 2000); Assert.DoesNotContain(2400, Targets(fake));
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void CancellationAtSecondPointPreventsNextPointAndRestores()
    {
        using var cancel = new CancellationTokenSource(); int target = 0;
        var fake = Rig(onTarget: t => target = t); using var session = new X2Session(fake, true); var clock = new ManualClock();
        Assert.Throws<OperationCanceledException>(() => FanRampTest.RunReady(session, Fixture.Configuration,
            _ => Cpu(), cancel.Token, _ => { }, _ => { clock.Advance(TimeSpan.FromSeconds(1)); if (target == 2000) cancel.Cancel(); }, clock: clock));
        Assert.DoesNotContain(2400, Targets(fake)); Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void LostObserverBeforeEntryPreventsAllCoolingWrites()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<IOException>(() => FanRampTest.RunReady(session, Fixture.Configuration, _ => Cpu(), default,
            _ => { }, _ => { }, checkObserver: () => throw new IOException("observer lost")));
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE5 or 0xE6);
    }
}
