using HidSharp;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Telemetry;

namespace FanControl.GigabyteWaterforce;

/// <summary>X II monitoring with explicitly opted-in, worker-owned experimental controls.</summary>
public sealed class WaterforceX2Device : IWaterforceDevice
{
    private X2Session? _session;
    private sealed record Reading(X2Rpm Rpm, long Timestamp);
    private Reading? _reading;
    private X2Configuration? _configuration;
    private bool _disposed;
    private readonly Func<X2Session>? _sessionFactory;
    private readonly TimeProvider _clock;
    private readonly X2ControlOptions _controlOptions;
    private readonly Action? _controlConflictCheck;
    private IX2Controls? _controls;
    private readonly Func<CancellationToken, CpuSnapshot>? _readCpu;
    private FanControlIpcReader? _resolvedCpu;
    private CpuSnapshot ReadHostCpu(CancellationToken token)
    {
        if (_readCpu is not null) return _readCpu(token);
        if (_resolvedCpu is null)
        {
            string directory = _controlOptions.HostDirectory ?? AppContext.BaseDirectory;
            string id = _controlOptions.CpuSensorId ?? "auto";
            if (id == "auto") id = CpuSourceSelection.Select(new FanControlIpcReader(directory, "/amdcpu/0/temperature/2").ReadSensors(token));
            _resolvedCpu = new FanControlIpcReader(directory, id);
        }
        return _resolvedCpu.Read(token);
    }
    private volatile bool _controlFaulted;
    private const int MaxTimeoutsInARow = 5;
    private int _timeoutsInARow;
    private string? _controlFaultError;
    public WaterforceX2Device() : this(null, TimeProvider.System) { }
    internal WaterforceX2Device(X2ControlOptions options, string? warning) : this(null, TimeProvider.System, options)
    { ControlConfigurationWarning = warning; }
    internal WaterforceX2Device(Func<X2Session>? sessionFactory, TimeProvider clock, X2ControlOptions? options = null, Action? controlConflictCheck = null, Func<CancellationToken, CpuSnapshot>? readCpu = null)
    { _sessionFactory = sessionFactory; _clock = clock; _controlOptions = options ?? new(); _controlConflictCheck = controlConflictCheck; _readCpu = readCpu; }
    public bool ExperimentalControlsEnabled => _controlOptions.EnableExperimentalX2Controls;
    public bool TargetRpmControlsEnabled => _controlOptions.UseTargetRpm;
    internal X2ControlOptions ControlOptions => _controlOptions;
    public string? ControlConfigurationWarning { get; }
    public event Action<string>? ControlTrace;
    public float? RequestedFanPercent => Volatile.Read(ref _controls)?.FanRequestPercent;
    public float? RequestedPumpPercent => Volatile.Read(ref _controls)?.PumpRequestPercent;
    public bool ControlsReady => Volatile.Read(ref _controls) is { Faulted: false };
    public bool ControlsFaulted => _controlFaulted;
    public CoolingMode? ObservedFanMode => Volatile.Read(ref _controls)?.ObservedFanMode ?? Configuration?.FanMode;
    public CoolingMode? ObservedPumpMode => Volatile.Read(ref _controls)?.ObservedPumpMode ?? Configuration?.PumpMode;
    public WaterforceGeneration Generation => WaterforceGeneration.X2;
    public string DisplayName => Volatile.Read(ref _configuration)?.Identity.Model ?? "AORUS WATERFORCE X II";
    public string? LastError { get; private set; }
    public X2Configuration? Configuration => Volatile.Read(ref _configuration);
    private Reading? Fresh
    {
        get
        {
            var value = Volatile.Read(ref _reading);
            return value is not null && _clock.GetElapsedTime(value.Timestamp) <= TimeSpan.FromSeconds(3) ? value : null;
        }
    }
    public int? FanRpm => Fresh?.Rpm.Fan;
    public int? PumpRpm => Fresh?.Rpm.Pump;
    public float? LiquidTemperature => null;
    public float? FanDuty => null; // Status bytes 8..11 are unknown on X II.

