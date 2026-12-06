using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Sensors;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using FanControl.Plugins;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class X2ControlIntegrationTests
{
    private static readonly X2ControlOptions Enabled = new() { EnableExperimentalX2Controls = true };
    private static WaterforceX2Device Device(ControlRig rig, ManualClock clock, bool enabled = true) =>
        new(() => rig.Open(enabled), clock, enabled ? Enabled : new(), () => { });

    [Fact]
    public void DefaultDeviceRemainsReadOnlyAndNeverClaimsMeasuredPwm()
    {
        var rig = new ControlRig(); using var device = Device(rig, new(), false);
        Assert.True(device.Connect()); device.SetFanDuty(78); device.SetPumpDuty(78); Assert.True(device.Update());
        Assert.Empty(rig.CoolingWrites); Assert.Null(device.FanDuty); Assert.Null(device.LiquidTemperature);
        Assert.Null(device.RequestedFanPercent); Assert.Null(device.RequestedPumpPercent);
    }

    [Fact]
    public void ActualSensorCallbacksOnlyQueueAndWorkerAppliesRequests()
    {
        var rig = new ControlRig(); var clock = new ManualClock(); using var device = Device(rig, clock);
        Assert.True(device.Connect());
        var fan = new X2FanTargetSensor(device); var pump = new X2PumpPresetSensor(device);
        int writes = rig.Transport.Writes.Count;
        fan.Set(78); pump.Set(78); Assert.Equal(writes, rig.Transport.Writes.Count);
        Assert.True(device.Update()); Assert.Equal(4, rig.PumpMode); // Pump priority; fan waits for the shared rate limit.
        for (int i = 0; i < 32; i++) { clock.Advance(TimeSpan.FromSeconds(1)); Assert.True(device.Update()); }
        fan.Update(); pump.Update();
        Assert.Equal(2100, rig.Target); Assert.Equal(100, pump.Value);
        Assert.InRange(fan.Value!.Value, 78.5f, 78.6f); Assert.Null(device.FanDuty);
        Assert.Equal("GigabyteWaterforce/GigabyteWaterforce/FanRpm", fan.PairedFanSensorId);
        Assert.Equal("GigabyteWaterforce/GigabyteWaterforce/PumpRpm", pump.PairedFanSensorId);
        Assert.DoesNotContain(rig.CoolingWrites, w => w[1] is 0xE0 or 0xB6 || (w[1] == 0xE6 && w[3] == 2));
    }

    [Fact]
    public void UnreviewedFirmwareCanMonitorButCannotControlEvenWhenOptedIn()
    {
        var rig = new ControlRig { FirmwareMinor = 1 }; using var device = Device(rig, new());
        Assert.True(device.Connect()); device.SetFanDuty(78); device.SetPumpDuty(78); Assert.True(device.Update());
        Assert.Equal(1100, device.FanRpm); Assert.NotNull(device.LastError); Assert.Empty(rig.CoolingWrites);
    }

    [Fact]
    public void TransportFaultRestoresOnceAndReconnectDoesNotReapplyAnOverride()
    {
        var first = new ControlRig(); var second = new ControlRig();
        var sessions = new Queue<X2Session>(new[] { first.Open(), second.Open() });
        using var device = new WaterforceX2Device(() => sessions.Dequeue(), new ManualClock(), Enabled, () => { });
        Assert.True(device.Connect()); device.SetFanDuty(100); Assert.True(device.Update());
        first.DropInput = true; Assert.False(device.Update());
        Assert.Contains("UNCONFIRMED", device.LastError);
        int count = first.CoolingWrites.Length; device.Disconnect(); Assert.Equal(count, first.CoolingWrites.Length);
        Assert.True(device.Connect()); device.SetFanDuty(100); device.SetPumpDuty(100); Assert.True(device.Update());
        Assert.Empty(second.CoolingWrites); Assert.Null(device.RequestedFanPercent); Assert.NotNull(device.LastError);
    }

    [Fact]
    public void ZeroPumpFaultDoesNotCrashAndDisablesFurtherCommands()
    {
        var rig = new ControlRig(); using var device = Device(rig, new());
        Assert.True(device.Connect()); device.SetPumpDuty(100); Assert.True(device.Update());
        rig.PumpOverride = 0; Assert.True(device.Update()); Assert.Equal(0, rig.PumpMode);
        Assert.NotNull(device.LastError); Assert.Null(device.RequestedPumpPercent);
        int count = rig.CoolingWrites.Length; device.SetPumpDuty(100); Assert.True(device.Update());
        Assert.Equal(count, rig.CoolingWrites.Length);
    }

    [Fact]
    public void PluginRegistersOptInControlsWithStablePairedIds()
    {
        var rig = new ControlRig(); var device = Device(rig, new());
        var plugin = new GigabyteWaterforcePlugin(null, () => device);
        try
        {
            plugin.Initialize(); var container = new Container(); plugin.Load(container);
            Assert.Empty(container.TempSensors); Assert.Equal(2, container.FanSensors.Count); Assert.Equal(2, container.ControlSensors.Count);
            // The installed host wraps raw sensor IDs as plugin.Name + "/" + sensor.Id,
            // but stores PairedFanSensorId verbatim. Validate that automatic pairing resolves
            // to exactly one registered speed sensor without calibration or hardware writes.
            foreach (var control in container.ControlSensors.Cast<IPluginControlSensor2>())
                Assert.Single(container.FanSensors, speed => plugin.Name + "/" + speed.Id == control.PairedFanSensorId);
            Assert.Contains(container.ControlSensors, c => c.Id == "GigabyteWaterforce/X2FanTarget");
            Assert.Contains(container.ControlSensors, c => c.Id == "GigabyteWaterforce/X2PumpPreset");
            Assert.Empty(rig.CoolingWrites);
        }
        finally { plugin.Close(); }
    }

    [Fact]
    public void BenchAcknowledgementStillMeansNoHidAccessEvenWithOptInControls()
    {
        var rig = new ControlRig(); var device = Device(rig, new()); var token = Guid.NewGuid();
        var plugin = new GigabyteWaterforcePlugin(null, () => device, benchToken: token);
        try
        {
            plugin.Initialize(); X2BenchObserver.RequirePaused(token);
            var container = new Container(); plugin.Load(container);
            foreach (var control in container.ControlSensors) { control.Set(78); control.Reset(); }
            Assert.Empty(rig.Transport.Writes);
        }
        finally { plugin.Close(); }
    }

    [Fact]
    public void DiagnosticGettersAreCachedAndModesComeFromReplies()
    {
        var rig = new ControlRig(); var clock = new ManualClock(); using var device = Device(rig, clock);
        Assert.True(device.Connect()); device.SetPumpDuty(100); Assert.True(device.Update());
        Assert.Equal(CoolingMode.Balanced, device.ObservedPumpMode); // Last DD preceded the command.
        clock.Advance(TimeSpan.FromSeconds(1)); Assert.True(device.Update());
        Assert.Equal(CoolingMode.Turbo, device.ObservedPumpMode);
        int count = rig.Transport.Writes.Count;
        for (int i = 0; i < 100; i++)
        {
            Assert.True(device.ControlsReady); Assert.False(device.ControlsFaulted);
            Assert.Equal(100, device.RequestedPumpPercent); Assert.Equal(CoolingMode.Quiet, device.ObservedFanMode);
        }
        Assert.Equal(count, rig.Transport.Writes.Count);
    }

    [Fact]
    public void DisposeRestoresBothTouchedChannelsAndIsIdempotent()
    {
        var rig = new ControlRig(); var clock = new ManualClock(); var device = Device(rig, clock);
        Assert.True(device.Connect()); device.SetPumpDuty(100); Assert.True(device.Update());
        clock.Advance(TimeSpan.FromSeconds(1)); device.SetFanDuty(78); Assert.True(device.Update());
        Assert.Equal(1, rig.FanMode); Assert.Equal(4, rig.PumpMode);
        device.Dispose(); Assert.Equal(6, rig.FanMode); Assert.Equal(0, rig.PumpMode);
        int count = rig.CoolingWrites.Length;
        device.Dispose(); device.SetFanDuty(100); device.SetPumpDuty(100); Assert.Equal(count, rig.CoolingWrites.Length);
        Assert.True(rig.Transport.Disposed); Assert.False(device.Connect());
    }

    private sealed class Container : IPluginSensorsContainer
    {
        public List<IPluginControlSensor> ControlSensors { get; } = new();
        public List<IPluginSensor> FanSensors { get; } = new();
        public List<IPluginSensor> TempSensors { get; } = new();
    }
}
