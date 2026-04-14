using FanControl.Plugins;
using FanControl.GigabyteWaterforce.Sensors;

namespace FanControl.GigabyteWaterforce;

public class GigabyteWaterforcePlugin : IPlugin2
{
    public string Name => "GigabyteWaterforce";

    private readonly GigabyteWaterforceDevice _device = new();
    private bool _connected;

    public void Initialize()
    {
        _connected = _device.Connect();
    }

    public void Load(IPluginSensorsContainer container)
    {
        if (!_connected) return;

        container.TempSensors.Add(new LiquidTemperatureSensor(_device));
        container.FanSensors.Add(new FanSpeedSensor(_device));
        container.FanSensors.Add(new PumpSpeedSensor(_device));
        container.ControlSensors.Add(new FanControlSensor(_device));
        container.ControlSensors.Add(new PumpControlSensor(_device));
    }

    public void Update()
    {
        if (!_connected) return;
        // Do not disconnect on transient read failures (e.g. write-then-read race,
        // USB hiccup). Only Connect() sets _connected; it stays true until Close().
        _device.Update();
    }

    public void Close()
    {
        _device.Dispose();
    }
}
