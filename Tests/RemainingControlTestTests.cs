using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class RemainingControlTestTests
{
    [Fact]
    public void FailedFanGroupIsBlockedBeforeAnyDependencyOrHardwareAccess()
    {
        var error = Assert.Throws<NotSupportedException>(() => RemainingControlTest.Run(null!, null!, null!, default, _ => { }, () => { }));
        Assert.Contains("947", error.Message);
    }
    private static CpuSnapshot Cpu(float value = 50) => new(new(value, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 5, 30);

    [Fact]
    public void TransientlyHighRestoredFanMustSettleForThreeConsecutiveReadings()
    {
        int reads = 0;
        RemainingControlTest.WaitForRestoration(() => (Cpu(), new X2Rpm(++reads <= 2 ? 1600 : 1100, 2950)),
            default, _ => { }, _ => { });
        Assert.Equal(5, reads);
    }

    [Fact]
    public void UnsettledOrUnsafeTelemetryStopsRemainingPhases()
    {
        Assert.Throws<InvalidOperationException>(() => RemainingControlTest.WaitForRestoration(() => (Cpu(), new X2Rpm(1600, 2950)),
            default, _ => { }, _ => { }));
        Assert.Throws<InvalidOperationException>(() => RemainingControlTest.WaitForRestoration(() => (Cpu(), new X2Rpm(1100, 0)),
            default, _ => { }, _ => { }));
        Assert.Throws<InvalidOperationException>(() => RemainingControlTest.WaitForRestoration(() => (Cpu(76), new X2Rpm(1100, 2950)),
            default, _ => { }, _ => { }));
    }

    [Fact]
    public void MissingCpuOrCancellationCannotReturnASettledState()
    {
        Assert.Throws<IOException>(() => RemainingControlTest.WaitForRestoration(() => throw new IOException("CPU missing"),
            default, _ => { }, _ => { }));
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => RemainingControlTest.WaitForRestoration(() =>
        { cancel.Cancel(); return (Cpu(), new X2Rpm(1100, 2950)); }, cancel.Token, _ => { }, _ => { }));
    }
}
