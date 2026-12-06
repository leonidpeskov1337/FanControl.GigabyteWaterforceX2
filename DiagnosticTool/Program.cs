using System.Text.Json;
using HidSharp;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;
using FanControl.GigabyteWaterforce.Telemetry;

// Deliberately no raw-send, flash-save, firmware, LCD or RGB command-line operation.
string operation = args.FirstOrDefault() ?? "inspect";
if(operation=="plugin-target-interface-test")
{PluginTargetCommand.Run(args.Skip(1).ToArray());return;}
if (operation == "fan-stop-probe" && !args.Contains("--approve-live-fan-stop-probe"))
{ Console.WriteLine("PLAN ONLY, no HID/CPU IPC: verify native fan Turbo fallback first, restore, then stop fans only below55C; ten samples per phase. Restart1500 then1000 and restore original. Pump never changed/stopped. Stop phase CPU60/+5 guard; running CPU75/+10, pump2500..3300, fan2640 maximum. No E0/B6 or zero-RPM curve."); return; }
if (operation == "fan-preload-probe" && !args.Contains("--approve-live-fan-preload-probe"))
{
    Console.WriteLine("PLAN ONLY, no HID/CPU IPC: one1500-RPM fan entry, E6 curve before E5 Customized. Ten samples, original fan restoration/settling. No pump/E0/B6 writes. Existing950..2640 fan,2500..3300 pump and CPU75/+10 guards; no retry.");
    return;
}
if (operation == "pump2500-probe") { Pump2500ProbeCommand.Run(args.Skip(1).ToArray()); return; }
if (operation == "pump3000-probe") { Pump3000ProbeCommand.Run(args.Skip(1).ToArray()); return; }
if (operation == "pump2800-probe") { Pump2800ProbeCommand.Run(args.Skip(1).ToArray()); return; }
if (operation == "setup-sensor-mapping")
{
    if (args.Length != 5 || args[1] != "--input-profile" || args[3] != "--output-profile")
        throw new ArgumentException("setup-sensor-mapping --input-profile <file> --output-profile <new-file>");
    string input = Path.GetFullPath(args[2]), output = Path.GetFullPath(args[4]);
    if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Input profile cannot be overwritten.");
    var profile = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(input)) as System.Text.Json.Nodes.JsonObject
        ?? throw new InvalidDataException("Profile must be an object.");
    var prepared = FanControl.GigabyteWaterforce.Setup.X2ProfileSetup.PrepareCurrentSensorMapping(profile);
    using var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    using var writer = new StreamWriter(destination);
    writer.Write(prepared.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine("Prepared installed-V1-compatible sensor mapping; both Waterforce controls off; no new curves or live configuration writes: " + output);
    return;
}
if (operation == "setup-preview")
{
    // A standalone draft, never an importable profile or an in-place configuration update.
    if (args.Length != 7 || args[1] != "--input-profile" || args[3] != "--output-draft" || args[5] != "--cpu-sensor")
        throw new ArgumentException("setup-preview --input-profile <file> --output-draft <new-file> --cpu-sensor <verified-id>");
    string input = Path.GetFullPath(args[2]), output = Path.GetFullPath(args[4]);
    if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Input profile cannot be overwritten.");
    var profile = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(input)) as System.Text.Json.Nodes.JsonObject
        ?? throw new InvalidDataException("Profile must be a JSON object.");
    var draft = FanControl.GigabyteWaterforce.Setup.X2ProfileSetup.CreateDraft(profile, args[6]);
    using var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    using var writer = new StreamWriter(destination);
    writer.Write(draft.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine("Prepared non-installable setup draft; live configuration and hardware unchanged: " + output);
    return;
}
if (operation == "preset-plan")
{
    if (args.Length != 1) throw new ArgumentException("preset-plan accepts no options and cannot write hardware.");
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        status = "offline-proposal-only",
        installedControlsChanged = false,
        temperatureSource = "FanControl CPU sensor; software evaluation proposed, no E0",
        pumpRequestedRange = new { minimum = 2500, maximum = 3000 },
        fanRequestedMaximum = 2400,
        presets = X2PresetPlan.Presets.Select(p => new
        {
            p.Name, channel = p.Channel.ToString(), p.FanStop, p.FanRestartCelsius, p.Points, p.Evidence,
            targetsAtCpuCelsius = new[] { 30, 40, 50, 60, 64, 65, 75 }.Select(t => new { temperature = t, rpm = X2PresetPlan.EvaluateTarget(p, t) })
        })
    }, new JsonSerializerOptions { WriteIndented = true }));
    return; // Before CPU IPC, file logging, controller discovery, or any HID access.
}
if (operation is "--help" or "-h")
{
    Console.WriteLine("inspect | monitor [--samples 30] [--interval-ms 1000] [--log file.jsonl]");
    Console.WriteLine("preset-plan: offline JSON preview of requested fan/pump presets; no IPC, HID, configuration changes, or live approval flag.");
    Console.WriteLine("setup-sensor-mapping --input-profile <file> --output-profile <new-file>: prepare V1-compatible paired cards, both off, without changing curves; never overwrites the input or an existing file.");
    Console.WriteLine("pump2800-probe: plan-only without its own --approve-live-pump2800-probe, acknowledged observer, CPU sensor and new log. Separate pump-curve experiment; no fan/E0/B6 writes.");
    Console.WriteLine("setup-preview --input-profile <file> --output-draft <new-file> --cpu-sensor <verified-id>: offline V287 profile preparation; refuses to overwrite a file. Draft requires a future verified V2 runtime and must not be imported.");
    Console.WriteLine("status [--samples 5]: read-only DA-only RPM probe without firmware/configuration queries; modes remain unknown.");
    Console.WriteLine("Optional: --cpu-sensor /amdcpu/0/temperature/2 --fancontrol-directory <path>");
    Console.WriteLine("cpu-check --cpu-sensor <id> [--samples 5]: read-only FanControl IPC validation; never opens the cooler.");
    Console.WriteLine("cpu-check only: --wait-ready-ms 0..30000 waits for the first valid CPU RPC result before sampling; default 0. Active cooling tests never retry CPU failures.");
    Console.WriteLine("ipc-sensors --cpu-sensor <id> [--samples 5]: read CPU and Waterforce plugin values through FanControl only; no HID open.");
    Console.WriteLine("fan-test: read-only plan unless --approve-live-fan-test is explicitly supplied AFTER approval.");
    Console.WriteLine("Optional fan-test --fan-rpm 1000|1200|1500|2000|2400; each changed target needs matching approval.");
    Console.WriteLine("Live fan targets >=1500 are currently blocked after repeated low-RPM transitions; read-only plans remain available.");
    Console.WriteLine("fan-transition-test: separately reviewed 1500-RPM diagnostic; read-only plan unless --approve-live-fan-transition-test is supplied AFTER new approval.");
    Console.WriteLine("pump-test: separate read-only plan unless --approve-live-pump-test is supplied AFTER pump-test approval.");
    Console.WriteLine("All live operations additionally require --bench-token <GUID> matching our paused FanControl plugin; use the reviewed runner.");
    Console.WriteLine("remaining-control-test: read-only plan for 2000/2400 fan points then pump Turbo/Balanced; separate --approve-live-remaining-control-test approval required. Ordinary higher fan-test stays blocked.");
    Console.WriteLine("Failed remaining-control live group is blocked after947-RPM abort. fan-ramp-test is a new separately reviewed1500→2000→2400 proposal; --approve-live-fan-ramp-test required after fresh approval.");
    Console.WriteLine("plugin-api-check --plugin-dll <path>: load/construct/close only, never Initialize or open hardware.");
    Console.WriteLine("plugin-interface-test --plugin-dll <path>: plan-only unless separately approved with --approve-live-plugin-interface-test; exercises actual IPlugin2 controls under the acknowledged observer.");
    return;
}
if (operation is not ("inspect" or "monitor" or "status" or "cpu-check" or "ipc-sensors" or "fan-test" or "fan-transition-test" or "pump-test" or "remaining-control-test" or "fan-ramp-test" or "fan-preload-probe" or "fan-stop-probe" or "plugin-api-check" or "plugin-interface-test")) throw new ArgumentException("Unknown operation; use --help.");
var options = new Dictionary<string, string>(StringComparer.Ordinal);
for (int i = 1; i < args.Length; i++)
{
    if (args[i] is "--approve-live-fan-test" or "--approve-live-pump-test" or "--approve-live-fan-transition-test" or "--approve-live-remaining-control-test" or "--approve-live-fan-ramp-test" or "--approve-live-plugin-interface-test" or "--approve-live-fan-preload-probe" or "--approve-live-fan-stop-probe") { options.Add(args[i], "true"); continue; }
    if (args[i] is not ("--samples" or "--interval-ms" or "--log" or "--cpu-sensor" or "--fancontrol-directory" or "--fan-rpm" or "--bench-token" or "--wait-ready-ms" or "--plugin-dll") || i + 1 >= args.Length)
        throw new ArgumentException("Unknown or incomplete option: " + args[i]);
    options.Add(args[i], args[++i]);
}
int samples = int.Parse(options.GetValueOrDefault("--samples", "30"));
int interval = int.Parse(options.GetValueOrDefault("--interval-ms", "1000"));
int startupWaitMs = int.Parse(options.GetValueOrDefault("--wait-ready-ms", "0"));
if (startupWaitMs is < 0 or > 30000 || (options.ContainsKey("--wait-ready-ms") && operation != "cpu-check"))
    throw new ArgumentException("--wait-ready-ms is limited to 0..30000 and read-only cpu-check.");
