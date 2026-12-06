using FanControl.GigabyteWaterforce.Telemetry;

internal static class CpuStartupReadiness
{
    // Used only by read-only cpu-check before opening HID. Active tests never retry missing CPU data.
    public static CpuSnapshot Read(Func<CancellationToken, CpuSnapshot> read, CancellationToken cancellation,
        int timeoutMs, Action<IOException> waiting, TimeProvider? clock = null, Action<CancellationToken>? wait = null)
    {
        if (timeoutMs is < 0 or > 30000) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
        cancellation.ThrowIfCancellationRequested();
        if (timeoutMs == 0) return read(cancellation);
        clock ??= TimeProvider.System;
        wait ??= token => { if (token.WaitHandle.WaitOne(250)) token.ThrowIfCancellationRequested(); };
        long start = clock.GetTimestamp();
        var budget = TimeSpan.FromMilliseconds(timeoutMs);
        while (clock.GetElapsedTime(start) < budget)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var sample = read(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (clock.GetElapsedTime(start) >= budget) throw new TimeoutException("CPU startup readiness budget expired.");
                return sample;
            }
            catch (IOException ex) { waiting(ex); }
            if (clock.GetElapsedTime(start) >= budget) break;
            wait(cancellation);
        }
        throw new TimeoutException("CPU did not become available within the startup readiness budget. No cooling writes permitted.");
    }
}
