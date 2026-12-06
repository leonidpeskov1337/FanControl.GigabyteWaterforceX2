namespace FanControl.GigabyteWaterforce.Telemetry;

// Process-scoped opt-in for an attended diagnostic. Never changes FanControl configuration.
public static class X2BenchObserver
{
    public const string EnvironmentVariable = "FANCONTROL_WATERFORCE_X2_BENCH_TOKEN";
    private static string Name(Guid token) => @"Local\FanControl.GigabyteWaterforce.X2.Bench." + token.ToString("D");

    public static Guid? RequestedToken()
    {
        string? value = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrEmpty(value)) return null;
        return ParseToken(value);
    }

    public static Guid ParseToken(string value)
    {
        if (!Guid.TryParseExact(value, "D", out var token) || token == Guid.Empty)
            throw new ArgumentException("Bench token must be a nonempty GUID in D format.");
        return token;
    }

    public static EventWaitHandle Publish(Guid token)
    {
        if (token == Guid.Empty) throw new ArgumentException("Empty bench token.");
        var acknowledgement = new EventWaitHandle(false, EventResetMode.ManualReset, Name(token), out bool created);
        if (!created) { acknowledgement.Dispose(); throw new IOException("Bench acknowledgement already exists; use a new token."); }
        acknowledgement.Set();
        return acknowledgement;
    }

    public static void RequirePaused(Guid token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Bench observer requires Windows.");
        if (token == Guid.Empty) throw new ArgumentException("Empty bench token.");
        try
        {
            using var acknowledgement = EventWaitHandle.OpenExisting(Name(token));
            if (!acknowledgement.WaitOne(0)) throw new IOException("Plugin bench acknowledgement is not active.");
        }
        catch (WaitHandleCannotBeOpenedException ex)
        { throw new IOException("FanControl plugin has not acknowledged paused X II HID access. No live test is permitted.", ex); }
    }
}
