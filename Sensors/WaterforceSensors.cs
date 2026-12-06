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
