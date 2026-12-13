using LumaForge.Core;
namespace LumaForge.Platform;
// Original desktop transform; retained native ramp transport is separately attributed.
public sealed class DesktopGamma:IDisposable
{
    string? displayId; Gdi32.GammaRamp previous; bool submitted,owned,attempted; double lastGamma,lastWhite;
    public bool Active=>submitted;
    public bool ReadbackMatches {get;private set;}
    public bool OwnsRestoration=>owned;
    public string Status {get;private set;}="Bypassed";
    public void Invalidate(){ReadbackMatches=submitted=attempted=false;}
    // Legacy approximation only. Windows doesn't specify where the device LUT sits in HDR.
    public static double RequestedCode(double p,double gamma,double white){
        double nits=TransferFunctions.PqEotf(p);
        return gamma<=0||nits>=white||p<=0?p:TransferFunctions.PqInverseEotf(white*ToneMapping.LinearResponse(nits/white,gamma));
    }
    public static double[] Compose(ushort[] channel,double gamma,double white){
        var result=new double[256];
        for(int i=0;i<256;i++){
            double pos=Math.Clamp(RequestedCode(i/255d,gamma,white)*255,0,255);
            int j=(int)pos;
            result[i]=(channel[j]+(channel[Math.Min(255,j+1)]-channel[j])*(pos-j))/65535;
        }
        return result;
    }
    public void Apply(MonitorInfo monitor,double gamma,double white){
        if(gamma<=0){Restore();Status=gamma==0?"Windows default":"sRGB reference · identity on sRGB desktop";return;}
        string name=monitor.DeviceName,id=monitor.MonitorDevicePath;
        if(string.IsNullOrWhiteSpace(id))throw new IOException("Stable display identity unavailable");
        if(attempted&&displayId==id&&lastGamma==gamma&&lastWhite==white)return;
        if(displayId!=id)Restore();
        if(!owned){
            if(!NativeGammaRamp.TryRead(name,out var r,out var g,out var b))throw new IOException("Cannot preserve desktop gamma");
            previous=new(){Red=r,Green=g,Blue=b};CrashRecovery.SaveGamma(id,previous);displayId=id;owned=true;
        }
        var red=Compose(previous.Red,gamma,white);
        var green=Compose(previous.Green,gamma,white);
        var blue=Compose(previous.Blue,gamma,white);
        ReadbackMatches=false;attempted=true;lastGamma=gamma;lastWhite=white;submitted=false;
        if(!NativeGammaRamp.TryApply(name,red,green,blue)){
            Restore();
            attempted=true;displayId=id;
            Status="Driver rejected correction · baseline restored";
            return;
        }
        submitted=true;
        bool match=NativeGammaRamp.TryRead(name,out var rr,out var gg,out var bb)
            &&rr.SequenceEqual(NativeGammaRamp.BuildRampChannel(red))&&gg.SequenceEqual(NativeGammaRamp.BuildRampChannel(green))
            &&bb.SequenceEqual(NativeGammaRamp.BuildRampChannel(blue));
        ReadbackMatches=match;Status=match?"Submitted · ramp readback matches · visible effect unverified":"Submitted · ramp unconfirmed · visible effect unknown";
    }
    public void Restore(){
        if(!owned)return;
        CrashRecovery.RestoreRamp(displayId!,previous);
        CrashRecovery.ClearGamma();owned=false;Invalidate();displayId=null;Status="Restored";
    }
    public void Dispose()=>Restore();
}
