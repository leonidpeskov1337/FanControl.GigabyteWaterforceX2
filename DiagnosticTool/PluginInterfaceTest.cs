using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using FanControl.Plugins;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using HidSharp;

internal static class PluginInterfaceTest
{
    private sealed class Container : IPluginSensorsContainer
    {
        public List<IPluginControlSensor> ControlSensors { get; } = new();
        public List<IPluginSensor> FanSensors { get; } = new();
        public List<IPluginSensor> TempSensors { get; } = new();
    }
    private sealed class Logger(Action<object> record) : IPluginLogger
    {
        public void Log(string message) => record(new { kind = "candidate-plugin-log", timestamp = DateTimeOffset.UtcNow, message });
    }
    private sealed record Frame(CpuSnapshot Cpu, X2Rpm? Rpm, JsonElement Snapshot);

    private static IPlugin2 Create(string path, Action<object> record)
    {
        path = Path.GetFullPath(path);
        if (Path.GetFileName(path) != "FanControl.GigabyteWaterforce.dll") throw new ArgumentException("Expected the reviewed candidate plugin DLL.");
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var type = assembly.GetType("FanControl.GigabyteWaterforce.GigabyteWaterforcePlugin", true)!;
        if (type.GetProperty("X2Diagnostics") is null || type.GetProperty("WorkerRunning")?.PropertyType != typeof(bool))
            throw new NotSupportedException("Candidate lacks the cached host-test support API.");
        string? previous = Environment.GetEnvironmentVariable(X2BenchObserver.EnvironmentVariable);
        try
        {
            // Only the separate installed FanControl process is paused; the candidate needs its own HID worker.
            Environment.SetEnvironmentVariable(X2BenchObserver.EnvironmentVariable, null);
            return (IPlugin2)type.GetConstructor(new[] { typeof(IPluginLogger) })!.Invoke(new object[] { new Logger(record) });
        }
        finally { Environment.SetEnvironmentVariable(X2BenchObserver.EnvironmentVariable, previous); }
    }

    public static void CheckApi(string path, Action<object> record)
    {
        var plugin = Create(path, record);
        if (WorkerRunning(plugin)) throw new InvalidOperationException("Construction unexpectedly started a worker.");
        record(new { kind = "plugin-api-check", timestamp = DateTimeOffset.UtcNow, name = plugin.Name,
            assembly = plugin.GetType().Assembly.Location, workerRunning = false, hardwareInitialized = false });
        plugin.Close(); // Initialize/Load are deliberately not called: no discovery, connection or write.
    }
    private static bool WorkerRunning(IPlugin2 plugin) => (bool)plugin.GetType().GetProperty("WorkerRunning")!.GetValue(plugin)!;
    private static JsonElement Snapshot(IPlugin2 plugin) => JsonSerializer.SerializeToElement(
        plugin.GetType().GetProperty("X2Diagnostics")!.GetValue(plugin) ?? throw new IOException("Candidate has no X II diagnostic snapshot."));
    private static bool Flag(JsonElement snapshot, string name) => snapshot.GetProperty(name).GetBoolean();
    private static float? Number(JsonElement snapshot, string name) => snapshot.GetProperty(name).ValueKind == JsonValueKind.Null ? null : snapshot.GetProperty(name).GetSingle();

