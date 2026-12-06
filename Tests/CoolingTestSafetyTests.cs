using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class CoolingTestSafetyTests
{
    private static CpuSnapshot Cpu(float temperature) => new(new(temperature, DateTimeOffset.UtcNow,
        "/amdcpu/0/temperature/2"), 4000, 10, 30);

    [Fact]
    public void ReadOnlyPreflightUsesFiveStableSamplesAndTheLastRealValue()
    {
        var input = new Queue<float>(new float[] { 46, 58, 60, 59, 57, 55, 54, 53, 54, 54 });
        var seen = new List<object>();
        var baseline = CoolingTestSafety.WaitForStableCpu(() => Cpu(input.Dequeue()), default, seen.Add, _ => { });
        Assert.Equal(54, baseline.Temperature.Celsius);
        Assert.Equal(10, seen.Count);
    }
    [Fact]
    public void HotSamplesClearTheWindowAndUnstableCpuDoesNotPass()
    {
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() => CoolingTestSafety.WaitForStableCpu(
            () => Cpu(++calls % 2 == 0 ? 70 : 50), default, _ => { }, _ => { }));
        Assert.Equal(20, calls);
    }
    [Fact]
    public void CapturedStartupDeclineDoesNotEndAtTheFormerFourteenSecondCap()
    {
        // First 15 values are the 22:37:25..39 preflight; the final 48C is synthetic continuation.
        var input = new Queue<float>(new float[] { 63.75f, 62.25f, 60.75f, 59, 57.5f, 61.125f,
            58.875f, 56.875f, 53.625f, 52.375f, 51.375f, 50.375f, 49.625f, 48.875f, 48.25f, 48 });
        var records = new List<object>();
        var baseline = CoolingTestSafety.WaitForStableCpu(() => Cpu(input.Dequeue()), default, records.Add, _ => { });
        Assert.Equal(48, baseline.Temperature.Celsius); Assert.Equal(16, records.Count);
    }
    [Fact]
    public void CancellationAndUnavailableCpuCannotYieldABaseline()
    {
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => CoolingTestSafety.WaitForStableCpu(() => Cpu(50), cancel.Token, _ => { }, _ => { }));
        Assert.Throws<IOException>(() => CoolingTestSafety.WaitForStableCpu(() => throw new IOException("CPU lost"), default, _ => { }, _ => { }));
    }
    [Fact]
    public void FaultReportSeparatesRelativeCpuRiseFromAbsoluteOvertemperature()
    {
        var faults = CoolingTestSafety.RunFaults(Cpu(49), new(1100, 2984), Cpu(59.875f), new(885, 2934), 0.9, 4000, 3200);
        Assert.Single(faults);
        Assert.Contains("CPU rise", faults[0]); Assert.Contains("baseline", faults[0]);
        Assert.Empty(CoolingTestSafety.RunFaults(Cpu(50), new(1100, 2984), Cpu(60), new(1100, 2934), 0.9, 4000, 3200));
    }
    [Fact]
    public void FaultReportPreservesAllExistingSafetyThresholds()
    {
        var faults = CoolingTestSafety.RunFaults(Cpu(50), new(1100, 3000), Cpu(76), new(100, 0), 0.9, 4000, 3200);
        Assert.Equal(4, faults.Length);
        Assert.Contains(faults, f => f.Contains("exceeds 75C"));
        Assert.Contains(faults, f => f.Contains("Pump 0 RPM"));
        Assert.Contains(faults, f => f.Contains("Fan 100 RPM"));
    }
}
