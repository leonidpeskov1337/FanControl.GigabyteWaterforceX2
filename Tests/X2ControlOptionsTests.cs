using FanControl.GigabyteWaterforce.Runtime;
using Xunit;

namespace FanControl.GigabyteWaterforce.Tests;

public class X2ControlOptionsTests
{
    [Fact]
    public void MissingOptionsDefaultToMonitoringWithoutCreatingAFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "waterforce-" + Guid.NewGuid() + ".json");
        var options = X2ControlOptions.ReadOrDisabled(path, out string? warning);
        Assert.False(options.EnableExperimentalX2Controls); Assert.Null(warning); Assert.False(File.Exists(path));
    }
    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"EnableExperimentalX2Controls\":true}", true)]
    [InlineData("{\"EnableExperimentalX2Controls\":false}", false)]
    public void OnlyAnExplicitBooleanOptInEnablesControls(string json, bool enabled)
    {
        string path = Path.GetTempFileName();
        try { File.WriteAllText(path, json); Assert.Equal(enabled, X2ControlOptions.ReadOrDisabled(path, out var warning).EnableExperimentalX2Controls); Assert.Null(warning); }
        finally { File.Delete(path); }
    }
    [Theory]
    [InlineData("not json")] [InlineData("null")]
    [InlineData("{\"EnableExperimentalX2Controls\":\"true\"}")]
    [InlineData("{\"enableExperimentalX2Controls\":true}")]
    [InlineData("{\"EnableExperimentalX2Controls\":true,\"unexpected\":1}")]
    public void MalformedOrUnknownOptionsFailClosed(string json)
    {
        string path = Path.GetTempFileName();
        try { File.WriteAllText(path, json); Assert.False(X2ControlOptions.ReadOrDisabled(path, out var warning).EnableExperimentalX2Controls); Assert.NotNull(warning); }
        finally { File.Delete(path); }
    }
    [Fact]
    public void OversizeOptionsFailClosed()
    {
        string path = Path.GetTempFileName();
        try { File.WriteAllText(path, new string(' ', 4097)); Assert.False(X2ControlOptions.ReadOrDisabled(path, out var warning).EnableExperimentalX2Controls); Assert.Contains("4096", warning); }
        finally { File.Delete(path); }
    }
}
