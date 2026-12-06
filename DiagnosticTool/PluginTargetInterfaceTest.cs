using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using FanControl.Plugins;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using HidSharp;

internal static class PluginTargetInterfaceTest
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
        record(new { kind = "plugin-target-interface-candidate", timestamp = DateTimeOffset.UtcNow,
            path = plugin.GetType().Assembly.Location,
            sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))),
            settingsSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.ChangeExtension(path, ".json")))),
            moduleId = plugin.GetType().Assembly.ManifestModule.ModuleVersionId });
        X2Configuration? original = null;
        bool initialized = false;
        Exception? failure = null; bool allowZero = false; float? stopBaseline = null;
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
            record(new { kind = "plugin-target-interface-sample", timestamp = DateTimeOffset.UtcNow, cpu = temperature, rpm, snapshot,
                controls = container.ControlSensors.Select(s => new { s.Id, s.Name, s.Value }).ToArray() });
            if (Flag(snapshot, "ControlsFaulted")) throw new IOException("Candidate faulted: " + snapshot.GetProperty("Error").GetString());
            if (temperature.Temperature.Celsius > 75) throw new InvalidOperationException("CPU exceeds75C during plugin-target-interface test.");
            if(allowZero&&(temperature.Temperature.Celsius>=60||stopBaseline.HasValue&&temperature.Temperature.Celsius>stopBaseline.Value+5))throw new IOException("CPU headroom lost during fan stop/restart; close candidate and restore.");
            if (rpm is not null && (rpm.Pump is < 2500 or > 3300 || rpm.Fan > 2640 || !allowZero && rpm.Fan < 750))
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
            record(new { kind = "plugin-target-interface-baseline", timestamp = DateTimeOffset.UtcNow, baseline.Cpu, baseline.Rpm });

            void Observe(string phase, Func<Frame, bool> response, int seconds, int consecutive, int minimumFan = 950)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                limit.CancelAfter(TimeSpan.FromSeconds(seconds)); int matches = 0;
                while (true)
                {
                    var frame = Read(limit.Token);
                    if (frame.Rpm is null || !Flag(frame.Snapshot, "ControlsReady")) throw new IOException("Live candidate RPM/control availability lost.");
                    if (frame.Rpm!.Fan < minimumFan) throw new InvalidOperationException("Fan below the phase's conservative floor.");
                    var faults = allowZero ? Array.Empty<string>() : CoolingTestSafety.RunFaults(baseline.Cpu, baseline.Rpm!, frame.Cpu, frame.Rpm!, 0, 3300, 2640);
                    if (faults.Length > 0) throw new InvalidOperationException("Plugin-interface abort: " + string.Join("; ", faults));
                    matches = response(frame) ? matches + 1 : 0;
                    if (matches >= consecutive)
                    {
                        record(new { kind = "plugin-target-interface-phase-verified", timestamp = DateTimeOffset.UtcNow, phase, consecutive, frame.Cpu, frame.Rpm, frame.Snapshot });
                        break;
                    }
                    Wait(limit.Token);
                }
            }
            static bool Modes(Frame frame, int fanMode, int pumpMode) => Number(frame.Snapshot, "ObservedFanMode") == fanMode && Number(frame.Snapshot, "ObservedPumpMode") == pumpMode;
            static bool FanDemand(Frame frame, float percent) => Number(frame.Snapshot, "FanRequestPercent") is float value && Math.Abs(value - percent) < 0.1;

            if ((string?)plugin.GetType().GetProperty("ControlContract")?.GetValue(plugin) != "X2TargetRpmV2") throw new IOException("Expected V2 target contract.");
            fan.Set(78); pump.Set(78);
            Observe("fan78-pump78", f => FanDemand(f,78) && Number(f.Snapshot,"PumpRequestPercent")==78 && Modes(f,1,1) && f.Rpm!.Fan is >=1650 and <=2100 && f.Rpm!.Pump is >=2850 and <=3300,60,5,750);
            pump.Reset();
            Observe("pump-reset-fan-preserved",f=>FanDemand(f,78)&&Number(f.Snapshot,"PumpRequestPercent") is null&&Modes(f,1,0)&&f.Rpm!.Fan is >=1650 and <=2100&&f.Rpm!.Pump<=3100,30,3,750);
            fan.Set(100);pump.Set(100);
            Observe("fan100-pump100",f=>FanDemand(f,100)&&Number(f.Snapshot,"PumpRequestPercent")==100&&Modes(f,1,1)&&f.Rpm!.Fan is >=2160 and <=2640&&f.Rpm!.Pump>=3100,60,5,750);
            pump.Set(0);
            Observe("pump0-is2500-not-stop",f=>Number(f.Snapshot,"PumpRequestPercent")==0&&Modes(f,1,1)&&f.Rpm!.Pump is >=2500 and <=2800,30,5,750);
            var beforeStop=Read(cancellation);
            if(beforeStop.Cpu.Temperature.Celsius>=55)throw new IOException("CPU no longer below55C; stop phase not entered.");
            stopBaseline=beforeStop.Cpu.Temperature.Celsius;allowZero=true;fan.Set(0);
            Observe("fan0-stops",f=>FanDemand(f,0)&&Modes(f,7,1)&&f.Rpm!.Fan==0,30,5,0);
            fan.Set(1000/24f);
            Observe("restart1000",f=>FanDemand(f,1000/24f)&&Modes(f,1,1)&&f.Rpm!.Fan is >=850 and <=1175,45,5,0);
            allowZero=false;stopBaseline=null;
            pump.Set(50);
            Observe("pump50",f=>Number(f.Snapshot,"PumpRequestPercent")==50&&f.Rpm!.Pump is >=2700 and <=3100,30,3,750);
            fan.Reset();
            Observe("fan-reset-pump-preserved",f=>Number(f.Snapshot,"FanRequestPercent") is null&&Modes(f,6,1)&&f.Rpm!.Fan is >=1000 and <=1300,30,3,750);
            pump.Reset();
            Observe("both-reset-original",f=>Number(f.Snapshot,"FanRequestPercent") is null&&Number(f.Snapshot,"PumpRequestPercent") is null&&Modes(f,6,0)&&f.Rpm!.Fan is >=1000 and <=1300&&f.Rpm!.Pump<=3100,30,3,750);
        }
        catch (Exception ex) { failure = ex; record(new { kind = "plugin-target-interface-aborted", timestamp = DateTimeOffset.UtcNow, message = ex.Message }); }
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
        using (var session = new X2Session(new HidReportTransport(devices[0]),allowTargetRpmControls:true))
        {
            session.Report += (direction, bytes) => record(new { kind = "report", timestamp = DateTimeOffset.UtcNow, direction, length = bytes.Length, hex = Convert.ToHexString(bytes) });
            var restored = session.ReadConfiguration();
            if(failure is not null&&original is not null)
            {
                var now=cpu.Read(cancellation);CoolingTestSafety.ValidateCpu(now);
                if(now.Temperature.Celsius>=65)throw new IOException("Candidate failed and CPU is not cool enough for original-quiet rollback; native Turbo remains safe.");
                // This is the single known-profile rollback after the candidate has released HID, not a control retry.
                session.WriteCoolingBatch(new(2,0),WaterforceX2Protocol.SetTargetMode(new(2,0),CoolingChannel.Fan,original.FanMode),WaterforceX2Protocol.SetCurve(new(2,0),CoolingChannel.Fan,original.FanCurve),
                    WaterforceX2Protocol.SetTargetMode(new(2,0),CoolingChannel.Pump,original.PumpMode),WaterforceX2Protocol.SetCurve(new(2,0),CoolingChannel.Pump,original.PumpCurve));
                restored=session.ReadConfiguration();
                RemainingControlTest.ObserveRestoration(session,original,cpu,cancellation,record,()=>X2BenchObserver.RequirePaused(benchToken));
            }
            CoolingTestSafety.ValidateOriginal(restored);
            record(new { kind = "plugin-target-interface-final-configuration", timestamp = DateTimeOffset.UtcNow, restored = true, configuration = restored });
        }
        if (failure is not null) throw new InvalidOperationException("Plugin-interface group ended: " + failure.Message, failure);
        record(new { kind = "plugin-target-interface-complete", timestamp = DateTimeOffset.UtcNow });
    }
}
