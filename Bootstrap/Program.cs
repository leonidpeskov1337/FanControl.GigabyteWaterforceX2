using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FanControl.GigabyteWaterforce.Setup;
using FanControl.GigabyteWaterforce.Telemetry;

if (args.Length != 6 || args[0] != "--complete-setup")
{ Console.WriteLine("Automatic FanControl preset setup companion. Invoked by the plugin during first setup."); return; }
string hostExe = Path.GetFullPath(args[2]), profilePath = Path.GetFullPath(args[3]);
string resultPath = Path.Combine(AppContext.BaseDirectory, "setup-result.json");
string? backup = null, optionsPath = null, writtenProfileHash = null, writtenOptionsHash = null;
bool hostStopped = false;
string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
void State(string phase, string? error = null) => File.WriteAllText(resultPath, JsonSerializer.Serialize(new { phase, error, backup, profilePath, time = DateTimeOffset.UtcNow }));
void StartHost() { using var restarted = Process.Start(new ProcessStartInfo(hostExe) { WorkingDirectory = Path.GetDirectoryName(hostExe), UseShellExecute = false, CreateNoWindow = true }); }
void Rollback(string target, string source, string expected)
{
    if (Hash(target) != expected) throw new IOException("Configuration changed externally; automatic rollback will not overwrite it.");
    string temporary = target + ".rollback-" + Guid.NewGuid().ToString("N"); File.Copy(source, temporary); File.Move(temporary, target, true);
}
try
{
    using var gate = new Mutex(false, "Local.FanControl.GigabyteWaterforce.PresetSetup");
    if (!gate.WaitOne(0)) return;
    using var parent = Process.GetProcessById(int.Parse(args[1]));
    if (!string.Equals(parent.MainModule?.FileName, hostExe, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(hostExe) != "FanControl.exe") throw new InvalidOperationException("Unexpected host process.");
    if (Path.GetFileName(profilePath) != args[5] || Path.GetExtension(profilePath) != ".json") throw new InvalidOperationException("Unexpected active profile path.");
    string hostDirectory = Path.GetDirectoryName(hostExe)!;
    optionsPath = Path.Combine(hostDirectory, "Plugins", "FanControl.GigabyteWaterforce.json");
    var options = JsonNode.Parse(File.ReadAllText(optionsPath))!.AsObject();
    if (options["ControlContract"]?.GetValue<string>() != X2ProfileSetup.RequiredControlContract || options["EnableExperimentalX2Controls"]?.GetValue<bool>() != true) throw new InvalidOperationException("V2 control contract is not opted in.");
    State("waiting-for-cpu-source"); // Also tests permission before asking the host to exit.
    string cpu = args[4];
    if (cpu == "auto")
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var reader = new FanControlIpcReader(hostDirectory, "/amdcpu/0/temperature/2");
        while (true)
        {
            try { cpu = CpuSourceSelection.Select(reader.ReadSensors(limit.Token)); break; }
            catch (Exception) when (!limit.IsCancellationRequested && !parent.HasExited) { if (limit.Token.WaitHandle.WaitOne(500)) limit.Token.ThrowIfCancellationRequested(); }
        }
    }
    var initial = JsonNode.Parse(File.ReadAllText(profilePath))!.AsObject();
    bool migration = options["SetupSchemaVersion"]?.GetValue<int>() != 2;
    X2ProfileSetup.PrepareForRuntime(initial, cpu, migration);
    State("requesting-graceful-exit");
    using (var request = Process.Start(new ProcessStartInfo(hostExe, "--exit") { UseShellExecute = false, CreateNoWindow = true })) { }
    if (!parent.WaitForExit(12000)) throw new IOException("FanControl did not close gracefully; no profile change or forced kill.");
    hostStopped = true;
    byte[] original = File.ReadAllBytes(profilePath);
    var prepared = X2ProfileSetup.PrepareForRuntime(JsonNode.Parse(original)!.AsObject(), cpu, migration);
    string run = DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
    backup = Path.Combine(AppContext.BaseDirectory, "Backups", run); Directory.CreateDirectory(backup);
    File.WriteAllBytes(Path.Combine(backup, "profile-before.json"), original); File.Copy(optionsPath, Path.Combine(backup, "plugin-options-before.json"));
    if (Hash(profilePath) != Convert.ToHexString(SHA256.HashData(original))) throw new IOException("Profile changed during automatic preparation.");
    string temporary = profilePath + ".waterforce-" + run + ".tmp";
    File.WriteAllText(temporary, prepared.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    File.Replace(temporary, profilePath, Path.Combine(backup, "profile-before-replace.json")); writtenProfileHash = Hash(profilePath);
    options["SetupSchemaVersion"] = 2; options["CpuSensorId"] = cpu; options["HostDirectory"] = hostDirectory;
    temporary = optionsPath + ".waterforce-" + run + ".tmp";
    File.WriteAllText(temporary, options.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    File.Replace(temporary, optionsPath, Path.Combine(backup, "options-before-replace.json")); writtenOptionsHash = Hash(optionsPath);
    State("profiles-prepared"); StartHost(); State("complete"); gate.ReleaseMutex();
}
catch (Exception ex)
{
    string error = ex.Message;
    try
    {
        if (backup is not null)
        {
            if (writtenProfileHash is not null) Rollback(profilePath, Path.Combine(backup, "profile-before.json"), writtenProfileHash);
            if (writtenOptionsHash is not null && optionsPath is not null) Rollback(optionsPath, Path.Combine(backup, "plugin-options-before.json"), writtenOptionsHash);
        }
    }
    catch (Exception recovery) { error += "; rollback: " + recovery.Message; }
    State("failed", error); if (hostStopped) StartHost(); Environment.ExitCode = 1;
}
