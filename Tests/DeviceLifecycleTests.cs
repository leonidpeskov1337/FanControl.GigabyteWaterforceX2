using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;
using FanControl.Plugins;
using Xunit;
using FanControl.GigabyteWaterforce.Telemetry;

namespace FanControl.GigabyteWaterforce.Tests;

public class DeviceLifecycleTests
{
    [Fact]
    public void BenchObserverNeverConnectsAndAcknowledgementEndsAtClose()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows bench acknowledgement test.");
        var fake = new FakeDevice(WaterforceGeneration.X2);
        var token = Guid.NewGuid();
        var plugin = new GigabyteWaterforcePlugin(null, () => fake, benchToken: token);
        EventWaitHandle? retainedAcknowledgement = null;
        try
        {
            plugin.Initialize();
            X2BenchObserver.RequirePaused(token);
            retainedAcknowledgement = EventWaitHandle.OpenExisting(@"Local\FanControl.GigabyteWaterforce.X2.Bench." + token.ToString("D"));
            var container = new Container(); plugin.Load(container);
            Assert.Equal(2, container.FanSensors.Count);
            Assert.Empty(container.ControlSensors); Assert.Empty(container.TempSensors);
            Assert.Equal(0, fake.ConnectCount); Assert.False(fake.Updated.Task.IsCompleted);
            Assert.Throws<IOException>(() => X2BenchObserver.RequirePaused(Guid.NewGuid()));
            Assert.Throws<IOException>(() => X2BenchObserver.Publish(token));
        }
        finally { plugin.Close(); }
        plugin.Close();
        Assert.Equal(1, fake.DisposeCount);
        Assert.Throws<IOException>(() => X2BenchObserver.RequirePaused(token));
        retainedAcknowledgement?.Dispose();
    }

    [Fact]
    public async Task LegacyWorkerIgnoresX2BenchRequest()
    {
        var fake = new FakeDevice(WaterforceGeneration.X);
        var token = Guid.NewGuid();
        var plugin = new GigabyteWaterforcePlugin(null, () => fake, benchToken: token);
        try
        {
            plugin.Initialize(); await fake.Updated.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Throws<IOException>(() => X2BenchObserver.RequirePaused(token));
            var container = new Container(); plugin.Load(container);
            Assert.Equal(2, container.ControlSensors.Count);
        }
        finally { plugin.Close(); }
    }

    [Theory]
    [InlineData("")] [InlineData("garbage")] [InlineData("00000000-0000-0000-0000-000000000000")]
    public void InvalidBenchTokenIsRejected(string token) => Assert.Throws<ArgumentException>(() => X2BenchObserver.ParseToken(token));

    private static FakeTransport ReadyTransport()
    {
        var fake = new FakeTransport();
        foreach (string file in new[] { "firmware.hex", "model.hex", "quantity.hex", "modes.hex", "fan-curve.hex", "pump-curve.hex", "rpm.hex" })
            fake.Replies.Enqueue(Fixture.Read(file));
        return fake;
    }
    [Fact]
    public void ReconnectDiscardsOldConnectionAndTelemetryAndRequeriesFirmware()
    {
        var first = ReadyTransport(); var second = ReadyTransport();
        var transports = new Queue<FakeTransport>(new[] { first, second });
        var clock = new ManualClock();
        using var device = new WaterforceX2Device(() => new X2Session(transports.Dequeue()), clock);
        Assert.True(device.Connect()); Assert.True(device.Update()); Assert.Equal(2974, device.PumpRpm);
        Assert.False(device.Update()); // No reply available: simulated timeout.
        Assert.Null(device.PumpRpm);
        device.Disconnect(); Assert.True(first.Disposed); Assert.Null(device.Configuration);
        Assert.True(device.Connect()); Assert.True(device.Update()); Assert.Equal(1108, device.FanRpm);
        Assert.Equal(0xD6, second.Writes.First()[1]);
        Assert.DoesNotContain(first.Writes.Concat(second.Writes), w => w[1] is 0xE0 or 0xE5 or 0xE6 or 0xB6);
    }
    [Fact]
    public void StaleSamplesBecomeNullAndUnknownFirmwareStaysReadOnly()
    {
        var fake = ReadyTransport(); var clock = new ManualClock();
        using var device = new WaterforceX2Device(() => new X2Session(fake), clock);
        Assert.True(device.Connect()); Assert.True(device.Update());
        clock.Advance(TimeSpan.FromSeconds(4)); Assert.Null(device.FanRpm); Assert.Null(device.PumpRpm);
        device.Dispose(); Assert.False(device.Connect());
    }

    [Fact]
    public void WallClockCorrectionCannotKeepAnOldRpmSampleFresh()
    {
        var fake = ReadyTransport(); var clock = new ManualClock();
        using var device = new WaterforceX2Device(() => new X2Session(fake), clock);
        Assert.True(device.Connect()); Assert.True(device.Update());
        clock.Advance(TimeSpan.FromSeconds(4));
        clock.AdjustUtcOffset(TimeSpan.FromHours(-1));
        Assert.Null(device.FanRpm); Assert.Null(device.PumpRpm);
    }
    [Fact]
    public void FailedInitializationDisposesTransport()
    {
        var fake = new FakeTransport();
        using var device = new WaterforceX2Device(() => new X2Session(fake), new ManualClock());
        Assert.False(device.Connect()); Assert.True(fake.Disposed);
        Assert.Null(device.Configuration); Assert.Null(device.FanRpm); Assert.NotNull(device.LastError);
    }
    [Theory]
    [InlineData(WaterforceGeneration.X, 1, 2)]
    [InlineData(WaterforceGeneration.X2, 0, 0)]
    public void RegistersOnlyGenuineGenerationCapabilities(WaterforceGeneration generation, int temperatures, int controls)
    {
        var fake = new FakeDevice(generation);
        var plugin = new GigabyteWaterforcePlugin(null, () => fake);
        plugin.Initialize(); var container = new Container(); plugin.Load(container);
        Assert.Equal(temperatures, container.TempSensors.Count); Assert.Equal(controls, container.ControlSensors.Count);
        Assert.Equal(2, container.FanSensors.Count);
        Assert.Contains(container.FanSensors, s => s.Id == "GigabyteWaterforce/FanRpm");
        plugin.Close(); Assert.Equal(1, fake.DisposeCount);
    }
    [Fact]
    public async Task RepeatedPluginLifecycleDoesNotReuseDisposedDeviceOrBlockUpdate()
    {
        var devices = new List<FakeDevice>();
        var plugin = new GigabyteWaterforcePlugin(null, () => { var d = new FakeDevice(WaterforceGeneration.X2); devices.Add(d); return d; },
            (_, token) => Task.Delay(1, token));
        for (int i = 0; i < 2; i++)
        {
            plugin.Initialize();
            await devices[i].Updated.Task.WaitAsync(TimeSpan.FromSeconds(2));
            plugin.Update(); plugin.Close(); plugin.Close();
        }
        Assert.Equal(2, devices.Count); Assert.All(devices, d => Assert.Equal(1, d.DisposeCount));
    }
    [Fact]
    public async Task PluginRetriesAfterReadFailure()
    {
        var fake = new FakeDevice(WaterforceGeneration.X2) { FailFirstUpdate = true };
        var plugin = new GigabyteWaterforcePlugin(null, () => fake, (_, token) => Task.Delay(1, token));
        try
        {
            plugin.Initialize();
            await fake.Updated.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(fake.ConnectCount >= 2); Assert.True(fake.DisconnectCount >= 1);
        }
        finally { plugin.Close(); }
    }
    private sealed class Container : IPluginSensorsContainer
    {
        public List<IPluginControlSensor> ControlSensors { get; } = new();
        public List<IPluginSensor> FanSensors { get; } = new();
        public List<IPluginSensor> TempSensors { get; } = new();
    }
    private sealed class FakeDevice(WaterforceGeneration generation) : IWaterforceDevice
    {
        public WaterforceGeneration Generation => generation;
        public string DisplayName => "Fake";
        public string? LastError => null;
        public float? LiquidTemperature => null;
        public int? FanRpm => 1100;
        public int? PumpRpm => 2900;
        public float? FanDuty => null;
        public bool FailFirstUpdate;
        public int DisposeCount, ConnectCount, DisconnectCount;
        public readonly TaskCompletionSource Updated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Connect() { ConnectCount++; return true; }
        public bool Update()
        {
            if (FailFirstUpdate) { FailFirstUpdate = false; return false; }
            Updated.TrySetResult(); return true;
        }
        public void Disconnect() => DisconnectCount++;
        public void SetFanDuty(float value) => throw new InvalidOperationException("Test must never set fan.");
        public void SetPumpDuty(float value) => throw new InvalidOperationException("Test must never set pump.");
        public void ResetFan() { }
        public void ResetPump() { }
        public void Dispose() => DisposeCount++;
    }
}
