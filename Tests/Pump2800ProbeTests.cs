using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class Pump2800ProbeTests
{
    private static CpuSnapshot Cpu(float value = 50) => new(new(value, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 10, 30);
    private static void Run(X2Session session, Func<CpuSnapshot>? cpu = null, CancellationToken token = default) =>
        Pump2800Probe.Run(session, Fixture.Configuration, Cpu(), cpu ?? (() => Cpu()), token, _ => { }, _ => { });

    [Fact]
    public void Synthetic2800ResponseRestoresFullProfileWithOnlyFourPumpReports()
    {
        var rig = new ControlRig(); using var session = new X2Session(rig.Transport, allowPump2800Probe: true);
        Run(session);
        var writes = rig.CoolingWrites;
        Assert.Equal(4, writes.Length);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, 1 }, writes[0][..4]);
        Assert.Equal(new byte[] { 0x99, 0xE6, 0, 2 }, writes[1][..4]);
        Assert.Equal(65, writes[1][13]);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, 0 }, writes[2][..4]);
        Assert.Equal(80, writes[3][13]);
        Assert.True(session.PumpProbeRestored); Assert.False(session.PumpProbeTouched);
        Assert.Equal(6, rig.FanMode); Assert.Equal(0, rig.PumpMode);
        Assert.All(writes, w => Assert.Equal(6144, w.Length));
        Assert.Throws<InvalidOperationException>(() => session.EnterPump2800Probe(() => { }, default));
        Assert.Throws<InvalidOperationException>(() => session.RestorePump2800Probe(Fixture.Configuration));
        Assert.Equal(4, rig.CoolingWrites.Length);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OrdinarySessionsCannotSendProbeCommands(bool ordinaryControls)
    {
        var rig = new ControlRig(); using var session = new X2Session(rig.Transport, ordinaryControls);
        Assert.Throws<InvalidOperationException>(() => Run(session)); Assert.Empty(rig.CoolingWrites);
    }

    [Fact]
    public void ProbeSessionCannotSendOrdinaryControlReportsOrCombineCapabilities()
    {
        var rig = new ControlRig(); using var session = new X2Session(rig.Transport, allowPump2800Probe: true);
        Assert.Throws<InvalidOperationException>(() => session.WriteCoolingBatch(new(2, 0), WaterforceX2Protocol.SetMode(new(2, 0), CoolingChannel.Pump, CoolingMode.Turbo)));
        Assert.Throws<ArgumentException>(() => new X2Session(new FakeTransport(), true, true));
        Assert.Empty(rig.CoolingWrites);
    }

    [Fact]
    public void ChangedOriginalModeOrLostPreWriteCpuDoesNotTriggerAnyCoolingWrite()
    {
        var rig = new ControlRig { FanMode = 0 }; using var session = new X2Session(rig.Transport, allowPump2800Probe: true);
        Assert.Throws<InvalidOperationException>(() => Run(session)); Assert.Empty(rig.CoolingWrites);
        var other = new ControlRig(); using var otherSession = new X2Session(other.Transport, allowPump2800Probe: true);
        int reads = 0;
        Assert.Throws<IOException>(() => Run(otherSession, () => ++reads == 2 ? throw new IOException("Observer/CPU lost at final boundary") : Cpu()));
        Assert.Empty(other.CoolingWrites);
    }

    [Fact]
    public void LowPumpReadingAndMissingResponseBothRestoreWithoutRetry()
    {
        var rig = new ControlRig(); using var session = new X2Session(rig.Transport, allowPump2800Probe: true);
        Assert.Throws<InvalidOperationException>(() => Run(session, () => { if (rig.PumpMode == 1) rig.PumpOverride = 2499; return Cpu(); }));
        Assert.True(session.PumpProbeRestored); Assert.Equal(4, rig.CoolingWrites.Length);
        var noResponse = new ControlRig { PumpOverride = 2950 }; using var second = new X2Session(noResponse.Transport, allowPump2800Probe: true);
        Assert.Throws<IOException>(() => Run(second)); Assert.True(second.PumpProbeRestored);
    }

    [Fact]
    public void PartialEntryStillRestoresAndPreCancelledAttemptNeverWrites()
    {
        var rig = new ControlRig(); var originalWrite = rig.Transport.OnWrite!; bool fail = true;
        rig.Transport.OnWrite = report =>
        {
            originalWrite(report);
            if (fail && report[1] == 0xE5 && report[2] == 2 && report[3] == 1) { fail = false; throw new IOException("Partial entry"); }
        };
        using var session = new X2Session(rig.Transport, allowPump2800Probe: true);
        Assert.Throws<IOException>(() => Run(session)); Assert.True(session.PumpProbeRestored);
        Assert.Equal(3, rig.CoolingWrites.Length); Assert.Equal(0, rig.PumpMode);
        var cancelled = new ControlRig(); using var other = new X2Session(cancelled.Transport, allowPump2800Probe: true);
        Assert.Throws<OperationCanceledException>(() => Run(other, token: new CancellationToken(true)));
        Assert.Empty(cancelled.CoolingWrites);
    }

    [Fact]
    public void CancellationAfterModeWriteRestoresAndFailedRestorationCannotRetry()
    {
        var rig = new ControlRig(); var originalWrite = rig.Transport.OnWrite!;
        using var cancellation = new CancellationTokenSource();
        rig.Transport.OnWrite = report => { originalWrite(report); if (report[1] == 0xE5 && report[3] == 1) cancellation.Cancel(); };
        using var session = new X2Session(rig.Transport, allowPump2800Probe: true);
        Assert.Throws<OperationCanceledException>(() => Run(session, token: cancellation.Token));
        Assert.True(session.PumpProbeRestored); Assert.Equal(0, rig.PumpMode);
        var broken = new ControlRig(); var realWrite = broken.Transport.OnWrite!;
        broken.Transport.OnWrite = report => { realWrite(report); if (report[1] == 0xE5 && report[3] == 0) throw new IOException("Restore failed after native mode write"); };
        using var other = new X2Session(broken.Transport, allowPump2800Probe: true);
        Assert.Throws<IOException>(() => Run(other)); Assert.False(other.PumpProbeRestored);
        int count = broken.CoolingWrites.Length;
        Assert.Throws<InvalidOperationException>(() => other.RestorePump2800Probe(Fixture.Configuration));
        Assert.Equal(count, broken.CoolingWrites.Length);
    }
}
