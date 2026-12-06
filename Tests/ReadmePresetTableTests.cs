using System.Text.RegularExpressions;
using FanControl.GigabyteWaterforce.Protocol;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

/// <summary>The README preset table is the one human-readable copy of the preset values; it must match the code.</summary>
public class ReadmePresetTableTests
{
    private static readonly int[] Temperatures = { 0, 30, 50, 65 };

    [Fact]
    public void ReadmeTableMatchesPresetPlan()
    {
        var rows = ReadTable();
        Assert.Equal(X2PresetPlan.Presets.Count, rows.Count);
        foreach (var preset in X2PresetPlan.Presets)
        {
            string name = preset.Name.Replace(" - ", " ");
            Assert.True(rows.TryGetValue(name, out var cells), $"README has no row for '{name}'.");
            var expected = Temperatures.Select(t => X2PresetPlan.EvaluateTarget(preset, t))
                .Select(rpm => rpm == 0 ? "stop" : rpm.ToString()).ToArray();
            Assert.Equal(expected, cells);
        }
    }

    private static Dictionary<string, string[]> ReadTable()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "README.md"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var rows = new Dictionary<string, string[]>();
        foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(dir!.FullName, "README.md")),
            @"^\| ((?:Fans|Pump) [A-Za-z ]+?) \| (\S+) \| (\S+) \| (\S+) \| (\S+) \|\s*$", RegexOptions.Multiline))
            rows[m.Groups[1].Value] = new[] { m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value };
        return rows;
    }
}
