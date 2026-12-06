using FanControl.GigabyteWaterforce.Telemetry;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class CpuStartupReadinessTests
{
    private static CpuSnapshot Cpu() => new(new(45, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);

    [Fact]
    public void DelayedPublicationReturnsOnlyTheRealSample()
    {
        var clock = new ManualClock(); int reads = 0, missing = 0; var expected = Cpu();
        var actual = CpuStartupReadiness.Read(_ => ++reads < 3 ? throw new IOException("not published") : expected,
            default, 1000, _ => missing++, clock, _ => clock.Advance(TimeSpan.FromMilliseconds(250)));
        Assert.Same(expected, actual); Assert.Equal(3, reads); Assert.Equal(2, missing);
    }

    [Fact]
    public void MissingSourceStopsAtTheBudgetWithoutFabricatingATemperature()
    {
        var clock = new ManualClock(); int reads = 0;
        Assert.Throws<TimeoutException>(() => CpuStartupReadiness.Read(_ => { reads++; throw new IOException("missing"); },
            default, 1000, _ => { }, clock, _ => clock.Advance(TimeSpan.FromMilliseconds(250))));
        Assert.Equal(4, reads);
    }

    [Fact]
    public void CancellationEndsTheStartupWait()
    {
        using var cancel = new CancellationTokenSource(); int reads = 0;
        Assert.Throws<OperationCanceledException>(() => CpuStartupReadiness.Read(_ => { reads++; throw new IOException("missing"); },
            cancel.Token, 1000, _ => { }, new ManualClock(), _ => cancel.Cancel()));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void ValidResultArrivingAfterDeadlineIsRejected()
    {
        var clock = new ManualClock();
        Assert.Throws<TimeoutException>(() => CpuStartupReadiness.Read(_ => { clock.Advance(TimeSpan.FromSeconds(2)); return Cpu(); },
            default, 1000, _ => { }, clock));
    }

    [Fact]
    public void DefaultHasNoRetryAndProgrammingErrorsAreNotMasked()
    {
        int reads = 0;
        Assert.Throws<IOException>(() => CpuStartupReadiness.Read(_ => { reads++; throw new IOException("missing"); }, default, 0, _ => { }));
        Assert.Equal(1, reads);
        Assert.Throws<InvalidOperationException>(() => CpuStartupReadiness.Read(_ => throw new InvalidOperationException("bad API"), default, 1000, _ => { }));
    }
}
