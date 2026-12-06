using System.Diagnostics;
using HidSharp;
using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce.Transport;

public interface IReportTransport : IDisposable
{
    int InputLength { get; }
    int OutputLength { get; }
    void DrainInput();
    void Write(byte[] report);
    byte[] Read(int timeoutMilliseconds);
}

public sealed class HidReportTransport : IReportTransport
{
    private readonly HidStream _stream;
    public int InputLength { get; }
    public int OutputLength { get; }
    public string DevicePath { get; }

    public HidReportTransport(HidDevice device)
    {
        if (WaterforceX2Protocol.Identify(device.VendorID, device.ProductID) != WaterforceGeneration.X2)
            throw new NotSupportedException("Not an X II device.");
        InputLength = device.GetMaxInputReportLength(); OutputLength = device.GetMaxOutputReportLength();
        WaterforceX2Protocol.ValidateReportLengths(InputLength, OutputLength);
        var config = new OpenConfiguration(); config.SetOption(OpenOption.Exclusive, true);
        // HidSharp exclusive access coordinates HidSharp clients; it cannot exclude arbitrary vendor software.
        _stream = device.Open(config); _stream.WriteTimeout = 500;
        DevicePath = device.DevicePath;
    }
    public void Write(byte[] report)
    {
        if (report.Length != OutputLength) throw new ArgumentException("Incorrect output report length.");
        _stream.Write(report);
    }
    public byte[] Read(int timeoutMilliseconds)
    {
        _stream.ReadTimeout = Math.Clamp(timeoutMilliseconds, 1, 750);
        var data = new byte[InputLength];
        int count = _stream.Read(data, 0, data.Length);
        return data.AsSpan(0, count).ToArray();
    }
    public void DrainInput()
    {
        for (int i = 0; i < 8; i++)
        {
            try { Read(1); }
            catch (TimeoutException) { return; }
        }
        throw new IOException("Input did not drain; another HID client may be active.");
    }
    public void Dispose() => _stream.Dispose();
}

public sealed record X2Configuration(X2Identity Identity, CoolingMode FanMode, CoolingMode PumpMode,
    CurvePoint[] FanCurve, CurvePoint[] PumpCurve);

/// <summary>One lock owns all query/write transactions. Read-only unless explicitly constructed for an approved test.</summary>
public sealed class X2Session : IDisposable
{
    private readonly IReportTransport _transport;
    private readonly object _io = new();
    private readonly bool _allowRuntimeCooling;
    private readonly bool _allowPump2800Probe;
    private readonly int _pumpProbeTargetRpm;
    private readonly bool _allowTargetRpmControls;
    private bool _pumpProbeTouched, _pumpProbeRestorationAttempted;
    private bool _disposed;
    public event Action<string, byte[]>? Report;
    internal bool PumpProbeTouched { get { lock (_io) return _pumpProbeTouched; } }
    internal bool PumpProbeRestored { get { lock (_io) return _pumpProbeRestorationAttempted && !_pumpProbeTouched; } }

    public X2Session(IReportTransport transport, bool allowRuntimeCooling = false, bool allowPump2800Probe = false, bool allowPump3000Probe = false, bool allowPump2500Probe = false, bool allowTargetRpmControls = false)
    {
        WaterforceX2Protocol.ValidateReportLengths(transport.InputLength, transport.OutputLength);
        if ((allowRuntimeCooling ? 1 : 0) + (allowPump2800Probe ? 1 : 0) + (allowPump3000Probe ? 1 : 0) + (allowPump2500Probe ? 1 : 0) + (allowTargetRpmControls ? 1 : 0) > 1)
            throw new ArgumentException("Only one cooling capability can be selected.");
        _transport = transport; _allowRuntimeCooling = allowRuntimeCooling;
        _allowPump2800Probe = allowPump2800Probe || allowPump3000Probe || allowPump2500Probe;
        _pumpProbeTargetRpm = allowPump2500Probe ? 2500 : allowPump3000Probe ? 3000 : 2800;
        _allowTargetRpmControls = allowTargetRpmControls;
    }

