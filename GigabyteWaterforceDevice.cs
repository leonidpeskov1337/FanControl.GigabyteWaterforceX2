using HidSharp;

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
public class GigabyteWaterforceDevice : IDisposable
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
    // Protocol: send E5:01:[mode] → E5:02:[param] → B6 (commit), repeat every update cycle.
    // Turbo  (high): E5:01:0x06 + E5:02:0x04 + B6 → pump forced to maximum (~2810 RPM)
    // Balanced (low): E5:01:0x05 + E5:02:0x00 + B6 → pump follows temperature curve (~2130-2430 RPM)
    private static readonly byte[] PumpTurboCmd    = { 0x99, 0xE5, 0x01, 0x06 };
    private static readonly byte[] PumpTurboParam  = { 0x99, 0xE5, 0x02, 0x04 };
    private static readonly byte[] PumpBalancedCmd  = { 0x99, 0xE5, 0x01, 0x05 };
    private static readonly byte[] PumpBalancedParam = { 0x99, 0xE5, 0x02, 0x00 };
    private static readonly byte[] PumpCommit       = { 0x99, 0xB6 };

    private int?  _targetFanRpm;    // null = auto (no command sent)
    private bool? _targetPumpTurbo; // null = no override, true = Turbo (~2810), false = Balanced (~2130-2430)

    private HidDevice? _device;
    private HidStream? _stream;
    private int        _inLen;
    private int        _outLen;
    private bool       _disposed;

    public float LiquidTemperature { get; private set; }
    public int   FanRpm            { get; private set; }
    public int   PumpRpm           { get; private set; }
    public float FanDuty           { get; private set; }
    public float PumpDuty          { get; private set; }

    // Sets fan to the given duty % (0–100). Sends override every Update() cycle.
    public void SetFanDuty(float dutyPercent)
    {
        _targetFanRpm = Math.Clamp(
            (int)(dutyPercent / 100f * MaxFanRpm),
            MinFanRpm, MaxFanRpm - 1); // stay below 2800 to avoid triggering auto mode
    }

    // Stops sending the override command; device auto-reverts to temperature control.
    public void ResetFan() => _targetFanRpm = null;

    // Sets pump mode based on duty %: ≥50 % → Turbo (~2810 RPM), <50 % → Balanced (~2130-2430 RPM).
    // Sends the E5 three-packet sequence every Update() cycle to hold the mode.
    public void SetPumpDuty(float dutyPercent) =>
        _targetPumpTurbo = dutyPercent >= 50f;

    public void ResetPump() => _targetPumpTurbo = null;

    private void SendPumpMode(bool turbo)
    {
        if (_stream is null) return;
        byte[] modeCmd  = turbo ? PumpTurboCmd   : PumpBalancedCmd;
        byte[] modeParam = turbo ? PumpTurboParam : PumpBalancedParam;

        var p1 = new byte[_outLen]; modeCmd.CopyTo(p1, 0);
        var p2 = new byte[_outLen]; modeParam.CopyTo(p2, 0);
        var p3 = new byte[_outLen]; PumpCommit.CopyTo(p3, 0);

        try { _stream.Write(p1); _stream.Write(p2); _stream.Write(p3); } catch { }
    }

    private void SendSetFanRpm(int rpm)
    {
        if (_stream is null) return;
        var cmd = new byte[_outLen];
        cmd[0] = 0x99; cmd[1] = 0xE6;
        cmd[2] = 0x01; cmd[3] = 0x01;           // FAN channel
        byte hi = (byte)(rpm >> 8);
        byte lo = (byte)(rpm & 0xFF);
        cmd[5]  = hi; cmd[6]  = lo; cmd[7]  = 0x1E; // point 1 (30°C marker)
        cmd[8]  = hi; cmd[9]  = lo; cmd[10] = 0x32; // point 2 (50°C marker)
        cmd[11] = hi; cmd[12] = lo; cmd[13] = 0x41; // point 3 (65°C marker)
        cmd[14] = hi; cmd[15] = lo;                  // point 4
        try { _stream.Write(cmd); } catch { }
    }

    public bool Connect()
    {
        try
        {
            _device = DeviceList.Local
                .GetHidDevices(VendorId, ProductId)
                .FirstOrDefault();

            if (_device is null) return false;

            _inLen  = _device.GetMaxInputReportLength();
            _outLen = _device.GetMaxOutputReportLength();

            _stream = _device.Open();
            _stream.ReadTimeout  = 2000;
            _stream.WriteTimeout = 500;
            return true;
        }
        catch
        {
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
            if (read <= TempDecOffset || buf[0] != 0x99)
                return false;

            ParseResponse(buf);
        }
        catch
        {
            return false;
        }

        // Re-send overrides every cycle to maintain manual mode.
        if (_targetFanRpm.HasValue)
            SendSetFanRpm(_targetFanRpm.Value);
        if (_targetPumpTurbo.HasValue)
            SendPumpMode(_targetPumpTurbo.Value);

        return true;
    }

    private void ParseResponse(byte[] r)
    {
        // RPM fields are little-endian u16.
        FanRpm  = (r[FanSpeedOffset  + 1] << 8) | r[FanSpeedOffset];
        PumpRpm = (r[PumpSpeedOffset + 1] << 8) | r[PumpSpeedOffset];
        FanDuty           = r[FanDutyOffset];
        PumpDuty          = r[PumpDutyOffset];
        LiquidTemperature = r[TempIntOffset] + r[TempDecOffset] / 10f;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _stream?.Dispose();
        _disposed = true;
    }
}