    public static void Run(string path, FanControlIpcReader cpu, Guid benchToken, CancellationToken cancellation, Action<object> record)
    {
        var plugin = Create(path, record); var container = new Container();
        record(new { kind = "plugin-interface-candidate", timestamp = DateTimeOffset.UtcNow,
            path = plugin.GetType().Assembly.Location,
            sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))),
            settingsSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.ChangeExtension(path, ".json")))),
            moduleId = plugin.GetType().Assembly.ManifestModule.ModuleVersionId });
        X2Configuration? original = null;
        bool initialized = false;
        Exception? failure = null;
        Frame Read(CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); X2BenchObserver.RequirePaused(benchToken); CoolingTestSafety.EnsureNoCompetingControllers();
            var temperature = cpu.Read(token); CoolingTestSafety.ValidateCpu(temperature);
            plugin.Update();
            foreach (var sensor in container.FanSensors.Concat<IPluginSensor>(container.ControlSensors)) sensor.Update();
            var snapshot = Snapshot(plugin);
            float? fan = container.FanSensors.Single(s => s.Id == "GigabyteWaterforce/FanRpm").Value;
            float? pump = container.FanSensors.Single(s => s.Id == "GigabyteWaterforce/PumpRpm").Value;
            X2Rpm? rpm = fan.HasValue && pump.HasValue && float.IsFinite(fan.Value) && float.IsFinite(pump.Value)
                ? new(checked((int)fan.Value), checked((int)pump.Value)) : null;
            record(new { kind = "plugin-interface-sample", timestamp = DateTimeOffset.UtcNow, cpu = temperature, rpm, snapshot,
                controls = container.ControlSensors.Select(s => new { s.Id, s.Name, s.Value }).ToArray() });
            if (Flag(snapshot, "ControlsFaulted")) throw new IOException("Candidate faulted: " + snapshot.GetProperty("Error").GetString());
            if (temperature.Temperature.Celsius > 75) throw new InvalidOperationException("CPU exceeds75C during plugin-interface test.");
            if (rpm is not null && (rpm.Pump is < 2500 or > 3300 || rpm.Fan is < 750 or > 2640))
                throw new InvalidOperationException("RPM outside absolute safety window during plugin startup/observation.");
            return new(temperature, rpm, snapshot);
        }
        void Wait(CancellationToken token) { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); }
        try
        {
            X2BenchObserver.RequirePaused(benchToken); CoolingTestSafety.EnsureNoCompetingControllers();
            initialized = true; plugin.Initialize(); plugin.Load(container);
            if (container.ControlSensors.Count != 2 || container.TempSensors.Count != 0 || container.FanSensors.Count != 2)
                throw new InvalidOperationException("Expected exactly two X II RPM sensors, two opted-in controls and no temperature sensor.");
            var fan = container.ControlSensors.Single(s => s.Id == "GigabyteWaterforce/X2FanTarget");
            var pump = container.ControlSensors.Single(s => s.Id == "GigabyteWaterforce/X2PumpPreset");
            Frame? first = null;
            using (var ready = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                ready.CancelAfter(TimeSpan.FromSeconds(20));
                while (true)
                {
                    var frame = Read(ready.Token);
                    if (Flag(frame.Snapshot, "ControlsReady") && frame.Rpm is not null) { first = frame; break; }
                    Wait(ready.Token);
                }
                original = first.Snapshot.GetProperty("OriginalConfiguration").Deserialize<X2Configuration>()!;
                CoolingTestSafety.ValidateOriginal(original);
            }
            Frame latest = first!;
            using (var stable = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                stable.CancelAfter(TimeSpan.FromSeconds(20));
                CoolingTestSafety.WaitForStableCpu(() => { latest = Read(stable.Token); return latest.Cpu; }, stable.Token, record, Wait);
            }
            var baseline = latest;
            if (baseline.Rpm is null || baseline.Rpm!.Fan is < 1000 or > 1300 || baseline.Rpm!.Pump is < 2500 or > 3100)
                throw new InvalidOperationException("Plugin-interface baseline outside fan1000..1300 and pump2500..3100 range.");
            record(new { kind = "plugin-interface-baseline", timestamp = DateTimeOffset.UtcNow, baseline.Cpu, baseline.Rpm });

            void Observe(string phase, Func<Frame, bool> response, int seconds, int consecutive, int minimumFan = 950)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                limit.CancelAfter(TimeSpan.FromSeconds(seconds)); int matches = 0;
                while (true)
                {
                    var frame = Read(limit.Token);
                    if (frame.Rpm is null || !Flag(frame.Snapshot, "ControlsReady")) throw new IOException("Live candidate RPM/control availability lost.");
                    if (frame.Rpm!.Fan < minimumFan) throw new InvalidOperationException("Fan below the phase's conservative floor.");
                    var faults = CoolingTestSafety.RunFaults(baseline.Cpu, baseline.Rpm!, frame.Cpu, frame.Rpm!, 0.95, 3300, 2640);
                    if (faults.Length > 0) throw new InvalidOperationException("Plugin-interface abort: " + string.Join("; ", faults));
                    matches = response(frame) ? matches + 1 : 0;
                    if (matches >= consecutive)
                    {
                        record(new { kind = "plugin-interface-phase-verified", timestamp = DateTimeOffset.UtcNow, phase, consecutive, frame.Cpu, frame.Rpm, frame.Snapshot });
                        break;
                    }
                    Wait(limit.Token);
                }
            }
            static bool Modes(Frame frame, int fanMode, int pumpMode) => Number(frame.Snapshot, "ObservedFanMode") == fanMode && Number(frame.Snapshot, "ObservedPumpMode") == pumpMode;
            static bool FanDemand(Frame frame, float percent) => Number(frame.Snapshot, "FanRequestPercent") is float value && Math.Abs(value - percent) < 0.1;

            fan.Set(78); pump.Set(78);
            record(new { kind = "plugin-interface-request", timestamp = DateTimeOffset.UtcNow, fanPercent = 78, pumpPercent = 78 });
            Observe("fan78-pumpTurbo", frame => FanDemand(frame, 1100 / 14f) && Number(frame.Snapshot, "PumpRequestPercent") == 100
                && Modes(frame, 1, 4) && frame.Rpm!.Fan is >= 1890 and <= 2310 && frame.Rpm!.Pump >= baseline.Rpm!.Pump + 100, 60, 10);
            pump.Reset();
            Observe("pump-reset-fan-preserved", frame => FanDemand(frame, 1100 / 14f) && Number(frame.Snapshot, "PumpRequestPercent") is null
                && Modes(frame, 1, 0) && frame.Rpm!.Fan is >= 1890 and <= 2310 && frame.Rpm!.Pump <= 3100, 20, 3);
            fan.Set(100);
            Observe("fan100", frame => FanDemand(frame, 100) && Modes(frame, 1, 0) && frame.Rpm!.Fan is >= 2160 and <= 2640, 60, 10);
            fan.Set(0); // Maps to1000 RPM, not fan stop. Low-target phase uses the prior750-RPM low-point guard.
            Observe("fan0-is1000rpm", frame => FanDemand(frame, 0) && Modes(frame, 1, 0) && frame.Rpm!.Fan is >= 850 and <= 1150, 60, 10, minimumFan: 750);
            fan.Reset();
            Observe("fan-reset-original", frame => Number(frame.Snapshot, "FanRequestPercent") is null && Number(frame.Snapshot, "PumpRequestPercent") is null
                && Modes(frame, 6, 0) && frame.Rpm!.Fan is >= 1000 and <= 1300 && frame.Rpm!.Pump <= 3100, 20, 3, minimumFan: 750);
        }
        catch (Exception ex) { failure = ex; record(new { kind = "plugin-interface-aborted", timestamp = DateTimeOffset.UtcNow, message = ex.Message }); }
        finally
        {
            if (initialized) plugin.Close();
            var shutdown = System.Diagnostics.Stopwatch.StartNew();
            while (WorkerRunning(plugin) && shutdown.Elapsed < TimeSpan.FromSeconds(2)) Thread.Sleep(100);
            if (WorkerRunning(plugin)) throw new IOException("Candidate worker has not released HID; no competing readback permitted.");
        }
        // Candidate Close restored and released its handle. The installed FanControl observer remains paused.
        X2BenchObserver.RequirePaused(benchToken); CoolingTestSafety.EnsureNoCompetingControllers();
        var devices = DeviceList.Local.GetHidDevices(0x0414, 0x7A5E).ToArray();
        if (devices.Length != 1) throw new IOException("Expected exactly one cooler for final read-only inspection.");
        using (var session = new X2Session(new HidReportTransport(devices[0])))
        {
            session.Report += (direction, bytes) => record(new { kind = "report", timestamp = DateTimeOffset.UtcNow, direction, length = bytes.Length, hex = Convert.ToHexString(bytes) });
            var restored = session.ReadConfiguration(); CoolingTestSafety.ValidateOriginal(restored);
            record(new { kind = "plugin-interface-final-configuration", timestamp = DateTimeOffset.UtcNow, restored = true, configuration = restored });
        }
        if (failure is not null) throw new InvalidOperationException("Plugin-interface group ended: " + failure.Message, failure);
        record(new { kind = "plugin-interface-complete", timestamp = DateTimeOffset.UtcNow });
    }
}
