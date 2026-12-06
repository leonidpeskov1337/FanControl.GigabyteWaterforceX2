using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce.Telemetry;

/// <summary>Offline-tested publication policy. No plugin or diagnostic creates a physical E0 sink.</summary>
public sealed class HostTelemetrySchedule
{
    private readonly Action<byte[]> _sink;
    private readonly TimeProvider _clock;
    private long? _lastSend;
    private readonly object _gate = new();
    public HostTelemetrySchedule(Action<byte[]> sink, TimeProvider? clock = null)
    { _sink = sink; _clock = clock ?? TimeProvider.System; }
    public bool TryPublish(FirmwareVersion firmware, CpuSnapshot? cpu, bool amd, byte threads, byte cores)
    {
        lock (_gate)
        {
        // Validate even when rate limited: missing/stale input is always a fault, never silently cached.
        var report = HostTelemetry.Serialize(firmware, cpu?.Temperature, _clock.GetUtcNow(), amd, threads, cores,
            cpu?.ClockMhz ?? 0, cpu?.Utilization ?? 0, cpu?.PowerWatts ?? 0);
        if (_lastSend.HasValue && _clock.GetElapsedTime(_lastSend.Value) < TimeSpan.FromMilliseconds(1500)) return false;
        _sink(report); _lastSend = _clock.GetTimestamp(); return true;
        }
    }
}
