using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class FanTestSafetyTests
{
    private static CpuSnapshot Cpu(float temperature = 50) => new(new(temperature, DateTimeOffset.UtcNow, "/amdcpu/0/temperature/2"), 4000, 10, 30);
    private static FakeTransport Rig(Func<int>? pump = null, Func<int>? fan = null)
    {
        var fake = new FakeTransport();
        byte fanMode = 6;
        fake.OnWrite = report =>
        {
            if (report[1] == 0xE5 && report[2] == 1) fanMode = report[3];
            if (report[1] == 0xDA)
            {
                int rpm = pump?.Invoke() ?? 2950;
                int fanRpm = fan?.Invoke() ?? 1100;
                fake.Replies.Enqueue(FakeTransport.Reply(0xDA, (byte)fanRpm, (byte)(fanRpm >> 8), 0, (byte)rpm, (byte)(rpm >> 8), 0));
            }
            else if (report[1] == 0xDD) fake.Replies.Enqueue(FakeTransport.Reply(0xDD, fanMode, 0));
            else if (report[1] == 0xD9) fake.Replies.Enqueue(Fixture.Read("fan-curve.hex"));
        };
        return fake;
    }
    [Fact]
    public void ChangedOriginalConfigurationRequiresReviewBeforeAnyIo()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration with { FanMode = CoolingMode.Turbo },
            () => Cpu(), default, _ => { }, _ => { }));
        Assert.Empty(fake.Writes);
    }
    [Fact]
    public void RequestsAboveIceRatedMaximumAreBlockedWithoutWrites()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        var control = new X2RuntimeControl(session, Fixture.Configuration);
        Assert.Throws<ArgumentOutOfRangeException>(() => control.TrySetFanTarget(2401));
        Assert.Throws<ArgumentOutOfRangeException>(() => control.TrySetFanTarget(2800));
        Assert.Empty(fake.Writes);
    }
    [Theory]
    [InlineData(0, 2, 0)] [InlineData(2, 2, 0)] [InlineData(1, 1, 9)] [InlineData(1, 2, 1)]
    public void OtherModelsAndFirmwareStayReadOnly(byte model, byte major, byte minor)
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        var config = Fixture.Configuration with { Identity = new(new(major, minor), model, 2) };
        Assert.Throws<NotSupportedException>(() => new X2RuntimeControl(session, config));
        Assert.Empty(fake.Writes);
    }
    [Theory]
    [InlineData(1000)] [InlineData(1500)] [InlineData(2000)] [InlineData(2400)]
    public void ProposedRangeTargetsSerializeAndRestoreInMocksOnly(int target)
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        FanTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }, target);
        var curve = fake.Writes.First(w => w[1] == 0xE6);
        Assert.Equal(target, curve[5] << 8 | curve[6]);
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] == 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }
    [Fact]
    public void HigherTargetUnexpectedFanDropAbortsAndRestores()
    {
        int reads = 0;
        var fake = Rig(fan: () => ++reads == 1 ? 1100 : 885); using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }, 1500));
        Assert.Contains("950-RPM floor", error.Message);
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }
    [Fact]
    public void LiveHigherTargetsAreBlockedBeforeCpuOrDeviceAccess()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        foreach (int target in new[] { 1500, 2000, 2400 })
            Assert.Throws<NotSupportedException>(() => FanTest.Run(session, Fixture.Configuration, null!, default, _ => { }, target));
        Assert.Empty(fake.Writes);
    }

    [Theory]
    [InlineData(2000)] [InlineData(2400)]
    public void ReviewedLivePathCannotEnableRemainingRangeTargets(int target)
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<NotSupportedException>(() => FanTest.RunLive(session, Fixture.Configuration,
            _ => throw new Exception("CPU must not be accessed"), default, _ => { }, target));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void CancellationAfterBaselineLoggingPreventsTheFirstCoolingWrite()
    {
        using var cancel = new CancellationTokenSource();
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<OperationCanceledException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), cancel.Token, _ => cancel.Cancel(), _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE5 or 0xE6);
    }

    [Fact]
    public void CancellationAfterModeWriteRestoresWithoutSendingTheTestCurve()
    {
        using var cancel = new CancellationTokenSource();
        var fake = Rig(); var usualWrite = fake.OnWrite;
        fake.OnWrite = report =>
        {
            usualWrite!(report);
            if (report[1] == 0xE5 && report[2] == 1) cancel.Cancel();
        };
        using var session = new X2Session(fake, true);
        Assert.Throws<OperationCanceledException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), cancel.Token, _ => { }, _ => { }, 1500));
        var curves = fake.Writes.Where(w => w[1] == 0xE6).ToArray();
        Assert.Single(curves);
        Assert.Equal(Fixture.Read("gcc-fan-original-curve.hex"), curves[0]);
        Assert.Equal(Fixture.Read("gcc-fan-quiet.hex"), fake.Writes.Last(w => w[1] == 0xE5));
    }

    [Fact]
    public void ReviewedTransitionRejectsPumpAboveTheOfficialToleranceBeforeControl()
    {
        var fake = Rig(pump: () => 3400); using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), default, _ => { }, _ => { }, 1500));
        Assert.Contains("2500..3300", error.Message);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE5 or 0xE6);
    }

    [Fact]
    public void ReviewedTransitionRequiresAnActualSettledSpeedResponse()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), default, _ => { }, _ => { }, 1500, requireSettledResponse: true));
        Assert.Contains("target response not established", error.Message);
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void ReviewedTransitionPassesWithThreeSettledResponsesAndRestores()
    {
        int reads = 0;
        var fake = Rig(fan: () => ++reads == 1 ? 1100 : 1500);
        using var session = new X2Session(fake, true);
        var records = new List<object>();
        FanTest.Run(session, Fixture.Configuration, () => Cpu(), default, records.Add, _ => { },
            1500, requireSettledResponse: true);
        Assert.Contains(records, r => (string?)r.GetType().GetProperty("kind")?.GetValue(r) == "fan-target-verified");
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Fact]
    public void ReviewedTransitionDoesNotAverageAwayAnOutlier()
    {
        int reads = 0;
        var fake = Rig(fan: () => ++reads == 1 ? 1100 : reads == 10 ? 1800 : 1500);
        using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), default, _ => { }, _ => { }, 1500, requireSettledResponse: true));
        Assert.Contains("1500, 1800, 1500", error.Message);
    }

    [Fact]
    public void ReviewedTransitionCannotPassWithoutMeaningfulIncreaseFromBaseline()
    {
        int reads = 0;
        var fake = Rig(fan: () => ++reads == 1 ? 1300 : 1350);
        using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), default, _ => { }, _ => { }, 1500, requireSettledResponse: true));
        Assert.Contains("1400..1725", error.Message);
    }
    [Fact]
    public void LostObserverBeforeFirstControlPreventsCoolingWrites()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<IOException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(), default,
            _ => { }, _ => { }, checkObserver: () => throw new IOException("Observer lost")));
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE5 or 0xE6);
    }

    [Fact]
    public void ReviewedHigherPointRejectsOvershootAboveTheIceRatedTolerance()
    {
        int reads = 0;
        var fake = Rig(fan: () => ++reads == 1 ? 1100 : 2641);
        using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), default, _ => { }, _ => { }, 2400, requireSettledResponse: true, reviewedHigherPoint: true));
        Assert.Contains("2640", error.Message);
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
    }

    [Theory]
    [InlineData(2000)] [InlineData(2400)]
    public void ReviewedHigherPointsRequireAndVerifyActualResponses(int target)
    {
        int reads = 0; var fake = Rig(fan: () => ++reads == 1 ? 1100 : target);
        using var session = new X2Session(fake, true); var records = new List<object>();
        FanTest.Run(session, Fixture.Configuration, () => Cpu(), default, records.Add, _ => { }, target,
            requireSettledResponse: true, reviewedHigherPoint: true);
        Assert.Contains(records, r => (string?)r.GetType().GetProperty("kind")?.GetValue(r) == "fan-target-verified");
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }

    [Fact]
    public void ReviewedHigherPointCannotDisableResponseVerification()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<ArgumentException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(), default,
            _ => { }, _ => { }, 2400, reviewedHigherPoint: true));
        Assert.Empty(fake.Writes);
    }

    [Fact]
    public void ReviewedHigherPointDoesNotAverageAwayAnOutlier()
    {
        int reads = 0; var fake = Rig(fan: () => ++reads == 1 ? 1100 : reads == 10 ? 2201 : 2000);
        using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(), default, _ => { }, _ => { }, 2000, requireSettledResponse: true, reviewedHigherPoint: true));
        Assert.Contains("2000, 2201, 2000", error.Message);
    }

    [Fact]
    public void Captured947ReportIsPreservedAndTriggersRestoration()
    {
        var captured = WaterforceX2Protocol.ParseRpm(Fixture.Read("fan-transition-947.hex"));
        Assert.Equal(947, captured.Fan); Assert.Equal(2983, captured.Pump);
        int reads = 0;
        var fake = Rig(pump: () => captured.Pump, fan: () => ++reads == 1 ? 1041 : captured.Fan);
        using var session = new X2Session(fake, true);
        var error = Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration,
            () => Cpu(45.75f), default, _ => { }, _ => { }, 2400, requireSettledResponse: true, reviewedHigherPoint: true));
        Assert.Contains("947 RPM", error.Message);
        Assert.Equal(6, fake.Writes.Last(w => w[1] == 0xE5)[3]);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE5 && w[2] == 2));
    }

    [Fact]
    public void HotBaselinePreventsAllCoolingWrites()
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(70), default, _ => { }, _ => { }));
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xE5 or 0xE6);
    }
    [Theory]
    [InlineData(float.NaN)] [InlineData(float.PositiveInfinity)] [InlineData(0)]
    public void InvalidCpuPreventsCoolingWrites(float temperature)
    {
        var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(temperature), default, _ => { }, _ => { }));
        Assert.Empty(fake.Writes);
    }
    [Fact]
    public void PumpDropAbortsAndRestoresFanWithoutTouchingPump()
    {
        int reads = 0;
        var fake = Rig(() => ++reads == 1 ? 2950 : 0); using var session = new X2Session(fake, true);
        Assert.Throws<InvalidOperationException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(), default, _ => { }, _ => { }));
        Assert.Contains(fake.Writes, w => w[1] == 0xE5 && w[2] == 1 && w[3] == 6);
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xB6 or 0xE0 || (w[1] == 0xE5 && w[2] == 2));
    }
    [Fact]
    public void LostCpuSourceAbortsAndRestores()
    {
        int reads = 0; var fake = Rig(); using var session = new X2Session(fake, true);
        CpuSnapshot Read() => ++reads == 1 ? Cpu() : throw new IOException("CPU source lost");
        Assert.Throws<IOException>(() => FanTest.Run(session, Fixture.Configuration, Read, default, _ => { }, _ => { }));
        Assert.Contains(fake.Writes, w => w[1] == 0xE5 && w[2] == 1 && w[3] == 6);
    }
    [Fact]
    public void CancellationRestoresOriginalFanCurve()
    {
        using var cancel = new CancellationTokenSource(); var fake = Rig(); using var session = new X2Session(fake, true);
        Assert.Throws<OperationCanceledException>(() => FanTest.Run(session, Fixture.Configuration, () => Cpu(), cancel.Token,
            _ => { }, _ => cancel.Cancel()));
        Assert.Contains(fake.Writes, w => w.SequenceEqual(WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Fan, Fixture.Configuration.FanCurve)));
    }
    [Fact]
    public void NormalTestTakesTenSamplesAndVerifiesRollback()
    {
        var records = new List<object>(); var fake = Rig(); using var session = new X2Session(fake, true);
        FanTest.Run(session, Fixture.Configuration, () => Cpu(), default, records.Add, _ => { });
        Assert.Equal(11, fake.Writes.Count(w => w[1] == 0xDA)); // Baseline plus ten samples.
        Assert.Equal(12, records.Count); // Baseline, ten monitored samples and rollback result.
        Assert.DoesNotContain(fake.Writes, w => w[1] is 0xB6 or 0xE0);
    }
}
