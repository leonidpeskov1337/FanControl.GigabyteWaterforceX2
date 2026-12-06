using FanControl.Plugins;
using FanControl.GigabyteWaterforce.Sensors;
using FanControl.GigabyteWaterforce.Protocol;
using HidSharp;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Setup;

namespace FanControl.GigabyteWaterforce;

public class GigabyteWaterforcePlugin : IPlugin2
{
    public string Name => "GigabyteWaterforce";
    public string? ControlContract => _device is WaterforceX2Device { TargetRpmControlsEnabled: true } ? X2ProfileSetup.RequiredControlContract : null;
    // Cached support snapshot for the attended host-interface harness; these getters never perform HID I/O.
    public bool WorkerRunning => _worker is { IsCompleted: false };
    public X2DiagnosticSnapshot? X2Diagnostics => _device is WaterforceX2Device x2 ? new(
        x2.ExperimentalControlsEnabled, x2.ControlsReady, x2.ControlsFaulted, x2.LastError, x2.Configuration,
        x2.FanRpm, x2.PumpRpm, x2.RequestedFanPercent, x2.RequestedPumpPercent, x2.ObservedFanMode, x2.ObservedPumpMode) : null;
    private readonly IPluginLogger? _logger;
    private IWaterforceDevice? _device;
    private CancellationTokenSource? _stop;
    private Task? _worker;
    private readonly Func<IWaterforceDevice?> _find;
    private readonly Func<int, CancellationToken, Task> _delay;
    private readonly Guid? _benchToken;
    private EventWaitHandle? _benchAcknowledgement;

    public GigabyteWaterforcePlugin() : this(null, FindDevice, benchToken: X2BenchObserver.RequestedToken()) { }
    public GigabyteWaterforcePlugin(IPluginLogger logger) : this(logger, FindDevice, benchToken: X2BenchObserver.RequestedToken()) { }
    internal GigabyteWaterforcePlugin(IPluginLogger? logger, Func<IWaterforceDevice?> find,
        Func<int, CancellationToken, Task>? delay = null, Guid? benchToken = null)
    { _logger = logger; _find = find; _delay = delay ?? ((ms, token) => Task.Delay(ms, token)); _benchToken = benchToken; }

    private static IWaterforceDevice? FindDevice()
    {
        var devices = DeviceList.Local.GetHidDevices()
            .Select(d => WaterforceX2Protocol.Identify(d.VendorID, d.ProductID))
            .Where(g => g.HasValue).ToArray();
        if (devices.Length == 0) return null;
        if (devices.Length > 1) throw new NotSupportedException("Multiple supported coolers are not supported.");
        if (devices[0] != WaterforceGeneration.X2) return new GigabyteWaterforceDevice();
        string optionsPath = Path.ChangeExtension(typeof(GigabyteWaterforcePlugin).Assembly.Location, ".json");
        var options = X2ControlOptions.ReadOrDisabled(optionsPath, out string? warning);
        return new WaterforceX2Device(options, warning);
    }

    public void Initialize()
    {
        Close();
        if (_worker is not null) return; // A previous worker still owns its connection; never create a second owner.
        try
        {
            _device = _find();
            if (_device is null) return;
            if (_device.Generation == WaterforceGeneration.X2 && _benchToken.HasValue)
            {
                _benchAcknowledgement = X2BenchObserver.Publish(_benchToken.Value);
                _logger?.Log("GigabyteWaterforce: attended bench observer active; X II HID connection is paused. Restart normally to resume RPM monitoring.");
                return;
            }
            if (_device is WaterforceX2Device x2Device)
            {
                if (x2Device.ControlConfigurationWarning is not null) _logger?.Log("GigabyteWaterforce: " + x2Device.ControlConfigurationWarning);
                x2Device.ControlTrace += message => _logger?.Log("GigabyteWaterforce X II: " + message);
                if (X2AutomaticSetup.ScheduleIfRequired(x2Device.ControlOptions, message => _logger?.Log("GigabyteWaterforce: " + message))) return;
                _logger?.Log(x2Device.ExperimentalControlsEnabled
                    ? x2Device.TargetRpmControlsEnabled ? "GigabyteWaterforce: V2 RPM targets and CPU watchdog enabled for verified ICE2.0. Fan restart65C; thermal Turbo85C. No host E0/B6." : "GigabyteWaterforce: experimental X II controls opted in, restricted to the reviewed ICE2.0 profile. Fan entry1500 and staged curve updates; pump Balanced/Turbo only. No host E0."
                    : "GigabyteWaterforce: X II monitoring only; experimental controls are not opted in. No host E0.");
            }
            _stop = new CancellationTokenSource();
            var device = _device; var cancellation = _stop.Token;
            _worker = Task.Run(() => Poll(device, cancellation));
        }
        catch (Exception ex) { _logger?.Log("GigabyteWaterforce discovery: " + ex.Message); }
    }
    public void Load(IPluginSensorsContainer container)
    {
        if (_device is null) return;
        container.FanSensors.Add(new FanSpeedSensor(_device));
        container.FanSensors.Add(new PumpSpeedSensor(_device));
        if (_device.Generation == WaterforceGeneration.X)
        {
            container.TempSensors.Add(new LiquidTemperatureSensor(_device));
            container.ControlSensors.Add(new FanControlSensor(_device));
            container.ControlSensors.Add(new PumpControlSensor(_device));
        }
        else if (_device is WaterforceX2Device x2 && x2.ExperimentalControlsEnabled)
        {
            container.ControlSensors.Add(new X2FanTargetSensor(x2));
            container.ControlSensors.Add(new X2PumpPresetSensor(x2));
        }
    }
    private async Task Poll(IWaterforceDevice device, CancellationToken cancellation)
    {
        bool connected = false;
        string? lastError = null;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                if (!connected) connected = device is WaterforceX2Device x2 ? x2.Connect(cancellation) : device.Connect();
                if (connected && !(device is WaterforceX2Device x2Device ? x2Device.Update(cancellation) : device.Update())) { device.Disconnect(); connected = false; }
                string? error = device.LastError;
                if (error is not null && error != lastError) _logger?.Log("GigabyteWaterforce: " + error);
                lastError = error;
                await _delay(connected ? 1000 : 3000, cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { _logger?.Log("GigabyteWaterforce worker stopped: " + ex.Message); }
        finally { device.Dispose(); }
    }
    public void Update() { } // Cached sensor access; I/O belongs exclusively to the worker.
    public void Close()
    {
        _stop?.Cancel();
        try
        {
            // Allow bounded restoration of both channels and readback after an in-flight HID operation.
            if (_worker is not null && !_worker.Wait(TimeSpan.FromSeconds(_device is WaterforceX2Device { TargetRpmControlsEnabled: true } ? 10 : 6)))
            {
                _logger?.Log("GigabyteWaterforce shutdown is still waiting for bounded HID I/O; no replacement worker will start.");
                return;
            }
        }
        catch (AggregateException ex) { _logger?.Log("GigabyteWaterforce shutdown: " + ex.GetBaseException().Message); }
        if (_worker is null) _device?.Dispose();
        _benchAcknowledgement?.Reset();
        _benchAcknowledgement?.Dispose(); _benchAcknowledgement = null;
        _stop?.Dispose(); _stop = null; _worker = null; _device = null;
    }
}
