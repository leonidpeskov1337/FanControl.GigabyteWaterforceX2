using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using FanControl.GigabyteWaterforce.Protocol;

namespace FanControl.GigabyteWaterforce.Telemetry;

public sealed record CpuSnapshot(CpuMeasurement Temperature, float ClockMhz, float Utilization, ushort PowerWatts);
public sealed record FanControlSensorReading(string Identifier, string Name, float? Value);

/// <summary>Optional adapter to FanControl 287's public sensor RPC. No control RPCs or additional hardware reader.</summary>
public sealed class FanControlIpcReader
{
    private readonly string _sensorId;
    private readonly string _cpuRoot;
    private readonly object _client;
    private readonly object _request;
    private readonly MethodInfo _read;
    private string? _fingerprint;
    private long _lastChange;

    public FanControlIpcReader(string directory, string cpuSensorId)
    {
        if (!cpuSensorId.StartsWith("/amdcpu/", StringComparison.Ordinal)
            && !cpuSensorId.StartsWith("/intelcpu/", StringComparison.Ordinal))
            throw new ArgumentException("Select an explicit CPU temperature sensor ID.");
        int temperatureSegment = cpuSensorId.IndexOf("/temperature/", StringComparison.Ordinal);
        if (temperatureSegment < 0) throw new ArgumentException("Not a CPU temperature identifier.");
        _sensorId = cpuSensorId; _cpuRoot = cpuSensorId[..temperatureSegment];
        foreach (string file in new[] { "Google.Protobuf.dll", "Grpc.Core.Api.dll", "GrpcDotNetNamedPipes.dll", "FanControl.IPC.dll" })
        {
            if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == Path.GetFileNameWithoutExtension(file)))
                AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(directory, file)));
        }
        var ipc = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "FanControl.IPC");
        _client = ipc.GetType("FanControl.IPC.IPCFactory", true)!.GetMethod("GetSensorClient")!.Invoke(null, null)!;
        _request = Activator.CreateInstance(ipc.GetType("GetAllSensorsRequest", true)!)!;
        _read = _client.GetType().GetMethods().Single(m => m.Name == "GetAllSensors" && m.GetParameters().Length == 4);
    }

    public IReadOnlyList<FanControlSensorReading> ReadSensors(CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        object reply;
        try { reply = _read.Invoke(_client, new object?[] { _request, null, DateTime.UtcNow.AddMilliseconds(750), cancellation })!; }
        catch (TargetInvocationException ex) { throw new IOException("FanControl sensor RPC failed.", ex.InnerException ?? ex); }
        var readings = new List<FanControlSensorReading>();
        foreach (object sensor in (IEnumerable)reply.GetType().GetProperty("Sensors")!.GetValue(reply)!)
        {
            string id = (string)sensor.GetType().GetProperty("Identifier")!.GetValue(sensor)!;
            string name = sensor.GetType().GetProperty("Name")?.GetValue(sensor) as string ?? id;
            var value = sensor.GetType().GetProperty("Value")!.GetValue(sensor);
            float? number = null;
            if (value is not null && value.GetType().GetProperty("HasValue")?.GetValue(value) is true)
            {
                float raw = (float)value.GetType().GetProperty("Value")!.GetValue(value)!;
                if (float.IsFinite(raw)) number = raw;
            }
            readings.Add(new(id, name, number));
        }
        cancellation.ThrowIfCancellationRequested();
        return readings;
    }

    public CpuSnapshot Read(CancellationToken cancellation = default)
    {
        var values = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var sensor in ReadSensors(cancellation))
            if (sensor.Identifier.StartsWith(_cpuRoot + "/", StringComparison.Ordinal) && sensor.Value.HasValue)
                values[sensor.Identifier] = sensor.Value.Value;
        float Required(string suffix) => values.TryGetValue(_cpuRoot + suffix, out float value) ? value
            : throw new IOException("Required live FanControl CPU sensor unavailable: " + _cpuRoot + suffix);
        if (!values.TryGetValue(_sensorId, out float celsius) || celsius <= 0 || celsius > 110)
            throw new IOException("Selected CPU temperature is unavailable or invalid.");
        float clock = Required("/clock/1"), utilization = Required("/load/0"), power = Required("/power/0");
        if (clock < 0 || clock > 10000 || utilization < 0 || utilization > 100 || power < 0 || power > ushort.MaxValue)
            throw new IOException("Invalid CPU sensor metrics.");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string fingerprint = FormattableString.Invariant($"{celsius:R}/{clock:R}/{utilization:R}/{power:R}");
        if (fingerprint != _fingerprint) { _fingerprint = fingerprint; _lastChange = Stopwatch.GetTimestamp(); }
        if (Stopwatch.GetElapsedTime(_lastChange) > TimeSpan.FromSeconds(10))
            throw new IOException("CPU RPC values unchanged for 10 seconds; freshness cannot be established.");
        // IPC has no acquisition timestamp. This is reception time, not proof of hardware sample freshness.
        return new(new(celsius, now, _sensorId), clock, utilization, (ushort)MathF.Round(power));
    }
}
