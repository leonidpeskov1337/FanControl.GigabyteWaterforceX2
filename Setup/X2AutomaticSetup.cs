using System.Diagnostics;
using System.Text.Json.Nodes;
using FanControl.GigabyteWaterforce.Runtime;
namespace FanControl.GigabyteWaterforce.Setup;
internal static class X2AutomaticSetup
{
    public static bool ScheduleIfRequired(X2ControlOptions options, Action<string> log)
    {
        if (!options.EnableExperimentalX2Controls || !options.UseTargetRpm || !string.Equals(Path.GetFileName(Environment.ProcessPath), "FanControl.exe", StringComparison.OrdinalIgnoreCase)) return false;
        string hostDirectory = AppContext.BaseDirectory;
        var cache = JsonNode.Parse(File.ReadAllText(Path.Combine(hostDirectory, "Configurations", "CACHE")))!;
        string name = cache["CurrentConfigFileName"]?.GetValue<string>() ?? throw new IOException("Current FanControl profile not identified.");
        if (Path.GetFileName(name) != name || Path.GetExtension(name) != ".json") throw new IOException("Active profile name is invalid.");
        string directory = cache["CustomConfigFolder"]?.GetValue<string>() ?? Path.Combine(hostDirectory, "Configurations");
        string profilePath = Path.GetFullPath(Path.Combine(directory, name));
        var profile = JsonNode.Parse(File.ReadAllText(profilePath))!;
        var curves = profile["FanControl"]?["FanCurves"]?.AsArray();
        var controls = profile["FanControl"]?["Controls"]?.AsArray();
        bool configured = options.SetupSchemaVersion == 2 && curves is not null && controls is not null &&
            Protocol.X2PresetPlan.Presets.All(p => curves.Count(c => c?["Name"]?.GetValue<string>() == X2ProfileSetup.CurvePrefix + p.Name) == 1) &&
            new[] { (X2ProfileSetup.FanId, "GigabyteWaterforce/GigabyteWaterforce/FanRpm"), (X2ProfileSetup.PumpId, "GigabyteWaterforce/GigabyteWaterforce/PumpRpm") }.All(pair =>
                controls.Count(c => c?["Identifier"]?.GetValue<string>() == pair.Item1 && c?["PairedFanSensor"]?["Identifier"]?.GetValue<string>() == pair.Item2) == 1);
        if (configured) return false;
        using var current = Process.GetCurrentProcess();
        if (DateTime.UtcNow - current.StartTime.ToUniversalTime() > TimeSpan.FromSeconds(30)) throw new IOException("Automatic preset setup deferred until application startup to preserve in-memory edits.");
        string helper = Path.Combine(Path.GetDirectoryName(typeof(X2AutomaticSetup).Assembly.Location)!, "GigabyteWaterforce.Setup", "FanControl.GigabyteWaterforce.Bootstrap.dll");
        if (!File.Exists(helper)) throw new IOException("Automatic setup companion is missing; controls remain inactive.");
        string result = Path.Combine(Path.GetDirectoryName(helper)!, "setup-result.json");
        if (File.Exists(result) && DateTime.UtcNow - File.GetLastWriteTimeUtc(result) < TimeSpan.FromMinutes(1) && JsonNode.Parse(File.ReadAllText(result))?["phase"]?.GetValue<string>() == "failed") throw new IOException("Automatic setup failed recently; restart loop prevented. See setup-result.json.");
        string dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        var start = new ProcessStartInfo(dotnet) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = hostDirectory };
        foreach (string value in new[] { helper, "--complete-setup", Environment.ProcessId.ToString(), Path.Combine(hostDirectory, "FanControl.exe"), profilePath, options.CpuSensorId ?? "auto", name }) start.ArgumentList.Add(value);
        using var process = Process.Start(start) ?? throw new IOException("Automatic preset setup could not start.");
        log("Automatic preset setup started; this first load remains inactive until backed-up profile preparation and graceful restart finish."); return true;
    }
}
