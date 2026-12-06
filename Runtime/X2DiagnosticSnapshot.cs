using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;

namespace FanControl.GigabyteWaterforce.Runtime;

public sealed record X2DiagnosticSnapshot(bool ControlsOptedIn, bool ControlsReady, bool ControlsFaulted, string? Error,
    X2Configuration? OriginalConfiguration, int? FanRpm, int? PumpRpm, float? FanRequestPercent, float? PumpRequestPercent,
    CoolingMode? ObservedFanMode, CoolingMode? ObservedPumpMode);
