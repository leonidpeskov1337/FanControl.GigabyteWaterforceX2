using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class HostTelemetryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static CpuMeasurement Fresh => new(47.2f, Now, "/amdcpu/0/temperature/2");
    [Fact]
    public void FirmwareOnePlacesCpuAtByteThreeAndPowerLittleEndian()
    {
        var report = HostTelemetry.Serialize(new(1, 9), Fresh, Now, true, 32, 16, 4350, 25, 300);
        Assert.Equal(Convert.FromHexString("99E0002F200404100000192C01"), report[..13]);
        Assert.All(report[13..], b => Assert.Equal(0, b));
    }
    [Fact]
    public void FirmwareTwoPlacesCpuAtByteFourAndPowerBigEndian()
    {
        var report = HostTelemetry.Serialize(new(2, 0), Fresh, Now, true, 32, 16, 4350, 25, 300);
        Assert.Equal(0x99, report[0]); Assert.Equal(0xE0, report[1]);
        Assert.Equal(47, report[4]); Assert.Equal(4, report[6]); Assert.Equal(4, report[7]);
        Assert.Equal(25, report[11]); Assert.Equal(1, report[12]); Assert.Equal(44, report[13]);
        Assert.All(report[24..], b => Assert.Equal(0, b));
    }
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(111)] [InlineData(float.NaN)] [InlineData(float.PositiveInfinity)]
    public void RejectsInvalidTemperatures(float celsius) => Assert.Throws<InvalidOperationException>(() =>
        HostTelemetry.Serialize(new(2, 0), Fresh with { Celsius = celsius }, Now, true, 32, 16, 4000, 20, 50));

    [Fact]
    public void RejectsMissingFutureStaleAndUnidentifiedMeasurements()
    {
        foreach (var sample in new CpuMeasurement?[] { null, Fresh with { ObservedAt = Now.AddSeconds(-4) },
            Fresh with { ObservedAt = Now.AddSeconds(1) }, Fresh with { SensorId = "" } })
            Assert.Throws<InvalidOperationException>(() => HostTelemetry.Serialize(new(2, 0), sample, Now, true, 32, 16, 4000, 20, 50));
    }
    [Fact]
    public void HostScheduleUses1500MillisecondsAndNeverReplaysStaleData()
    {
        var clock = new ManualClock(); var sent = new List<byte[]>();
        var schedule = new HostTelemetrySchedule(sent.Add, clock);
        var sample = new CpuSnapshot(Fresh, 4000, 20, 50);
        Assert.True(schedule.TryPublish(new(2, 0), sample, true, 32, 16));
        Assert.False(schedule.TryPublish(new(2, 0), sample, true, 32, 16));
        clock.Advance(TimeSpan.FromMilliseconds(1500));
        Assert.True(schedule.TryPublish(new(2, 0), sample, true, 32, 16));
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Throws<InvalidOperationException>(() => schedule.TryPublish(new(2, 0), sample, true, 32, 16));
        Assert.Throws<InvalidOperationException>(() => schedule.TryPublish(new(2, 0), null, true, 32, 16));
        Assert.Equal(2, sent.Count);
    }
}
