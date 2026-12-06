using System.Text.Json;
using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Transport;
namespace FanControl.GigabyteWaterforce.Runtime;

/// <summary>
/// Remembers the user's real cooler configuration so a crash, hard exit or safety fallback that leaves the plugin's own
/// Turbo/Customized/ZeroRPM state behind is never mistaken for the original on the next start.
/// </summary>
internal static class X2BaselineStore
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FanControl.GigabyteWaterforce", "x2-baseline.json");
    private static bool IsPluginLeftover(CoolingMode mode) => mode is CoolingMode.Turbo or CoolingMode.Customized or CoolingMode.ZeroRpm;

    /// <summary>Returns the configuration to restore on release. A null path disables persistence.</summary>
    public static X2Configuration Choose(X2Configuration observed, string? path, Action<string>? trace = null)
    {
        if (path is null) return observed;
        bool leftover = IsPluginLeftover(observed.FanMode) || IsPluginLeftover(observed.PumpMode);
        try
        {
            if (leftover)
            {
                if (File.Exists(path) && new FileInfo(path).Length <= 8192
                    && JsonSerializer.Deserialize<X2Configuration>(File.ReadAllText(path)) is { } stored
                    && stored.Identity == observed.Identity && !IsPluginLeftover(stored.FanMode) && !IsPluginLeftover(stored.PumpMode))
                {
                    trace?.Invoke("Cooler was left in a plugin/safety state; restoring from the saved baseline instead.");
                    return stored;
                }
                trace?.Invoke("Cooler is in Turbo/Customized/Zero RPM and no saved baseline is available; that state will be treated as the baseline.");
                return observed;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(observed));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        { trace?.Invoke("Baseline store unavailable: " + ex.Message); }
        return observed;
    }
}
