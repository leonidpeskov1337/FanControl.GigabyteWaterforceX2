using FanControl.Plugins;

namespace FanControl.GigabyteWaterforce.Sensors;

// Control sensor: maps FanControl's 0–100 % input to fan RPM via sub=0xE6.
// PairedFanSensorId links this to the FanSpeedSensor so FanControl shows RPM next to the slider.
public class FanControlSensor : IPluginControlSensor2
{
    private readonly GigabyteWaterforceDevice _device;

    public string  Id                => "GigabyteWaterforce/FanControl";
    public string  Name              => "Fan Control - AORUS Waterforce X360";
    public float?  Value             { get; private set; }
    public string? PairedFanSensorId => "GigabyteWaterforce/FanRpm";

    public FanControlSensor(GigabyteWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.FanDuty;
    public void Set(float value) => _device.SetFanDuty(value);
    public void Reset()          => _device.ResetFan();
}

// Control sensor: maps FanControl's 0–100 % input to pump RPM via sub=0xE6.
// Controllable range: 2100–2430 RPM (below 2100 the device reverts to auto).
// Value tracks the last commanded %, not the firmware's fixed 75% duty readback.
public class PumpControlSensor : IPluginControlSensor2
{
    private readonly GigabyteWaterforceDevice _device;
    private float? _lastSetValue;

    public string  Id                => "GigabyteWaterforce/PumpControl";
    public string  Name              => "Pump Control - AORUS Waterforce X360";
    public float?  Value             { get; private set; }
    public string? PairedFanSensorId => "GigabyteWaterforce/PumpRpm";

    public PumpControlSensor(GigabyteWaterforceDevice device) => _device = device;

    public void Update() => Value = _lastSetValue;
    public void Set(float value) { _lastSetValue = value; _device.SetPumpDuty(value); }
    public void Reset()          { _lastSetValue = null;  _device.ResetPump(); }
}

public class LiquidTemperatureSensor : IPluginSensor
{
    private readonly GigabyteWaterforceDevice _device;

    public string Id   => "GigabyteWaterforce/LiquidTemp";
    public string Name => "Liquid Temp - AORUS Waterforce X360";
    public float? Value { get; private set; }

    public LiquidTemperatureSensor(GigabyteWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.LiquidTemperature;
}

public class FanSpeedSensor : IPluginSensor
{
    private readonly GigabyteWaterforceDevice _device;

    public string Id   => "GigabyteWaterforce/FanRpm";
    public string Name => "Fan Speed - AORUS Waterforce X360";
    public float? Value { get; private set; }

    public FanSpeedSensor(GigabyteWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.FanRpm;
}

public class PumpSpeedSensor : IPluginSensor
{
    private readonly GigabyteWaterforceDevice _device;

    public string Id   => "GigabyteWaterforce/PumpRpm";
    public string Name => "Pump Speed - AORUS Waterforce X360";
    public float? Value { get; private set; }

    public PumpSpeedSensor(GigabyteWaterforceDevice device) => _device = device;

    public void Update() => Value = _device.PumpRpm;
}
