using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;

namespace FanControl.GigabyteWaterforce.Tests;

internal sealed class ControlRig
{
    public FakeTransport Transport { get; } = new();
    public byte FanMode = 6, PumpMode;
    public int Target = 1100;
    public int? FanOverride, PumpOverride;
    public byte FirmwareMinor;
    public bool DropInput, FailNextCurve;
    private byte[] _fanCurve = Fixture.Read("fan-curve.hex");
    private byte[] _pumpCurve = Fixture.Read("pump-curve.hex");
    public int PumpTarget = 2800;
    public double PumpReadoutScale = 1;
    public X2Rpm Rpm => new(FanOverride ?? (FanMode == 6 ? 1100 : FanMode == 7 ? 0 : FanMode == 4 ? 2300 : Target), PumpOverride ?? (PumpMode == 4 ? 3230 : PumpMode == 1 ? (int)Math.Round(PumpTarget * PumpReadoutScale) : 2950));
    public ControlRig()
    {
        Transport.OnWrite = report =>
        {
            if (report[1] == 0xE5) { if (report[2] == 1) FanMode = report[3]; else PumpMode = report[3]; }
            if (report[1] == 0xE6)
            {
                if (report[3] == 2)
                {
                    PumpTarget = report[5] << 8 | report[6]; report.AsSpan(4, 12).CopyTo(_pumpCurve.AsSpan(4, 12));
                }
                else { Target = report[5] << 8 | report[6]; report.AsSpan(4, 12).CopyTo(_fanCurve.AsSpan(4, 12)); }
                if (FailNextCurve) { FailNextCurve = false; throw new IOException("Partial fan write failure"); }
            }
            if (DropInput) return;
            if (report[1] == 0xDA)
            {
                var rpm = Rpm;
                Transport.Replies.Enqueue(FakeTransport.Reply(0xDA, (byte)rpm.Fan, (byte)(rpm.Fan >> 8), 0,
                    (byte)rpm.Pump, (byte)(rpm.Pump >> 8), 0));
            }
            else if (report[1] == 0xDD) Transport.Replies.Enqueue(FakeTransport.Reply(0xDD, FanMode, PumpMode));
            else if (report[1] == 0xD6) { var fw = Fixture.Read("firmware.hex"); fw[3] = FirmwareMinor; Transport.Replies.Enqueue(fw); }
            else if (report[1] == 0xDE) Transport.Replies.Enqueue(Fixture.Read("model.hex"));
            else if (report[1] == 0xC7) Transport.Replies.Enqueue(Fixture.Read("quantity.hex"));
            else if (report[1] == 0xD9) Transport.Replies.Enqueue(report[2] == 1 ? _fanCurve.ToArray() : _pumpCurve.ToArray());
        };
    }
    public X2Session Open(bool writes = true) => new(Transport, writes);
    public byte[][] CoolingWrites => Transport.Writes.Where(w => w[1] is 0xE5 or 0xE6 or 0xE0 or 0xB6).ToArray();
}
