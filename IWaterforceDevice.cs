using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce;

public interface IWaterforceDevice : IDisposable
{
    WaterforceGeneration Generation { get; }
    string DisplayName { get; }
    string? LastError { get; }
    float? LiquidTemperature { get; }
    int? FanRpm { get; }
    int? PumpRpm { get; }
    float? FanDuty { get; }
    bool Connect();
    bool Update();
    void Disconnect();
    void SetFanDuty(float value);
    void SetPumpDuty(float value);
    void ResetFan();
    void ResetPump();
}