    // Isolated bench capability; no production caller enables it. There is no arbitrary pump-write API.
    // Source: SignalRGB MR1258 Initialize/setPumpCurve, pinned in the protocol development notes.
    internal void EnterPump2800Probe(Action beforeCoolingWrite, CancellationToken cancellation)
        => EnterPumpTargetProbe(2800, beforeCoolingWrite, cancellation);
    internal void EnterPump3000Probe(Action beforeCoolingWrite, CancellationToken cancellation)
        => EnterPumpTargetProbe(3000, beforeCoolingWrite, cancellation);
    internal void RestorePump3000Probe(X2Configuration original) => RestorePump2800Probe(original);
    internal void EnterPump2500Probe(Action beforeCoolingWrite, CancellationToken cancellation)
        => EnterPumpTargetProbe(2500, beforeCoolingWrite, cancellation);
    internal void RestorePump2500Probe(X2Configuration original) => RestorePump2800Probe(original);
    private void EnterPumpTargetProbe(int targetRpm, Action beforeCoolingWrite, CancellationToken cancellation)
    {
        lock (_io)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_allowPump2800Probe || _pumpProbeTargetRpm != targetRpm) throw new InvalidOperationException("The selected pump probe capability is absent.");
            if (_pumpProbeTouched || _pumpProbeRestorationAttempted) throw new InvalidOperationException("This probe session is spent; no automatic retry.");
            cancellation.ThrowIfCancellationRequested();
            // Validate the captured original profile again before the first mutation.
            X2ReviewedProfile.ValidateOriginal(ReadConfiguration(cancellation));
            var curve = WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Pump,
                new byte[] { 0, 30, 50, 65 }.Select(t => new CurvePoint(t, (ushort)targetRpm)).ToArray());
            ArgumentNullException.ThrowIfNull(beforeCoolingWrite);
            beforeCoolingWrite(); cancellation.ThrowIfCancellationRequested();
            _pumpProbeTouched = true;
            Write(WaterforceX2Protocol.Frame(0xE5, 2, 1));
            cancellation.ThrowIfCancellationRequested();
            Write(curve);
        }
    }

    internal void RestorePump2800Probe(X2Configuration original)
    {
        lock (_io)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_allowPump2800Probe) throw new InvalidOperationException("Pump2800 probe capability is absent.");
            if (!_pumpProbeTouched || _pumpProbeRestorationAttempted) throw new InvalidOperationException("No pending single probe restoration.");
            X2ReviewedProfile.ValidateOriginal(original);
            var curve = WaterforceX2Protocol.SetCurve(new(2, 0), CoolingChannel.Pump, original.PumpCurve);
            _pumpProbeRestorationAttempted = true;
            // Return to the previously tested native Balanced mode before restoring its inactive curve.
            Write(WaterforceX2Protocol.SetMode(new(2, 0), CoolingChannel.Pump, CoolingMode.Balanced));
            Write(curve);
            _pumpProbeTouched = false;
        }
    }
    public byte[] Query(byte command, CoolingChannel? channel = null, CancellationToken cancellation = default)
    {
        var request = WaterforceX2Protocol.Query(command, channel);
        lock (_io)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellation.ThrowIfCancellationRequested();
            _transport.DrainInput();
            cancellation.ThrowIfCancellationRequested();
            Write(request);
            var elapsed = Stopwatch.StartNew();
            for (int i = 0; i < 8 && elapsed.ElapsedMilliseconds < 750; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var response = _transport.Read((int)(750 - elapsed.ElapsedMilliseconds));
                Report?.Invoke("RX", response.ToArray());
                cancellation.ThrowIfCancellationRequested();
                if (response.Length >= 2 && response[0] == 0x99 && response[1] == command
                    && (command != 0xD9 || (response.Length > 2 && response[2] == (byte)channel!.Value)))
                {
                    WaterforceX2Protocol.ValidateReply(response, command);
                    return response;
                }
            }
            throw new TimeoutException($"No matching reply for 99 {command:X2}.");
        }
    }

    public X2Configuration ReadConfiguration(CancellationToken cancellation = default)
    {
        // Startup snapshot is strictly non-mutating; preserve raw mode values for rollback decisions.
        var firmware = WaterforceX2Protocol.ParseFirmware(Query(0xD6, cancellation: cancellation));
        byte model = WaterforceX2Protocol.ParseModel(Query(0xDE, cancellation: cancellation));
        byte quantity = WaterforceX2Protocol.ParseFanQuantity(Query(0xC7, cancellation: cancellation));
        var modes = WaterforceX2Protocol.ParseModes(Query(0xDD, cancellation: cancellation));
        var fan = WaterforceX2Protocol.ParseCurve(Query(0xD9, CoolingChannel.Fan, cancellation), CoolingChannel.Fan);
        var pump = WaterforceX2Protocol.ParseCurve(Query(0xD9, CoolingChannel.Pump, cancellation), CoolingChannel.Pump);
        return new(new(firmware, model, quantity), modes.Fan, modes.Pump, fan, pump);
    }

    internal void WriteCoolingBatch(FirmwareVersion firmware, params byte[][] reports)
        => WriteCoolingBatch(firmware, CancellationToken.None, reports);

    internal void WriteCoolingBatch(FirmwareVersion firmware, CancellationToken cancellation, params byte[][] reports)
    {
        lock (_io)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_allowRuntimeCooling && !_allowTargetRpmControls) throw new InvalidOperationException("Session is read-only. Live control requires explicit approval.");
            firmware.Validate();
            cancellation.ThrowIfCancellationRequested();
            // Validate the entire batch before its first write. There is deliberately no raw send/flash API.
            foreach (var report in reports) ValidateRuntimeReport(firmware, report);
            foreach (var report in reports)
            {
                cancellation.ThrowIfCancellationRequested();
                Write(report);
            }
        }
    }
    private void ValidateRuntimeReport(FirmwareVersion firmware, byte[] report)
    {
        if (report.Length != WaterforceX2Protocol.OutputLength || report[0] != 0x99)
            throw new ArgumentException("Incorrect report framing.");
        byte[] expected;
        if (report[1] == 0xE5)
            expected = _allowTargetRpmControls
                ? WaterforceX2Protocol.SetTargetMode(firmware, (CoolingChannel)report[2], (CoolingMode)report[3])
                : WaterforceX2Protocol.SetMode(firmware, (CoolingChannel)report[2], (CoolingMode)report[3]);
        else if (report[1] == 0xE6 && (report[3] == (byte)CoolingChannel.Fan || _allowTargetRpmControls && report[3] == (byte)CoolingChannel.Pump))
        {
            var points = Enumerable.Range(0, 4).Select(i => new CurvePoint(report[4 + i * 3],
                (ushort)(report[5 + i * 3] << 8 | report[6 + i * 3]))).ToArray();
            expected = WaterforceX2Protocol.SetCurve(firmware, (CoolingChannel)report[3], points);
        }
        else throw new InvalidOperationException("Only validated E5 modes and fan E6 are allowed. B6, E0 and pump curves are blocked.");
        if (!expected.AsSpan().SequenceEqual(report)) throw new ArgumentException("Nonzero reserved bytes or invalid payload.");
    }
    private void Write(byte[] report)
    {
        _transport.Write(report);
        Report?.Invoke("TX", report.ToArray());
    }
    public void Dispose()
    {
        lock (_io)
        {
            if (_disposed) return;
            _disposed = true; _transport.Dispose();
        }
    }
}
