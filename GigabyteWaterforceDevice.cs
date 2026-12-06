using HidSharp;
using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce;

// Protocol from Linux kernel driver: drivers/hwmon/gigabyte_waterforce.c
// VID: 0x1044, PID: 0x7A4D (HID name: Castor3)
//
// Transport: interrupt IN (HidSharp stream.Read).
// The device echoes {0x99, 0xDA} in bytes [0..1] of every response,
// followed by sensor data at the offsets below.
//
// RPM byte order: LITTLE-ENDIAN (the Linux driver comment says big-endian
// but observed wire data is LE — parsing LE gives correct values).
public class GigabyteWaterforceDevice : IWaterforceDevice
{
    private const int VendorId  = 0x1044;
    private const int ProductId = 0x7A4D;

    // Status-request command sent via interrupt OUT.
    // buf[0] = report ID 0x99 (NOT 0x00), buf[1] = sub-command 0xDA.
    // Using report ID 0x00 causes "The parameter is incorrect" and a read timeout.
    private static readonly byte[] StatusCmd = { 0x99, 0xDA };

    // Response buffer offsets (buf[0]=0x99 echo, buf[1]=0xDA echo).
    private const int FanSpeedOffset  = 0x02; // u16 LE: fan RPM
    private const int PumpSpeedOffset = 0x05; // u16 LE: pump RPM
    private const int FanDutyOffset   = 0x08; // u8:  fan duty 0-100 %
    private const int PumpDutyOffset  = 0x09; // u8:  pump duty 0-100 %
    private const int TempIntOffset   = 0x0D; // u8:  temperature integer part (°C)
    private const int TempDecOffset   = 0x0E; // u8:  temperature decimal part (÷10)

    // Fan speed control via sub=0xE6 (from amazonparrot/waterforce-hwmon kernel driver).
    // Template: {0x99,0xE6, ch_hi,ch_lo, 0, RPM_hi,RPM_lo, 0x1E, RPM_hi,RPM_lo,
    //            0x32, RPM_hi,RPM_lo, 0x41, RPM_hi,RPM_lo}
    // Channel FAN:  ch_hi=0x01, ch_lo=0x01
    // RPM values are big-endian uint16, repeated at 4 temperature-curve points.
    private const int MaxFanRpm = 2800; // for PID 0x7A4D (X240/X280/X360)
    private const int MinFanRpm = 750;

    // Pump mode control via sub=0xE5 (captured from GCC via Wireshark).
    // Original E5 mode/parameter layout is retained in LegacyWaterforceProtocol.
    // The old repeated B6 flash save has been removed. Runtime-only pump behavior
    // needs regression verification on first-generation hardware before upstream release.

    private int?  _targetFanRpm;    // null = auto (no command sent)
    private bool? _targetPumpTurbo; // null = no override, true = Turbo (~2810), false = Balanced (~2130-2430)

    private HidDevice? _device;
    private HidStream? _stream;
    private int        _inLen;
    private int        _outLen;
    private bool       _disposed;
    private long _lastSampleTimestamp;
    public WaterforceGeneration Generation => WaterforceGeneration.X;
    public string DisplayName => "AORUS WATERFORCE X";
    public string? LastError { get; private set; }
    private bool Fresh
    {
        get
        {
            long timestamp = Interlocked.Read(ref _lastSampleTimestamp);
            return timestamp != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(timestamp) <= TimeSpan.FromSeconds(3);
        }
    }
    float? IWaterforceDevice.LiquidTemperature => Fresh ? LiquidTemperature : null;
    int? IWaterforceDevice.FanRpm => Fresh ? FanRpm : null;
    int? IWaterforceDevice.PumpRpm => Fresh ? PumpRpm : null;
    float? IWaterforceDevice.FanDuty => Fresh ? FanDuty : null;
    private readonly object _targets = new();

    public float LiquidTemperature { get; private set; }
    public int   FanRpm            { get; private set; }
    public int   PumpRpm           { get; private set; }
    public float FanDuty           { get; private set; }
    public float PumpDuty          { get; private set; }

