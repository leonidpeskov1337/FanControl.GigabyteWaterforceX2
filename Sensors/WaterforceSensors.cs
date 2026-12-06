using FanControl.Plugins;

namespace FanControl.GigabyteWaterforce.Sensors;

// Software requests, not measured PWM. Physical RPM remains a separate paired sensor.
public sealed class X2FanTargetSensor(WaterforceX2Device device) : IPluginControlSensor2
{
    public string Id => "GigabyteWaterforce/X2FanTarget";
    public string Name => "Radiator Fan Target - " + device.DisplayName;
    // FanControl V287 stores this identifier verbatim; speed sensors receive the plugin-name prefix.
    public string? PairedFanSensorId => "GigabyteWaterforce/GigabyteWaterforce/FanRpm";
    public float? Value { get; private set; }
    public void Update() => Value = device.RequestedFanPercent;
    public void Set(float value) => device.SetFanDuty(value);
    public void Reset() => device.ResetFan();
}

public sealed class X2PumpPresetSensor(WaterforceX2Device device) : IPluginControlSensor2
{
    public string Id => "GigabyteWaterforce/X2PumpPreset";
    public string Name => (device.TargetRpmControlsEnabled?"Pump RPM Target (2500-3000) - ":"Pump Preset (0 Balanced / 100 Turbo) - ") + device.DisplayName;
    public string? PairedFanSensorId => "GigabyteWaterforce/GigabyteWaterforce/PumpRpm";
    public float? Value { get; private set; }
    public void Update() => Value = device.RequestedPumpPercent;
    public void Set(float value) => device.SetPumpDuty(value);
    public void Reset() => device.ResetPump();
}

// Control sensor: maps FanControl's 0–100 % input to fan RPM via sub=0xE6.
// PairedFanSensorId links this to the FanSpeedSensor so FanControl shows RPM next to the slider.
public class FanControlSensor : IPluginControlSensor2
{
    private readonly IWaterforceDevice _device;

    public string  Id                => "GigabyteWaterforce/FanControl";
    public string  Name              => "Fan Control - " + _device.DisplayName;
    public float?  Value             { get; private set; }
    public string? PairedFanSensorId => "GigabyteWaterforce/FanRpm";

    public FanControlSensor(IWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.FanDuty;
    public void Set(float value) => _device.SetFanDuty(value);
    public void Reset()          => _device.ResetFan();
}

// First-generation two-mode selector. Value is the last request, not measured PWM duty.
public class PumpControlSensor : IPluginControlSensor2
{
    private readonly IWaterforceDevice _device;
    private float? _lastSetValue;

    public string  Id                => "GigabyteWaterforce/PumpControl";
    public string  Name              => "Pump Modes - " + _device.DisplayName;
    public float?  Value             { get; private set; }
    public string? PairedFanSensorId => "GigabyteWaterforce/PumpRpm";

    public PumpControlSensor(IWaterforceDevice device) => _device = device;

    public void Update() => Value = _lastSetValue;
    public void Set(float value) { _device.SetPumpDuty(value); _lastSetValue = value; }
    public void Reset()          { _lastSetValue = null;  _device.ResetPump(); }
}

public class LiquidTemperatureSensor : IPluginSensor
{
    private readonly IWaterforceDevice _device;

    public string Id   => "GigabyteWaterforce/LiquidTemp";
    public string Name => "Liquid Temp - " + _device.DisplayName;
    public float? Value { get; private set; }

    public LiquidTemperatureSensor(IWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.LiquidTemperature;
}

public class FanSpeedSensor : IPluginSensor
{
    private readonly IWaterforceDevice _device;

    public string Id   => "GigabyteWaterforce/FanRpm";
    public string Name => "Fan Speed - " + _device.DisplayName;
    public float? Value { get; private set; }

    public FanSpeedSensor(IWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.FanRpm;
}

public class PumpSpeedSensor : IPluginSensor
{
    private readonly IWaterforceDevice _device;

    public string Id   => "GigabyteWaterforce/PumpRpm";
    public string Name => "Pump Speed - " + _device.DisplayName;
    public float? Value { get; private set; }

    public PumpSpeedSensor(IWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.PumpRpm;
}
