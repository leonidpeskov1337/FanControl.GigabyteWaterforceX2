using FanControl.GigabyteWaterforce.Protocol;
namespace FanControl.GigabyteWaterforce.Runtime;
internal interface IX2Controls : IDisposable
{
    bool Faulted { get; }
    string? Error { get; }
    float? FanRequestPercent { get; }
    float? PumpRequestPercent { get; }
    CoolingMode? ObservedFanMode { get; }
    CoolingMode? ObservedPumpMode { get; }
    bool RequestFan(float percent);
    bool RequestPump(float percent);
    bool RequestReset(CoolingChannel channel);
    void Tick(X2Rpm rpm, CancellationToken cancellation = default);
    void Fail(string reason);
}