    // Sets fan to the given duty % (0–100). Sends override every Update() cycle.
    public void SetFanDuty(float dutyPercent)
    {
        WaterforceX2Protocol.ValidatePercent(dutyPercent);
        lock (_targets)
        _targetFanRpm = Math.Clamp(
            (int)(dutyPercent / 100f * MaxFanRpm),
            MinFanRpm, MaxFanRpm - 1); // stay below 2800 to avoid triggering auto mode
    }

    // Stops sending overrides. Autonomous firmware fallback is not established by this code.
    public void ResetFan() { lock (_targets) _targetFanRpm = null; }

    // Sets pump mode based on duty %: ≥50 % → Turbo (~2810 RPM), <50 % → Balanced (~2130-2430 RPM).
    // Sends the legacy E5 pair; never a recurring persistent flash save.
    public void SetPumpDuty(float dutyPercent)
    {
        WaterforceX2Protocol.ValidatePercent(dutyPercent);
        lock (_targets) _targetPumpTurbo = dutyPercent >= 50f;
    }

    public void ResetPump() { lock (_targets) _targetPumpTurbo = null; }

    private void SendPumpMode(bool turbo)
    {
        if (_stream is null) return;
        foreach (var report in LegacyWaterforceProtocol.PumpReports(turbo, _outLen)) _stream.Write(report);
    }

    private void SendSetFanRpm(int rpm)
    {
        if (_stream is null) return;
        _stream.Write(LegacyWaterforceProtocol.FanReport(rpm, _outLen));
    }

    public bool Connect()
    {
        if (_disposed) return false;
        Disconnect();
        try
        {
            _device = DeviceList.Local
                .GetHidDevices(VendorId, ProductId)
                .FirstOrDefault();

            if (_device is null) { LastError = "Waterforce X is disconnected."; return false; }

            _inLen  = _device.GetMaxInputReportLength();
            _outLen = _device.GetMaxOutputReportLength();

            if (_inLen < 15 || _outLen < 16) throw new IOException("Incompatible Waterforce X report lengths.");
            _stream = _device.Open();
            _stream.ReadTimeout  = 750;
            _stream.WriteTimeout = 500;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Disconnect();
            return false;
        }
    }

    public bool Update()
    {
        if (_stream is null) return false;

        // Send the status-request command (interrupt OUT).
        // Failures are silently ignored: the device may not have an interrupt OUT
        // endpoint (despite OutLen > 0 in the HID descriptor) and still sends
        // interrupt IN reports on its own or after a GET_REPORT control transfer.
        if (_outLen > 0)
        {
            try
            {
                var cmd = new byte[_outLen];
                StatusCmd.CopyTo(cmd, 0);
                _stream.Write(cmd);
            }
            catch { /* non-fatal: proceed to Read regardless */ }
        }

        try
        {
            var buf = new byte[_inLen];
            int read = _stream.Read(buf, 0, buf.Length);

            // Validate response: must start with 0x99 0xDA echo and be long enough.
            if (read <= TempDecOffset || buf[0] != 0x99 || buf[1] != 0xDA)
            {
                LastError = "Invalid Waterforce X status reply.";
                return false;
            }

            ParseResponse(buf);
            Interlocked.Exchange(ref _lastSampleTimestamp, System.Diagnostics.Stopwatch.GetTimestamp());
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }

        // Re-send overrides every cycle to maintain manual mode.
        try
        {
            lock (_targets)
            {
                if (_targetFanRpm.HasValue) SendSetFanRpm(_targetFanRpm.Value);
                if (_targetPumpTurbo.HasValue) SendPumpMode(_targetPumpTurbo.Value);
            }
            LastError = null;
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; return false; }
    }

    private void ParseResponse(byte[] r)
    {
        var reading = LegacyWaterforceProtocol.ParseStatus(r);
        FanRpm = reading.FanRpm; PumpRpm = reading.PumpRpm;
        FanDuty = reading.FanDuty; PumpDuty = reading.PumpDuty;
        LiquidTemperature = reading.LiquidTemperature;
    }

    public void Disconnect()
    {
        _stream?.Dispose(); _stream = null;
        Interlocked.Exchange(ref _lastSampleTimestamp, 0);
        lock (_targets) { _targetFanRpm = null; _targetPumpTurbo = null; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Disconnect();
        _disposed = true;
    }
}
