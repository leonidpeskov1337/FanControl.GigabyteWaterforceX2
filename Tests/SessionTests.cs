using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class SessionTests
{
    [Fact]
    public void ReadConfigurationUsesOnlyDocumentedQueries()
    {
        var fake = new FakeTransport();
        foreach (string file in new[] { "firmware.hex", "model.hex", "quantity.hex", "modes.hex", "fan-curve.hex", "pump-curve.hex" })
            fake.Replies.Enqueue(Fixture.Read(file));
        using var session = new X2Session(fake);
        var config = session.ReadConfiguration();
        Assert.Equal(new FirmwareVersion(2, 0), config.Identity.Firmware);
        Assert.Equal(new byte[] { 0xD6, 0xDE, 0xC7, 0xDD, 0xD9, 0xD9 }, fake.Writes.Select(w => w[1]).ToArray());
        Assert.Equal(Fixture.Configuration.FanCurve, config.FanCurve);
    }

    [Fact]
    public void SkipsUnexpectedEchoAndWrongCurveChannel()
    {
        var fake = new FakeTransport();
        fake.Replies.Enqueue(FakeTransport.Reply(0xDD));
        fake.Replies.Enqueue(Fixture.Read("pump-curve.hex"));
        fake.Replies.Enqueue(Fixture.Read("fan-curve.hex"));
        using var session = new X2Session(fake);
        Assert.Equal(Fixture.Read("fan-curve.hex"), session.Query(0xD9, CoolingChannel.Fan));
    }

    [Fact]
    public void BoundsWrongEchoesAndTimeouts()
    {
        var fake = new FakeTransport();
        for (int i = 0; i < 10; i++) fake.Replies.Enqueue(FakeTransport.Reply(0xDD));
        using var session = new X2Session(fake);
        Assert.Throws<TimeoutException>(() => session.Query(0xDA));
        Assert.Equal(2, fake.Replies.Count);
        fake.Replies.Clear();
        Assert.Throws<TimeoutException>(() => session.Query(0xDA));
    }

    [Fact]
    public void RejectsMatchingButTruncatedReply()
    {
        var fake = new FakeTransport(); fake.Replies.Enqueue(new byte[] { 0x99, 0xDA });
        using var session = new X2Session(fake);
        Assert.Throws<InvalidDataException>(() => session.Query(0xDA));
    }

    [Fact]
    public void PropagatesUsbWriteFailuresWithoutRetry()
    {
        var fake = new FakeTransport { FailWrite = true };
        using var session = new X2Session(fake);
        Assert.Throws<IOException>(() => session.Query(0xDA));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void CancellationPreventsAnyWrite()
    {
        var fake = new FakeTransport();
        using var session = new X2Session(fake);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => session.Query(0xDA, cancellation: cancel.Token));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void CancellationDuringDrainPreventsTheQueryWrite()
    {
        using var cancel = new CancellationTokenSource();
        var fake = new FakeTransport { OnDrain = cancel.Cancel };
        using var session = new X2Session(fake);
        Assert.Throws<OperationCanceledException>(() => session.Query(0xDA, cancellation: cancel.Token));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void ResponseAfterCancellationCannotBecomeAFreshReading()
    {
        using var cancel = new CancellationTokenSource();
        var fake = new FakeTransport { OnRead = cancel.Cancel };
        fake.Replies.Enqueue(Fixture.Read("rpm.hex"));
        using var session = new X2Session(fake);
        Assert.Throws<OperationCanceledException>(() => session.Query(0xDA, cancellation: cancel.Token));
    }

    [Theory]
    [InlineData(CoolingChannel.Fan)]
    [InlineData(CoolingChannel.Pump)]
    public void CancelledControlDoesNotWrite(CoolingChannel channel)
    {
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration);
        Assert.Throws<OperationCanceledException>(() =>
        {
            if (channel == CoolingChannel.Fan) control.TrySetFanTarget(1200, cancel.Token);
            else control.TrySetMode(channel, CoolingMode.Turbo, cancel.Token);
        });
        control.Restore();
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void CancellationBetweenModeAndCurveStopsTheBatchButAllowsRestoration()
    {
        using var cancel = new CancellationTokenSource();
        var fake = new FakeTransport { OnWrite = _ => cancel.Cancel() };
        using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration);
        Assert.Throws<OperationCanceledException>(() => control.TrySetFanTarget(1500, cancel.Token));
        Assert.Single(fake.Writes);
        Assert.Equal(0xE5, fake.Writes[0][1]);
        Assert.Throws<InvalidOperationException>(() => control.TrySetFanTarget(1200));
        fake.OnWrite = null;
        control.Restore();
        Assert.Equal(4, fake.Writes.Count);
        Assert.Equal(Fixture.Read("gcc-fan-original-curve.hex"), fake.Writes[2]);
        Assert.Equal(Fixture.Read("gcc-fan-quiet.hex"), fake.Writes[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }

    [Fact]
    public void DefaultSessionRejectsAllRuntimeWrites()
    {
        var fake = new FakeTransport(); using var session = new X2Session(fake);
        var control = new X2RuntimeControl(session, Fixture.Configuration);
        Assert.Throws<InvalidOperationException>(() => control.TrySetMode(CoolingChannel.Pump, CoolingMode.Turbo));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void RuntimePolicyRejectsFlashHostDataAndPumpCurves()
    {
        var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        foreach (byte command in new byte[] { 0xB6, 0xE0, 0xA1, 0xC8 })
            Assert.Throws<InvalidOperationException>(() => session.WriteCoolingBatch(new(2, 0), WaterforceX2Protocol.Frame(command)));
        Assert.Throws<InvalidOperationException>(() => session.WriteCoolingBatch(new(2, 0),
            WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Pump, Fixture.Configuration.PumpCurve)));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void ValidatesEntireBatchBeforeFirstWrite()
    {
        var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        var valid = WaterforceX2Protocol.SetMode(new(2, 0), CoolingChannel.Pump, CoolingMode.Turbo);
        var invalid = valid.ToArray(); invalid[500] = 1;
        Assert.Throws<ArgumentException>(() => session.WriteCoolingBatch(new(2, 0), valid, invalid));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void DeduplicatesAndRateLimitsRuntimeChanges()
    {
        var clock = new ManualClock(); var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration, clock);
        Assert.True(control.TrySetFanTarget(1200));
        Assert.False(control.TrySetFanTarget(1201)); // Same 25-RPM quantum.
        Assert.False(control.TrySetMode(CoolingChannel.Pump, CoolingMode.Turbo));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(control.TrySetMode(CoolingChannel.Pump, CoolingMode.Turbo));
        Assert.False(control.TrySetMode(CoolingChannel.Pump, CoolingMode.Turbo));
        Assert.Equal(3, fake.Writes.Count);
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xB6);
    }

    [Fact]
    public void ChangedFanTargetsInCustomizedOnlyUpdateTheCurve()
    {
        var clock = new ManualClock(); var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration, clock);
        control.TrySetFanTarget(1500);
        clock.Advance(TimeSpan.FromSeconds(1)); control.TrySetFanTarget(2000);
        clock.Advance(TimeSpan.FromSeconds(1)); control.TrySetFanTarget(2400);
        Assert.Equal(new byte[] { 0xE5, 0xE6, 0xE6, 0xE6 }, fake.Writes.Select(w => w[1]).ToArray());
        clock.Advance(TimeSpan.FromSeconds(1)); control.TrySetMode(CoolingChannel.Fan, CoolingMode.Quiet);
        clock.Advance(TimeSpan.FromSeconds(1)); control.TrySetFanTarget(1500);
        Assert.Equal(new byte[] { 0xE5, 0xE6 }, fake.Writes.TakeLast(2).Select(w => w[1]).ToArray());
        control.Restore();
        Assert.Equal(6, fake.Writes.Last()[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }

    [Fact]
    public void WriteFailureLatchesFaultAndDoesNotAutomaticallyRetry()
    {
        var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration);
        fake.OnWrite = _ => fake.FailWrite = true; // Mode succeeds; curve fails.
        Assert.Throws<IOException>(() => control.TrySetFanTarget(1200));
        fake.FailWrite = false; fake.OnWrite = null;
        Assert.Throws<InvalidOperationException>(() => control.TrySetFanTarget(1200));
        Assert.Single(fake.Writes);
        control.Restore();
        Assert.Equal(CoolingMode.Quiet, (CoolingMode)fake.Writes.Last()[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xB6);
    }

    [Fact]
    public void RestoreOnlyTouchesModifiedChannelsAndNeverFlash()
    {
        var fake = new FakeTransport(); using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration);
        control.TrySetFanTarget(1200); control.Restore();
        Assert.Equal(5, fake.Writes.Count);
        Assert.Equal(WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, Fixture.Configuration.FanCurve), fake.Writes[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xB6 || (w[1] == 0xE5 && w[2] == 2));
        control.Restore(); Assert.Equal(5, fake.Writes.Count);
    }

    [Fact]
    public async Task ConcurrentQueriesAreSerialized()
    {
        var fake = new FakeTransport();
        fake.OnWrite = report => fake.Replies.Enqueue(FakeTransport.Reply(report[1]));
        using var session = new X2Session(fake);
        var tasks = Enumerable.Range(0, 30).Select(i => Task.Run(() => session.Query(i % 2 == 0 ? (byte)0xDA : (byte)0xDD))).ToArray();
        await Task.WhenAll(tasks);
        Assert.Equal(30, fake.Writes.Count);
        Assert.All(tasks, t => Assert.Equal(256, t.Result.Length));
    }

    [Fact]
    public void DisposeIsIdempotentAndClosesTransport()
    {
        var fake = new FakeTransport(); var session = new X2Session(fake);
        session.Dispose(); session.Dispose();
        Assert.True(fake.Disposed);
        Assert.Throws<ObjectDisposedException>(() => session.Query(0xDA)); Assert.Empty(fake.Writes);
    }
}