if (options.ContainsKey("--plugin-dll") && operation is not ("plugin-api-check" or "plugin-interface-test")) throw new ArgumentException("--plugin-dll applies only to plugin API/interface checks.");
int fanTarget = operation == "fan-transition-test" ? 1500 : int.Parse(options.GetValueOrDefault("--fan-rpm", "1200"));
if (options.ContainsKey("--fan-rpm") && operation != "fan-test") throw new ArgumentException("--fan-rpm only applies to fan-test.");
if (fanTarget is not (1000 or 1200 or 1500 or 2000 or 2400)) throw new ArgumentOutOfRangeException("Unproposed fan test target.");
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
    bool liveTest = (operation == "fan-test" && options.ContainsKey("--approve-live-fan-test"))
        || (operation == "fan-preload-probe" && options.ContainsKey("--approve-live-fan-preload-probe"))
        || (operation == "fan-stop-probe" && options.ContainsKey("--approve-live-fan-stop-probe"))
        || (operation == "fan-transition-test" && options.ContainsKey("--approve-live-fan-transition-test"))
        || (operation == "pump-test" && options.ContainsKey("--approve-live-pump-test"))
        || (operation == "remaining-control-test" && options.ContainsKey("--approve-live-remaining-control-test"))
        || (operation == "fan-ramp-test" && options.ContainsKey("--approve-live-fan-ramp-test"))
        || (operation == "plugin-interface-test" && options.ContainsKey("--approve-live-plugin-interface-test"));
    if (options.ContainsKey("--approve-live-plugin-interface-test") && operation != "plugin-interface-test") throw new ArgumentException("Plugin interface approval only applies to its dedicated group.");
    if (options.ContainsKey("--approve-live-fan-preload-probe") && operation != "fan-preload-probe") throw new ArgumentException("Fan preload approval only applies to its dedicated group.");
    if (options.ContainsKey("--approve-live-fan-stop-probe") && operation != "fan-stop-probe") throw new ArgumentException("Fan stop approval only applies to its dedicated group.");
    if (options.ContainsKey("--approve-live-fan-ramp-test") && operation != "fan-ramp-test") throw new ArgumentException("Ramp approval only applies to its dedicated group.");
    if (liveTest && operation == "remaining-control-test") RemainingControlTest.EnsureLiveAllowed();
    if (options.ContainsKey("--approve-live-remaining-control-test") && operation != "remaining-control-test") throw new ArgumentException("Remaining-control approval only applies to its dedicated group.");
    if (options.ContainsKey("--approve-live-fan-test") && operation != "fan-test") throw new ArgumentException("Approval flag only applies to fan-test.");
    if (options.ContainsKey("--approve-live-pump-test") && operation != "pump-test") throw new ArgumentException("Pump approval flag only applies to pump-test.");
    if (options.ContainsKey("--approve-live-fan-transition-test") && operation != "fan-transition-test") throw new ArgumentException("Transition approval flag only applies to fan-transition-test.");
    if (operation == "plugin-api-check")
    {
        if (!options.TryGetValue("--plugin-dll", out string? candidate)) throw new ArgumentException("Select the reviewed --plugin-dll explicitly.");
        PluginInterfaceTest.CheckApi(candidate, Record); Console.WriteLine("Plugin API load/construct/close passed; no Initialize, discovery or hardware access."); return;
    }
    if (operation == "plugin-interface-test" && !liveTest)
    {
        Console.WriteLine("PLAN ONLY, no plugin initialization/HID access: actual IPlugin2 Initialize/Load, fan78+pump78, pumpReset preserving fan, fan100, fan0->1000RPM, fanReset, Close and full original readback.");
        Console.WriteLine("Bounded response windows, CPU75/+10 and RPM guards; high-target floor950, low1000 target floor750, ceiling2640, pump2500..3300 and95% baseline. No E0/B6/pump curves. Fresh approval and acknowledged observer required.");
        return;
    }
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
    if (liveTest && cpu is null) throw new InvalidOperationException("Live test requires an explicit genuine CPU sensor.");
    Action? checkObserver = null;
    if (liveTest)
    {
        if (!options.TryGetValue("--bench-token", out string? benchValue))
            throw new InvalidOperationException("Live diagnostics require --bench-token and an acknowledged paused FanControl plugin.");
        var benchToken = X2BenchObserver.ParseToken(benchValue);
        checkObserver = () => X2BenchObserver.RequirePaused(benchToken);
        checkObserver(); // Before opening HID. A token alone never authorizes cooling writes.
        var conflicts = System.Diagnostics.Process.GetProcesses().Where(p =>
            new[] { "AorusLcdService", "GCC", "RGBFusion", "SignalRgb", "OpenRGB" }.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (conflicts.Length > 0) throw new InvalidOperationException("Conflicting controller process: " + string.Join(", ", conflicts.Select(p => p.ProcessName)));
        // Detection is best effort. It cannot exclude arbitrary vendor or other non-cooperating HID clients.
    }
    if (operation == "plugin-interface-test")
    {
        if (!options.TryGetValue("--plugin-dll", out string? candidate)) throw new ArgumentException("Select the reviewed candidate --plugin-dll explicitly.");
        PluginInterfaceTest.Run(candidate, cpu!, X2BenchObserver.ParseToken(options["--bench-token"]), stop.Token, Record); return;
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
            try { session = new X2Session(transport, allowRuntimeCooling: liveTest && operation != "fan-stop-probe", allowTargetRpmControls: liveTest && operation == "fan-stop-probe"); }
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
            if (operation == "fan-ramp-test")
            {
                Console.WriteLine("New separate proposal: enter Customized at1500 using E5/E6; ramp to2000 then2400 using E6 only, keeping mode unchanged. Restore original fan curve/Quiet at the end or any abort. No pump/E0/B6 writes.");
                Console.WriteLine("Ten observations and12-second cancellation budget per point. Unchanged950 floor,2640 ceiling, CPU75C/+10C, pump2500..3300 and90% baseline guards. Final3 within15% at1500,10% at2000/2400. No automatic retry.");
                if (!liveTest) { Console.WriteLine("READ-ONLY PLAN. Fresh approval, --approve-live-fan-ramp-test and acknowledged observer required."); break; }
                FanRampTest.Run(session, configuration, cpu!, stop.Token, Record, checkObserver!);
                break;
            }
            if (operation == "fan-preload-probe")
            {
                FanRampTest.Run(session, configuration, cpu!, stop.Token, Record, checkObserver!, preloadSinglePoint: true);
                break;
            }
            if (operation == "fan-stop-probe") { FanStopProbe.Run(session, configuration, cpu!, stop.Token, Record, checkObserver!); break; }
            if (operation == "remaining-control-test")
            {
                Console.WriteLine("Separate group: fan 2000 then 2400 RPM (E5 Customized + flat E6), restore original fan curve/Quiet after each; then pump Turbo E5 02 04 and original Balanced E5 02 00.");
                Console.WriteLine("Each phase requires stable genuine CPU preflight. Ten active observations per point with 12-second cancellation budget; all final three fan readings within 10% of target and >=baseline+100, fan absolute ceiling 2640 RPM. Pump final three >=baseline+100 and <=3300 RPM.");
                Console.WriteLine("Observe restoration for <=20 seconds between phases: three consecutive CPU<65C, fan1000..1300, pump2500..3100 samples; recheck modes/curves. Any failure ends remaining phases, with no automatic retry. No E0/B6/pump curves.");
                if (!liveTest) { Console.WriteLine("READ-ONLY PLAN. Fresh explicit approval plus --approve-live-remaining-control-test and observer token required."); break; }
                RemainingControlTest.Run(session, configuration, cpu!, stop.Token, Record, checkObserver!);
                break;
            }
            if (operation is "fan-test" or "fan-transition-test")
            {
                var testCurve = WaterforceX2Protocol.SetCurve(configuration.Identity.Firmware, CoolingChannel.Fan,
                    new byte[] { 0, 30, 50, 80 }.Select(t => new CurvePoint(t, (ushort)fanTarget)).ToArray());
                Console.WriteLine($"Plan: 99 E5 01 01; {Convert.ToHexString(testCurve.AsSpan(0,16))} ({fanTarget} RPM flat). No B6/E0/pump writes.");
                Console.WriteLine("Monitor CPU + fan/pump RPM each second for 10 seconds, then restore original fan curve/mode and verify readback.");
                Console.WriteLine("Before writes: read-only CPU preflight needs five sub-65C samples within a 3C range, with a 20-second ceiling. No stable window means no writes.");
                if (operation == "fan-transition-test")
                {
                    Console.WriteLine("Separate 1500-only diagnostic after captured GCC E5/E6 verification. Prior dip is unresolved; 950-RPM abort remains. Ordinary fan-test >=1500 and all 2000/2400 live tests stay blocked.");
                    Console.WriteLine("Success also requires all final three RPM readings within 15% of 1500 and at least 100 RPM above baseline. No averaging or hidden transition samples.");
                }
                if (!liveTest)
                {
                    string approvalFlag = operation == "fan-transition-test" ? "--approve-live-fan-transition-test" : "--approve-live-fan-test";
                    Console.WriteLine($"READ-ONLY PLAN. Explicit approval and {approvalFlag} required to run."); break;
                }
                if (operation == "fan-transition-test")
                {
                    Record(new { kind = "reviewed-transition-test", timestamp = DateTimeOffset.UtcNow, targetRpm = 1500,
                        evidence = "gcc-custom-20261205T143641Z.pcap", ordinaryHigherTargetBlockRemains = true });
                    FanTest.RunReviewedTransition(session, configuration, cpu!, stop.Token, Record, checkObserver);
                }
                else FanTest.Run(session, configuration, cpu!, stop.Token, Record, fanTarget, checkObserver);
                break;
            }
            if (operation == "pump-test")
            {
                Console.WriteLine("Plan: 99 E5 02 04 (pump Turbo), monitor 10 samples with 12-second ceiling, then 99 E5 02 00 (original Balanced). No E6/E0/B6/fan writes.");
                Console.WriteLine("Baseline pump is already near 3000 RPM: mode readback may change without a measurable RPM increase; that does not prove variable pump-speed control.");
                if (!liveTest) { Console.WriteLine("READ-ONLY PLAN. Separate explicit pump approval and --approve-live-pump-test required."); break; }
                PumpTest.Run(session, configuration, cpu!, stop.Token, Record, checkObserver, requireSettledResponse: true);
                RemainingControlTest.ObserveRestoration(session, configuration, cpu!, stop.Token, Record, checkObserver!);
                break;
            }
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
