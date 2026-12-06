using FanControl.GigabyteWaterforce.Transport;
using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce.Tests;

// Test project never constructs HidReportTransport, enumerates USB or opens a physical device.
internal sealed class FakeTransport : IReportTransport
{
    public int InputLength { get; set; } = 256;
    public int OutputLength { get; set; } = 6144;
    public List<byte[]> Writes { get; } = new();
    public Queue<byte[]> Replies { get; } = new();
    public Action<byte[]>? OnWrite { get; set; }
    public Action? OnDrain { get; set; }
    public Action? OnRead { get; set; }
    public bool FailWrite { get; set; }
    public bool Disposed { get; private set; }
    public void DrainInput() => OnDrain?.Invoke();
    public void Write(byte[] report)
    {
        if (FailWrite) throw new IOException("Simulated USB disconnect");
        Writes.Add(report.ToArray()); OnWrite?.Invoke(report);
    }
    public byte[] Read(int timeoutMilliseconds)
    {
        OnRead?.Invoke();
        return Replies.Count > 0 ? Replies.Dequeue() : throw new TimeoutException("Simulated timeout");
    }
    public void Dispose() => Disposed = true;
    public static byte[] Reply(byte command, params byte[] body)
    {
        var report = new byte[256]; report[0] = 0x99; report[1] = command;
        body.CopyTo(report, 2); return report;
    }
}
internal sealed class ManualClock : TimeProvider
{
    private long _ticks;
    private TimeSpan _utcOffset;
    private readonly DateTimeOffset _start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ticks;
    public override DateTimeOffset GetUtcNow() => _start.AddTicks(_ticks).Add(_utcOffset);
    public void AdjustUtcOffset(TimeSpan offset) => _utcOffset += offset;
    public void Advance(TimeSpan amount) => _ticks += amount.Ticks;
}
internal static class Fixture
{
    public static X2Configuration Configuration => new(new(new(2, 0), 1, 2), CoolingMode.Quiet, CoolingMode.Balanced,
        new[] { new CurvePoint(0, 1000), new CurvePoint(30, 1000), new CurvePoint(50, 1500), new CurvePoint(80, 2500) },
        new[] { new CurvePoint(0, 2800), new CurvePoint(30, 2800), new CurvePoint(50, 2800), new CurvePoint(80, 2800) });
    public static byte[] Read(string name) => Convert.FromHexString(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)).Trim());
}
