using System.Text.Json;
using HidSharp;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;
using FanControl.GigabyteWaterforce.Telemetry;

// Deliberately no raw-send, flash-save, firmware, LCD or RGB command-line operation.
string operation = args.FirstOrDefault() ?? "inspect";
if(operation=="plugin-target-interface-test")
{PluginTargetCommand.Run(args.Skip(1).ToArray());return;}
if (operation is "--help" or "-h")
{
    Console.WriteLine("inspect | monitor [--samples 30] [--interval-ms 1000] [--log file.jsonl]: read-only queries of the cooler.");
    Console.WriteLine("status [--samples 5]: read-only DA-only RPM probe; modes are not queried.");
    Console.WriteLine("Optional: --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory <path>");
    Console.WriteLine("cpu-check --cpu-sensor <id> [--samples 5]: read-only FanControl IPC check; never opens the cooler.");
    Console.WriteLine("ipc-sensors --cpu-sensor <id> [--samples 5]: read CPU and Waterforce plugin values through FanControl only; no HID open.");
    Console.WriteLine("plugin-target-interface-test: live harness for the real plugin API; driven by Invoke-PluginTargetInterface.ps1.");
    return;
}
if (operation is not ("inspect" or "monitor" or "status" or "cpu-check" or "ipc-sensors")) throw new ArgumentException("Unknown operation; use --help.");
var options = new Dictionary<string, string>(StringComparer.Ordinal);
for (int i = 1; i < args.Length; i++)
{
    if (args[i] is not ("--samples" or "--interval-ms" or "--log" or "--cpu-sensor" or "--fancontrol-directory" or "--wait-ready-ms") || i + 1 >= args.Length)
        throw new ArgumentException("Unknown or incomplete option: " + args[i]);
    options.Add(args[i], args[++i]);
}
int samples = int.Parse(options.GetValueOrDefault("--samples", "30"));
int interval = int.Parse(options.GetValueOrDefault("--interval-ms", "1000"));
int startupWaitMs = int.Parse(options.GetValueOrDefault("--wait-ready-ms", "0"));
if (startupWaitMs is < 0 or > 30000 || (options.ContainsKey("--wait-ready-ms") && operation != "cpu-check"))
    throw new ArgumentException("--wait-ready-ms is limited to 0..30000 and read-only cpu-check.");
