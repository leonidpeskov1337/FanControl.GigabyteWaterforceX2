using FanControl.GigabyteWaterforce.Protocol;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class LegacyTests
{
    [Fact]
    public void SyntheticLegacyStatusKeepsOriginalOffsetsAndSixteenBitRpm()
    {
        // Synthetic first-generation fixture, not a capture of the user's X II.
        var report = new byte[64];
        Convert.FromHexString("99DA3412FF7856FF28320000001E05").CopyTo(report, 0);
        Assert.Equal(new LegacyReading(0x1234, 0x5678, 40, 50, 30.5f), LegacyWaterforceProtocol.ParseStatus(report));
    }
    [Fact]
    public void LegacyFanFramingRemainsDistinctFromX2()
    {
        var report = LegacyWaterforceProtocol.FanReport(1500, 64);
        Assert.Equal(Convert.FromHexString("99E601010005DC1E05DC3205DC4105DC"), report[..16]);
        Assert.All(report[16..], b => Assert.Equal(0, b));
        Assert.Equal(1, report[2]);
    }
    [Theory]
    [InlineData(-1, 750)] [InlineData(0, 750)] [InlineData(2800, 2799)] [InlineData(int.MaxValue, 2799)]
    public void LegacyFanSerializerClampsToOriginalSafeRange(int input, int expected)
    {
        var report = LegacyWaterforceProtocol.FanReport(input, 64);
        Assert.Equal(expected, report[5] << 8 | report[6]);
    }
    [Theory]
    [InlineData(true, 6, 4)] [InlineData(false, 5, 0)]
    public void LegacyPumpModePairPreservedWithoutRepeatedFlashWrites(bool turbo, byte mode, byte parameter)
    {
        var reports = LegacyWaterforceProtocol.PumpReports(turbo, 64);
        Assert.Equal(2, reports.Length);
        Assert.Equal(new byte[] { 0x99, 0xE5, 1, mode }, reports[0][..4]);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, parameter }, reports[1][..4]);
        Assert.DoesNotContain(reports, r => r[1] == 0xB6);
    }
    [Fact]
    public void LegacyRejectsMalformedStatusAndReportLength()
    {
        Assert.Throws<InvalidDataException>(() => LegacyWaterforceProtocol.ParseStatus(new byte[14]));
        Assert.Throws<InvalidDataException>(() => LegacyWaterforceProtocol.ParseStatus(FakeTransport.Reply(0xDD)));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyWaterforceProtocol.FanReport(1500, 15));
        Assert.Throws<ArgumentOutOfRangeException>(() => LegacyWaterforceProtocol.PumpReports(true, 3));
    }
}
