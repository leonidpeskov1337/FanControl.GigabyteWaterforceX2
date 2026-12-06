using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class PumpTestSafetyTests
{
    private static CpuSnapshot Cpu(float temperature = 50) => new(new(temperature, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 10, 30);
    private static FakeTransport Rig(Func<int>? pump = null, bool ignoreModeWrites = false)
    {
        var fake = new FakeTransport(); byte pumpMode = 0;
        fake.OnWrite = report =>
        {
            if (report[1] == 0xE5 && report[2] == 2 && !ignoreModeWrites) pumpMode = report[3];
            if (report[1] == 0xDA)
            {
                int rpm = pump?.Invoke() ?? 2950;
                fake.Replies.Enqueue(FakeTransport.Reply(0xDA, 0x4C, 4, 0, (byte)rpm, (byte)(rpm >> 8), 0));
            }
            else if (report[1] == 0xDD) fake.Replies.Enqueue(FakeTransport.Reply(0xDD, 6, pumpMode));
            else if (report[1] == 0xD6) fake.Replies.Enqueue(Fixture.Read("firmware.hex"));
            else if (report[1] == 0xDE) fake.Replies.Enqueue(Fixture.Read("model.hex"));
            else if (report[1] == 0xC7) fake.Replies.Enqueue(Fixture.Read("quantity.hex"));
            else if (report[1] == 0xD9) fake.Replies.Enqueue(Fixture.Read(report[2] == 1 ? "fan-curve.hex" : "pump-curve.hex"));
        };
        return fake;
    }
    [Fact]
    public void ReviewedPumpResponseRequiresAnActualIncreaseAndStillRestores()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default,
            _ => { }, _ => { }, requireSettledResponse: true));
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void ReviewedPumpResponseCanPassWithoutAnyCurveWrite()
    {
        int reads = 0; var fake = Rig(() => ++reads == 1 ? 2950 : 3230);
        using var session = new X2Session(fake, true); var records = new List<object>();
        PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, records.Add, _ => { }, requireSettledResponse: true);
        Assert.Contains(records, r => (string?)r.GetType().GetProperty("kind")?.GetValue(r) == "pump-response-verified");
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE6 or 0xE0 or 0xB6);
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void NoSafePumpResponseHeadroomPreventsAllControlWrites()
    {
        var fake = Rig(() => 3250); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default,
            _ => { }, _ => { }, requireSettledResponse: true));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xE5);
    }

    [Fact]
    public void LostObserverBeforePumpWritePreventsModeChanges()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<IOException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default,
            _ => { }, _ => { }, checkObserver: () => throw new IOException("Observer lost")));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xE5);
    }

    [Fact]
    public void PumpResponseCannotAverageAwayALowFinalObservation()
    {
        int reads = 0; var fake = Rig(() => ++reads == 1 ? 2950 : reads == 11 ? 3049 : 3230);
        using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default,
            _ => { }, _ => { }, requireSettledResponse: true));
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void NormalTestOnlySelectsTurboThenRestoresBalanced()
    {
        var fake = Rig(); var records = new List<object>(); using var session = new X2Session(fake, true);
        PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, records.Add, _ => { });
        var cooling = fake.Writes.Where(w => w[1] == 0xE5).ToArray();
        Assert.Equal(2, cooling.Length);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, 4 }, cooling[0][..4]);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, 0 }, cooling[1][..4]);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE6 or 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] != 2));
        Assert.Equal(11, fake.Writes.Count(w => w[1] == 0xDA));
        Assert.Equal(12, records.Count);
    }
    [Theory]
    [InlineData(70)] [InlineData(0)] [InlineData(float.NaN)]
    public void InvalidOrHotBaselinePreventsPumpWrites(float temperature)
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(temperature), default, _ => { }, _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xE5);
    }

    [Fact]
    public void CancellationAfterBaselineLoggingPreventsTheFirstPumpWrite()
    {
        using var cancel = new CancellationTokenSource();
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<OperationCanceledException>(() => PumpTest.Run(session, Fixture.Configuration,
            () => Cpu(), cancel.Token, _ => cancel.Cancel(), _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xE5);
    }
    [Fact]
    public void ChangedConfigurationPreventsAllIo()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration with { PumpMode = CoolingMode.Turbo },
            () => Cpu(), default, _ => { }, _ => { }));
        Assert.Empty(fake.Writes);
    }
    [Fact]
    public void PumpDropAbortsAndAttemptsBalancedRestoration()
    {
        int reads = 0; var fake = Rig(() => ++reads == 1 ? 2950 : 0); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }));
        Assert.Equal(2, fake.Writes.Count(w => w[1] == 0xE5));
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }
    [Fact]
    public void PumpDeclineGreaterThanFivePercentAborts()
    {
        int reads = 0; var fake = Rig(() => ++reads == 1 ? 3000 : 2800); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }));
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }
    [Theory]
    [InlineData(0)] [InlineData(2400)] [InlineData(3400)]
    public void InvalidPumpBaselinePreventsCoolingWrites(int rpm)
    {
        var fake = Rig(() => rpm); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xE5);
    }
    [Fact]
    public void MissingCpuAfterModeChangeRestoresBalanced()
    {
        int reads = 0; var fake = Rig(); using var session = new X2Session(fake, true);
        CpuSnapshot Read() => ++reads == 1 ? Cpu() : throw new IOException("CPU source lost");
        Assert.Throws<IOException>(() => PumpTest.Run(session, Fixture.Configuration, Read, default, _ => { }, _ => { }));
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }
    [Fact]
    public void ModeThatDoesNotApplyAbortsWithoutFlashFallback()
    {
        var fake = Rig(ignoreModeWrites: true); using var session = new X2Session(fake, true);
        Assert.Throws<IOException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xB6);
        Assert.Equal(2, fake.Writes.Count(w => w[1] == 0xE5));
    }
    [Fact]
    public void CancellationStillRestoresAndVerifiesOriginalConfiguration()
    {
        var fake = Rig(); using var session = new X2Session(fake, true); using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), cancel.Token,
            _ => { }, _ => cancel.Cancel()));
        Assert.Equal(0, fake.Writes.Last(w => w[1] == 0xE5)[3]);
        Assert.Equal(2, fake.Writes.Count(w => w[1] == 0xD9));
    }
    [Fact]
    public void ReadOnlySessionNeverTransmitsPumpChanges()
    {
        var fake = Rig(); using var session = new X2Session(fake);
        Assert.Throws<InvalidOperationException>(() => PumpTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xE5);
    }
}