    public bool Connect()
        => Connect(CancellationToken.None);
    public bool Connect(CancellationToken cancellation)
    {
        if (_disposed) return false;
        Disconnect();
        try
        {
            if (_sessionFactory is not null) _session = _sessionFactory();
            else
            {
                var devices = DeviceList.Local.GetHidDevices(0x0414, 0x7A5E).ToArray();
                if (devices.Length != 1) throw new IOException($"Expected one X II HID interface, found {devices.Length}.");
                var transport = new HidReportTransport(devices[0]);
                try { _session = new X2Session(transport, allowRuntimeCooling: ExperimentalControlsEnabled && !TargetRpmControlsEnabled, allowTargetRpmControls: ExperimentalControlsEnabled && TargetRpmControlsEnabled); }
                catch { transport.Dispose(); throw; }
            }
            var configuration = _session.ReadConfiguration(cancellation);
            if (ExperimentalControlsEnabled && TargetRpmControlsEnabled && configuration.Identity.Firmware == new FirmwareVersion(2, 0) && configuration.Identity.ModelCode == 1 && configuration.Identity.FanQuantity == 2 && (_controlFaulted || configuration.FanMode == CoolingMode.ZeroRpm))
            {
                (_controlConflictCheck ?? KnownControllerGuard.EnsureAbsent)();
                _session.WriteCoolingBatch(new(2, 0), WaterforceX2Protocol.SetTargetMode(new(2, 0), CoolingChannel.Fan, CoolingMode.Turbo),
                    WaterforceX2Protocol.SetTargetMode(new(2, 0), CoolingChannel.Pump, CoolingMode.Turbo));
                configuration = _session.ReadConfiguration(cancellation);
                ControlTrace?.Invoke("Recovered a stopped/faulted connection to native Turbo before CPU watchdog initialization.");
            }
            Volatile.Write(ref _configuration, configuration);
            if (ExperimentalControlsEnabled && !_controlFaulted)
            {
                try
                {
                    if (TargetRpmControlsEnabled)
                    {
                        // Only the real HID path persists a baseline; injected test sessions never touch the machine.
                        var baseline = X2BaselineStore.Choose(configuration, _sessionFactory is null ? X2BaselineStore.DefaultPath : null, message => ControlTrace?.Invoke(message));
                        Volatile.Write(ref _controls, new X2TargetCoordinator(_session, configuration, ReadHostCpu, _clock,
                            _controlConflictCheck, message => ControlTrace?.Invoke(message), baseline, _controlOptions.FanScale, _controlOptions.PumpScale));
                        if (_controlOptions.FanScale != 1.0 || _controlOptions.PumpScale != 1.0)
                            ControlTrace?.Invoke($"Calibration active: FanScale {_controlOptions.FanScale}, PumpScale {_controlOptions.PumpScale}.");
                    }
                    else Volatile.Write(ref _controls, new X2ControlCoordinator(_session, configuration, _clock,
                        _controlConflictCheck, message => ControlTrace?.Invoke(message)));
                }
                catch (Exception ex)
                {
                    _controlFaulted = true;
                    _controlFaultError = "X II controls disabled for this connection: " + ex.Message;
                }
            }
            LastError = _controlFaultError;
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; Disconnect(); return false; }
    }
    public bool Update() => Update(CancellationToken.None);
    public bool Update(CancellationToken cancellation)
    {
        if (_session is null) return false;
        try
        {
            var rpm = WaterforceX2Protocol.ParseRpm(_session.Query(0xDA, cancellation: cancellation));
            _timeoutsInARow = 0;
            Volatile.Write(ref _reading, new(rpm, _clock.GetTimestamp()));
            var controls = Volatile.Read(ref _controls);
            controls?.Tick(rpm, cancellation);
            if (controls?.Faulted is true) { _controlFaulted = true; _controlFaultError = controls.Error; }
            else if (_controlFaulted && controls is { Error: null }) { _controlFaulted = false; _controlFaultError = null; } // the governor recovered from a transient fault
            LastError = _controlFaultError ?? controls?.Error ?? (rpm.Pump == 0 ? "Pump reported zero RPM; check cooling immediately." : null);
            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        // A missed reply keeps the session, so the governor can release to Turbo and recover. A cooler that stays silent is reconnected below.
        catch (TimeoutException ex) when (Volatile.Read(ref _controls) is X2TargetCoordinator && ++_timeoutsInARow < MaxTimeoutsInARow)
        {
            var governor = (X2TargetCoordinator)Volatile.Read(ref _controls)!;
            governor.FailTransient("Cooler did not answer: " + ex.Message);
            _controlFaulted = true; _controlFaultError = governor.Error;
            LastError = _controlFaultError; Volatile.Write(ref _reading, null); return true;
        }
        catch (Exception ex)
        {
            var controls = Volatile.Read(ref _controls);
            if (controls is not null)
            {
                controls.Fail(ex.Message); _controlFaulted = true;
                _controlFaultError = _timeoutsInARow >= MaxTimeoutsInARow ? "The cooler stopped answering; control stays off until FanControl restarts." : controls.Error;
            }
            LastError = _controlFaultError ?? ex.Message; Volatile.Write(ref _reading, null); return false;
        }
    }
    public void Disconnect()
    {
        var controls = Interlocked.Exchange(ref _controls, null);
        controls?.Dispose();
        if (controls?.Error is not null) { _controlFaulted = true; _controlFaultError = controls.Error; LastError = controls.Error; }
        try { _session?.Dispose(); }
        catch (Exception ex) { LastError = "Disconnect: " + ex.Message; }
        _session = null;
        Volatile.Write(ref _reading, null); Volatile.Write(ref _configuration, null);
    }
    public void SetFanDuty(float value)
    {
        var controls = Volatile.Read(ref _controls);
        if (controls is null || !controls.RequestFan(value)) LastError = controls?.Error ?? _controlFaultError ?? "X II controls are not ready or not opted in.";
    }
    public void SetPumpDuty(float value)
    {
        var controls = Volatile.Read(ref _controls);
        if (controls is null || !controls.RequestPump(value)) LastError = controls?.Error ?? _controlFaultError ?? "X II controls are not ready or not opted in.";
    }
    public void ResetFan() => Volatile.Read(ref _controls)?.RequestReset(CoolingChannel.Fan);
    public void ResetPump() => Volatile.Read(ref _controls)?.RequestReset(CoolingChannel.Pump);
    public void Dispose() { if (_disposed) return; _disposed = true; Disconnect(); }
}
