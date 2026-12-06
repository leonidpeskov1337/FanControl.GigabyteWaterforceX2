using FanControl.GigabyteWaterforce.Protocol;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class X2PresetPlanTests
{
    [Fact]
    public void PumpTargetsNeverLeaveRequestedNominalRange()
    {
        foreach (var preset in X2PresetPlan.Presets.Where(p => p.Channel == CoolingChannel.Pump))
        {
            Assert.False(preset.FanStop);
            for (double t = 0; t <= 125; t += 0.5)
                Assert.InRange(X2PresetPlan.EvaluateTarget(preset, t), 2500, preset.Name == "Pump - Quiet" ? 2800 : 3000);
        }
    }

    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(double.NegativeInfinity)]
    [InlineData(-1)] [InlineData(126)]
    public void InvalidCpuDataDoesNotBecomeAValidCoolingRequest(double temperature)
    {
        foreach (var preset in X2PresetPlan.Presets)
            Assert.Throws<ArgumentOutOfRangeException>(() => X2PresetPlan.EvaluateTarget(preset, temperature));
    }

    [Fact]
    public void OnlyFanStopPresetProducesZeroAndInterpolationIsBounded()
    {
        foreach (var preset in X2PresetPlan.Presets)
        {
            for (int t = 0; t <= 125; t++)
            {
                int target = X2PresetPlan.EvaluateTarget(preset, t);
                if (preset.FanStop) { Assert.Equal(CoolingChannel.Fan, preset.Channel); Assert.Equal(t < 65 ? 0 : 1000, target); }
                else Assert.InRange(target, preset.Points.Min(p => p.Rpm), preset.Points.Max(p => p.Rpm));
            }
        }
        var low = X2PresetPlan.Presets.Single(p => p.Name == "Pump - Quiet");
        Assert.Equal(2575, X2PresetPlan.EvaluateTarget(low, 40));
        Assert.Equal(2725, X2PresetPlan.EvaluateTarget(low, 57.5));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(64, 0)] [InlineData(64.999, 0)]
    [InlineData(65, 1000)] [InlineData(65.001, 1000)] [InlineData(125, 1000)]
    public void FanStopHasExactRestartBoundary(double cpu, int expected)
    {
        var preset = X2PresetPlan.Presets.Single(p => p.Name == "Fans - Zero RPM");
        Assert.Equal(expected, X2PresetPlan.EvaluateTarget(preset, cpu));
        // Evaluation is stateless: dropping below65 stops again, with no hidden hysteresis.
        Assert.Equal(0, X2PresetPlan.EvaluateTarget(preset, 64.999));
    }
}
