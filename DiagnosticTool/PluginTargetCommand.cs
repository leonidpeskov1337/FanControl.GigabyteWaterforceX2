using System.Text.Json;
using FanControl.GigabyteWaterforce.Telemetry;
internal static class PluginTargetCommand
{
    public static void Run(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--approve-live-plugin-target-interface-test"){options.Add(args[i],"true");continue;}
            if(args[i] is not("--plugin-dll" or "--bench-token" or "--cpu-sensor" or "--fancontrol-directory" or "--log")||i+1>=args.Length)throw new ArgumentException("Unknown/incomplete target-interface option.");
            options.Add(args[i],args[++i]);
        }
        if(!options.ContainsKey("--approve-live-plugin-target-interface-test"))
        {Console.WriteLine("PLAN ONLY, no plugin initialization/HID: actual V2 callbacks fan78/pump78, independent pump reset,100/100,pump0=2500,fan0 stop below55C, restart1000, independent fan reset, both reset. Genuine CPU/RPM guard; original rollback; no E0/B6.");return;}
        foreach(string key in new[]{"--plugin-dll","--bench-token","--cpu-sensor","--log"})if(!options.ContainsKey(key))throw new ArgumentException("Required: "+key);
        var bench=X2BenchObserver.ParseToken(options["--bench-token"]);X2BenchObserver.RequirePaused(bench);
        using var output=new StreamWriter(new FileStream(options["--log"],FileMode.CreateNew,FileAccess.Write,FileShare.Read)){AutoFlush=true};
        void Record(object value){lock(output)output.WriteLine(JsonSerializer.Serialize(value));}
        using var stop=new CancellationTokenSource();ConsoleCancelEventHandler handler=(_,e)=>{e.Cancel=true;stop.Cancel();};Console.CancelKeyPress+=handler;
        try
        {
            var cpu=new FanControlIpcReader(options.GetValueOrDefault("--fancontrol-directory",@"C:\Program Files (x86)\FanControl"),options["--cpu-sensor"]);
            PluginTargetInterfaceTest.Run(options["--plugin-dll"],cpu,bench,stop.Token,Record);
        }
        catch(Exception ex){Record(new{kind="plugin-target-command-failed",timestamp=DateTimeOffset.UtcNow,message=ex.Message});Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}
        finally{Console.CancelKeyPress-=handler;}
    }
}