if (samples < 0 || samples > 3600 || interval < 1000 || interval > 60000) throw new ArgumentOutOfRangeException("Invalid sample count or interval.");
string logPath = Path.GetFullPath(options.GetValueOrDefault("--log", "waterforce-diagnostic.jsonl"));
using var log = new StreamWriter(logPath, append: true) { AutoFlush = true };
void Record(object value) { lock (log) log.WriteLine(JsonSerializer.Serialize(value)); }
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
FanControlIpcReader? cpu = null;
if (options.TryGetValue("--cpu-sensor", out string? sensorId))
{
    try { cpu = new(options.GetValueOrDefault("--fancontrol-directory", @"C:\Program Files (x86)\FanControl"), sensorId); }
    catch (Exception ex)
    {
        Record(new { kind = "error", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
        Console.Error.WriteLine("CPU IPC initialization failed: " + ex.Message); Environment.ExitCode = 1; return;
    }
}

try
{
    if (operation == "ipc-sensors")
    {
        if (cpu is null || samples is < 1 or > 30)
            throw new ArgumentException("ipc-sensors requires --cpu-sensor and 1..30 samples.");
        Console.WriteLine("Read-only FanControl IPC; no cooler handle is opened. Missing values remain null.");
        for (int i = 0; i < samples; i++)
        {
            var readings = cpu.ReadSensors(stop.Token);
            var selected = readings.Where(s => s.Identifier == sensorId
                || s.Identifier.Contains("GigabyteWaterforce", StringComparison.OrdinalIgnoreCase)
                || s.Name.Contains("WATERFORCE", StringComparison.OrdinalIgnoreCase)).ToArray();
            Record(new { kind = "ipc-sensors", timestamp = DateTimeOffset.UtcNow, readings = selected });
            foreach (var reading in selected)
                Console.WriteLine($"{DateTimeOffset.Now:O} {reading.Identifier} ({reading.Name}) = {reading.Value?.ToString("F2") ?? "unavailable"}");
            if (!selected.Any(s => s.Identifier != sensorId)) Console.WriteLine("No Waterforce plugin entry exposed by this IPC endpoint.");
            if (i + 1 < samples && stop.Token.WaitHandle.WaitOne(interval)) stop.Token.ThrowIfCancellationRequested();
        }
        return;
    }
    if (operation == "cpu-check")
    {
        if (cpu is null || samples is < 1 or > 30)
            throw new ArgumentException("cpu-check requires --cpu-sensor and 1..30 samples.");
        Console.WriteLine("Read-only CPU IPC check; no HID device is opened. Timestamps are reception times, not hardware acquisition timestamps.");
        for (int i = 0; i < samples; i++)
        {
            var snapshot = i == 0 ? CpuStartupReadiness.Read(token => cpu.Read(token), stop.Token, startupWaitMs,
                ex => Record(new { kind = "cpu-startup-wait", timestamp = DateTimeOffset.UtcNow, message = ex.Message })) : cpu.Read(stop.Token);
            CoolingTestSafety.ValidateCpu(snapshot);
            Record(new { kind = "cpu-check", timestamp = DateTimeOffset.UtcNow, cpu = snapshot,
                timestampKind = "IPC reception; acquisition age unavailable" });
            Console.WriteLine($"{snapshot.Temperature.ObservedAt:O} CPU={snapshot.Temperature.Celsius:F2}C clock={snapshot.ClockMhz:F0}MHz load={snapshot.Utilization:F1}% power={snapshot.PowerWatts}W");
            if (i + 1 < samples && stop.Token.WaitHandle.WaitOne(interval)) stop.Token.ThrowIfCancellationRequested();
        }
        return;
    }
    int completed = 0;
    while (!stop.IsCancellationRequested)
    {
        X2Session? session = null;
        try
        {
            var devices = DeviceList.Local.GetHidDevices(0x0414, 0x7A5E).ToArray();
            if (devices.Length != 1) throw new IOException($"Expected one X II, found {devices.Length}.");
            var transport = new HidReportTransport(devices[0]);
            try { session = new X2Session(transport, allowRuntimeCooling: false); }
            catch { transport.Dispose(); throw; }
            session.Report += (direction, bytes) => Record(new { kind = "report", timestamp = DateTimeOffset.UtcNow,
                device = "0414:7A5E", direction, length = bytes.Length, hex = Convert.ToHexString(bytes) });
            if (operation == "status")
            {
                Console.WriteLine("Read-only DA-only probe. No firmware/configuration query or cooling write; modes/curves are not inferred.");
                do
                {
                    var rpm = WaterforceX2Protocol.ParseRpm(session.Query(0xDA, cancellation: stop.Token));
                    var temperature = cpu?.Read(stop.Token);
                    Record(new { kind = "status-only", timestamp = DateTimeOffset.UtcNow, rpm, cpu = temperature,
                        modesVerified = false, curvesVerified = false });
                    Console.WriteLine($"{DateTimeOffset.Now:O} Fan={rpm.Fan} Pump={rpm.Pump} CPU={temperature?.Temperature.Celsius:F2}; modes not queried");
                    completed++;
                    if (samples != 0 && completed >= samples) break;
                    if (stop.Token.WaitHandle.WaitOne(interval)) stop.Token.ThrowIfCancellationRequested();
                } while (!stop.IsCancellationRequested);
                break;
            }
            var configuration = session.ReadConfiguration(stop.Token);
            Record(new { kind = "configuration", timestamp = DateTimeOffset.UtcNow, device = devices[0].DevicePath, configuration });
            Console.WriteLine($"{configuration.Identity.Model}; firmware {configuration.Identity.Firmware}; raw fan quantity code {configuration.Identity.FanQuantity}");
            Console.WriteLine($"Modes: fan {configuration.FanMode}, pump {configuration.PumpMode}; log {logPath}");
            Console.WriteLine("Stored fan curve: " + string.Join(", ", configuration.FanCurve.Select(p => $"{p.Temperature}:{p.Rpm}")));
            Console.WriteLine("Stored pump curve: " + string.Join(", ", configuration.PumpCurve.Select(p => $"{p.Temperature}:{p.Rpm}")));
            do
            {
                stop.Token.ThrowIfCancellationRequested();
                var raw = session.Query(0xDA, cancellation: stop.Token);
                var rpm = WaterforceX2Protocol.ParseRpm(raw);
                var modes = WaterforceX2Protocol.ParseModes(session.Query(0xDD, cancellation: stop.Token));
                CpuSnapshot? temperature = null;
                string? cpuError = null;
                if (cpu is not null)
                {
                    try { temperature = cpu.Read(stop.Token); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { cpuError = ex.Message; }
                }
                Record(new { kind = "sample", timestamp = DateTimeOffset.UtcNow, device = "0414:7A5E",
                    firmware = configuration.Identity.Firmware.ToString(), fanRpm = rpm.Fan, pumpRpm = rpm.Pump,
                    fanMode = modes.Fan.ToString(), pumpMode = modes.Pump.ToString(),
                    unknownStatus8To11 = Convert.ToHexString(raw.AsSpan(8, 4)), cpu = temperature, cpuError,
                    liquidTemperature = (float?)null });
                Console.WriteLine($"{DateTimeOffset.Now:O} Fan={rpm.Fan} Pump={rpm.Pump} CPU={temperature?.Temperature.Celsius:F1} {cpuError}");
                completed++;
                if (operation == "inspect" || (samples != 0 && completed >= samples)) break;
                if (stop.Token.WaitHandle.WaitOne(interval)) break;
            } while (!stop.IsCancellationRequested);
            break;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
        catch (Exception ex)
        {
            Record(new { kind = "error", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
            Console.Error.WriteLine(ex.Message);
            if (operation != "monitor") { Environment.ExitCode = 1; break; }
            if (stop.Token.WaitHandle.WaitOne(3000)) break;
        }
        finally { session?.Dispose(); }
    }
}
catch (Exception ex)
{
    Record(new { kind = "error", timestamp = DateTimeOffset.UtcNow, message = ex.Message });
    Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1;
}