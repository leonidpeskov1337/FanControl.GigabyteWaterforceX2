using FanControl.GigabyteWaterforce.Protocol;
using FanControl.GigabyteWaterforce.Runtime;
using FanControl.GigabyteWaterforce.Telemetry;
using FanControl.GigabyteWaterforce.Transport;
using Xunit;
namespace FanControl.GigabyteWaterforce.Tests;
public class X2TargetCoordinatorTests
{
    private static CpuSnapshot Cpu(float t=50)=>new(new(t,DateTimeOffset.UtcNow,"/amdcpu/0/temperature/2"),4000,5,30);
    private static void Steps(X2TargetCoordinator c,ControlRig r,ManualClock clock,int n){for(int i=0;i<n;i++){clock.Advance(TimeSpan.FromSeconds(1));c.Tick(r.Rpm);}}
    [Fact]
    public void ActualCallbacksQueueOnlyAndManualTargetsReachBothChannels()
    {
        var r=new ControlRig{PumpReadoutScale=1.07};using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();
        using var c=new X2TargetCoordinator(s,Fixture.Configuration,_=>Cpu(),clock,()=>{});
        c.RequestFan(78);c.RequestPump(78);Assert.Empty(r.Transport.Writes);
        Steps(c,r,clock,30);Assert.False(c.Faulted);Assert.Equal(1875,r.Target);Assert.Equal(2900,r.PumpTarget);
        Assert.Equal(78,c.FanRequestPercent);Assert.Equal(78,c.PumpRequestPercent);
    }
    [Fact]
    public void Cpu65RestartsZeroDemandWithoutWaitingForOldStopResponse()
    {
        var r=new ControlRig();using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();float t=64.999f;
        using var c=new X2TargetCoordinator(s,Fixture.Configuration,_=>Cpu(t),clock,()=>{});
        c.RequestFan(0);Steps(c,r,clock,4);Assert.Equal(7,r.FanMode);
        t=65;Steps(c,r,clock,10);Assert.False(c.Faulted);Assert.Equal(1,r.FanMode);Assert.Equal(1100,r.Target);
        Assert.DoesNotContain(r.CoolingWrites,w=>w[1]==0xE6&&w[3]==1&&w[5]==0&&w[6]==0);
    }
    [Fact]
    public void DemandChangedDuringCpuReadIsNotWrittenStale()
    {
        var r=new ControlRig();using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();
        X2TargetCoordinator? c=null;bool race=false;
        c=new X2TargetCoordinator(s,Fixture.Configuration,_=>{if(race){c!.RequestReset(CoolingChannel.Fan);c.RequestReset(CoolingChannel.Pump);}return Cpu();},clock,()=>{});
        using(c)
        {
            c.RequestFan(80);c.RequestPump(80);race=true;int before=r.CoolingWrites.Count();
            clock.Advance(TimeSpan.FromSeconds(1));c.Tick(r.Rpm);
            Assert.Equal(before,r.CoolingWrites.Count());Assert.False(c.Faulted);
        }
    }
    [Fact]
    public void CpuLossAfterControlRequestsSafeTurboOnceAndLatches()
    {
        var r=new ControlRig();using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();bool missing=false;
        using var c=new X2TargetCoordinator(s,Fixture.Configuration,_=>missing?throw new IOException("CPU lost"):Cpu(),clock,()=>{});
        c.RequestFan(80);Steps(c,r,clock,12);missing=true;Steps(c,r,clock,1);
        Assert.True(c.Faulted);Assert.Equal(4,r.FanMode);Assert.Equal(4,r.PumpMode);
        int count=r.Transport.Writes.Count;Steps(c,r,clock,5);Assert.Equal(count,r.Transport.Writes.Count);Assert.False(c.RequestPump(0));
    }
    [Fact]
    public void CpuStartupReadinessNeverWritesBeforeTelemetryAndEventuallyFailsClosed()
    {
        var r=new ControlRig();using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();
        using var c=new X2TargetCoordinator(s,Fixture.Configuration,_=>throw new IOException("Not published"),clock,()=>{});
        c.RequestFan(50);Steps(c,r,clock,10);Assert.Empty(r.CoolingWrites);Assert.False(c.Faulted);
        Steps(c,r,clock,21);Assert.True(c.Faulted);Assert.Empty(r.CoolingWrites);
    }
    [Fact]
    public void ThermalOverrideResumesOnlyAfterCoolReadingsAndNeverStopsAtHighTemperature()
    {
        var r=new ControlRig();using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();float t=50;
        using var c=new X2TargetCoordinator(s,Fixture.Configuration,_=>Cpu(t),clock,()=>{});
        c.RequestFan(0);c.RequestPump(0);Steps(c,r,clock,6);Assert.Equal(7,r.FanMode);
        t=85;Steps(c,r,clock,1);Assert.Equal(4,r.FanMode);Assert.Equal(4,r.PumpMode);Assert.False(c.Faulted);
        t=79;Steps(c,r,clock,15);Assert.Equal(1,r.FanMode);Assert.Equal(1100,r.Target);Assert.False(c.Faulted);
    }
    [Fact]
    public void IndependentPumpResetPreservesFanAndVerifiesOriginalCurve()
    {
        var r=new ControlRig{PumpReadoutScale=1.07};using var s=new X2Session(r.Transport,allowTargetRpmControls:true);var clock=new ManualClock();
        using var c=new X2TargetCoordinator(s,Fixture.Configuration,_=>Cpu(),clock,()=>{});
        c.RequestFan(100);c.RequestPump(100);Steps(c,r,clock,30);Assert.False(c.Faulted);
        c.RequestReset(CoolingChannel.Pump);Steps(c,r,clock,2);Assert.Equal(1,r.FanMode);Assert.Equal(2400,r.Target);Assert.Equal(0,r.PumpMode);Assert.Null(c.PumpRequestPercent);
    }
}
