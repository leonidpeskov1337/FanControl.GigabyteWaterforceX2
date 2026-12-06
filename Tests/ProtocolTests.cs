using FanControl.GigabyteWaterforce.Protocol;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class ProtocolTests
{
    [Theory]
    [InlineData(0x1044, 0x7A4D, WaterforceGeneration.X)]
    [InlineData(0x0414, 0x7A5E, WaterforceGeneration.X2)]
    public void IdentifiesBothGenerations(int vendor, int product, WaterforceGeneration generation) =>
        Assert.Equal(generation, WaterforceX2Protocol.Identify(vendor, product));

    [Theory]
    [InlineData(0x1044, 0x7A5E)] [InlineData(0x0414, 0x7A4D)] [InlineData(0, 0)]
    public void RejectsMismatchedIdentity(int vendor, int product) => Assert.Null(WaterforceX2Protocol.Identify(vendor, product));

    [Theory]
    [InlineData(256, 6143)] [InlineData(257, 6144)] [InlineData(64, 64)] [InlineData(0, 0)]
    public void RejectsUnexpectedX2Descriptor(int input, int output) =>
        Assert.Throws<NotSupportedException>(() => WaterforceX2Protocol.ValidateReportLengths(input, output));

    [Fact]
    public void FramesReportIdWithoutLeadingZeroAndPads()
    {
        var report = WaterforceX2Protocol.Query(0xD9, CoolingChannel.Pump);
        Assert.Equal(6144, report.Length);
        Assert.Equal(new byte[] { 0x99, 0xD9, 2 }, report[..3]);
        Assert.All(report[3..], b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(0xB6)] [InlineData(0xE0)] [InlineData(0xE5)] [InlineData(0xA1)] [InlineData(0xC8)]
    public void QueryWhitelistExcludesMutations(int command) => Assert.Throws<ArgumentException>(() => WaterforceX2Protocol.Query((byte)command));

    [Fact]
    public void ParsesCapturedFirmwareModelQuantityAndCurves()
    {
        Assert.Equal(new FirmwareVersion(2, 0), WaterforceX2Protocol.ParseFirmware(Fixture.Read("firmware.hex")));
        Assert.Equal(1, WaterforceX2Protocol.ParseModel(Fixture.Read("model.hex")));
        Assert.Equal(2, WaterforceX2Protocol.ParseFanQuantity(Fixture.Read("quantity.hex")));
        Assert.Equal((CoolingMode.Quiet, CoolingMode.Balanced), WaterforceX2Protocol.ParseModes(Fixture.Read("modes.hex")));
        Assert.Equal(Fixture.Configuration.FanCurve, WaterforceX2Protocol.ParseCurve(Fixture.Read("fan-curve.hex"), CoolingChannel.Fan));
        Assert.Equal(Fixture.Configuration.PumpCurve, WaterforceX2Protocol.ParseCurve(Fixture.Read("pump-curve.hex"), CoolingChannel.Pump));
        Assert.Contains("360I", Fixture.Configuration.Identity.Model);
    }

    [Fact]
    public void ParsesCapturedRpmWithoutInventingTemperature()
    {
        Assert.Equal(new X2Rpm(1108, 2974), WaterforceX2Protocol.ParseRpm(Fixture.Read("rpm.hex")));
        using var device = new WaterforceX2Device(); // Construction only: never Connect/Update in automated tests.
        Assert.Null(device.LiquidTemperature); Assert.Null(device.FanDuty);
        Assert.Null(device.FanRpm); Assert.Null(device.PumpRpm);
        device.SetPumpDuty(0); // Default monitoring cannot open or write hardware from a callback.
        Assert.False(device.ExperimentalControlsEnabled); Assert.Null(device.RequestedPumpPercent);
        Assert.NotNull(device.LastError);
    }

    [Fact]
    public void CapturedFanTransitionDipsArePreservedWithoutFiltering()
    {
        Assert.Equal(new X2Rpm(885, 2934), WaterforceX2Protocol.ParseRpm(Fixture.Read("fan-transition-885.hex")));
        Assert.Equal(new X2Rpm(910, 2991), WaterforceX2Protocol.ParseRpm(Fixture.Read("fan-transition-910.hex")));
        Assert.Equal(48, Fixture.Read("fan-transition-910.hex")[8]);
    }
    [Fact]
    public void RpmIs24BitLittleEndian()
    {
        var data = FakeTransport.Reply(0xDA, 0x56, 0x34, 0x12, 0xEF, 0xCD, 0xAB);
        Assert.Equal(new X2Rpm(0x123456, 0xABCDEF), WaterforceX2Protocol.ParseRpm(data));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(7)] [InlineData(255)] [InlineData(257)]
    public void RejectsTruncatedOrOversizedReplies(int length) =>
        Assert.Throws<InvalidDataException>(() => WaterforceX2Protocol.ParseRpm(new byte[length]));

    [Fact]
    public void RejectsWrongReportIdEchoAndCurveChannel()
    {
        var data = FakeTransport.Reply(0xDA);
        data[0] = 0;
        Assert.Throws<InvalidDataException>(() => WaterforceX2Protocol.ParseRpm(data));
        Assert.Throws<InvalidDataException>(() => WaterforceX2Protocol.ParseRpm(FakeTransport.Reply(0xDD)));
        Assert.Throws<InvalidDataException>(() => WaterforceX2Protocol.ParseCurve(Fixture.Read("fan-curve.hex"), CoolingChannel.Pump));
        Assert.Throws<InvalidDataException>(() => WaterforceX2Protocol.ParseModes(FakeTransport.Reply(0xDD, 8, 0)));
        Assert.Equal((CoolingMode.FixedRpm, CoolingMode.Balanced), WaterforceX2Protocol.ParseModes(FakeTransport.Reply(0xDD, 3, 0)));
    }

    [Fact]
    public void FanCurveUsesX2ChannelAndBigEndianRpm()
    {
        var report = WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, Fixture.Configuration.FanCurve);
        Assert.Equal(Convert.FromHexString("99E600010003E81E03E83205DC5009C4"), report[..16]);
        Assert.All(report[16..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void PumpSerializationNeverUsesLegacyTwoParameterSequence()
    {
        var report = WaterforceX2Protocol.SetMode(new(2, 0), CoolingChannel.Pump, CoolingMode.Turbo);
        Assert.Equal(new byte[] { 0x99, 0xE5, 2, 4 }, report[..4]);
        Assert.All(report[4..], b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(CoolingChannel.Fan, CoolingMode.Balanced, "gcc-fan-balanced.hex")]
    [InlineData(CoolingChannel.Fan, CoolingMode.Quiet, "gcc-fan-quiet.hex")]
    [InlineData(CoolingChannel.Pump, CoolingMode.Balanced, "gcc-pump-balanced.hex")]
    [InlineData(CoolingChannel.Fan, CoolingMode.Customized, "gcc-fan-customized.hex")]
    public void ModeReportsMatchCompleteVendorCapture(CoolingChannel channel, CoolingMode mode, string fixture)
    {
        // Actual GCC output submissions on firmware 2.0 ICE; provenance is beside the fixtures.
        Assert.Equal(Fixture.Read(fixture), WaterforceX2Protocol.SetMode(new(2, 0), channel, mode));
    }

    [Fact]
    public void OriginalFanCurveReportMatchesCompleteVendorCapture()
    {
        Assert.Equal(Fixture.Read("gcc-fan-original-curve.hex"),
            WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, Fixture.Configuration.FanCurve));
    }

    [Theory]
    [InlineData(CoolingMode.ZeroRpm)] [InlineData(CoolingMode.Customized)] [InlineData(CoolingMode.FixedRpm)]
    [InlineData(CoolingMode.Quiet)] [InlineData(CoolingMode.Performance)] [InlineData(CoolingMode.Default)]
    public void PumpOnlySupportsDocumentedPresets(CoolingMode mode) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WaterforceX2Protocol.SetMode(new(2, 0), CoolingChannel.Pump, mode));

    [Theory]
    [InlineData(0)] [InlineData(1600)] [InlineData(2499)] [InlineData(3001)]
    public void PumpCurvePolicyRejectsTargetsOutsideManufacturerEnvelope(int rpm)
    {
        var points = Fixture.Configuration.PumpCurve.Select(p => p with { Rpm = (ushort)rpm }).ToArray();
        Assert.Throws<ArgumentOutOfRangeException>(() => WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Pump, points));
    }

    [Fact]
    public void RejectsUnknownFirmwareChannelsAndCurveShapes()
    {
        Assert.Throws<NotSupportedException>(() => WaterforceX2Protocol.SetMode(new(3, 0), CoolingChannel.Fan, CoolingMode.Turbo));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaterforceX2Protocol.SetMode(new(2, 0), (CoolingChannel)0, CoolingMode.Turbo));
        Assert.Throws<ArgumentException>(() => WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, Array.Empty<CurvePoint>()));
        var points = Fixture.Configuration.FanCurve; points[1] = points[0];
        Assert.Throws<ArgumentException>(() => WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, points));
    }

    [Theory]
    [InlineData(float.NaN)] [InlineData(float.PositiveInfinity)] [InlineData(float.NegativeInfinity)] [InlineData(-1)] [InlineData(101)]
    public void RejectsInvalidPercentages(float value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WaterforceX2Protocol.FanPercentToTarget(value));
        using var original = new GigabyteWaterforceDevice();
        Assert.Throws<ArgumentOutOfRangeException>(() => original.SetFanDuty(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => original.SetPumpDuty(value));
    }

    [Theory]
    [InlineData(0, 1000)] [InlineData(50, 1700)] [InlineData(100, 2400)]
    public void PercentageMeansNormalizedTargetRpm(float value, int expected) => Assert.Equal(expected, WaterforceX2Protocol.FanPercentToTarget(value));
}
