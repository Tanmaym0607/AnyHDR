using System.Numerics;
namespace LumaForge.Core;

public enum ProcessingPath { Bypass, ReconstructSdr, CorrectHdr }

// Analytical reference for Convert.hlsl. Absolute values are cd/m² until the scRGB store.
public static class HdrColor
{
    public static readonly Vector3 Y=new(.2126f,.7152f,.0722f);
    public static Vector3 To2020(Vector3 c)=>new(
        Vector3.Dot(c,new(.627404f,.329283f,.043313f)),
        Vector3.Dot(c,new(.069097f,.919540f,.011363f)),
        Vector3.Dot(c,new(.016391f,.088013f,.895596f)));

    public static double Pq(double nits){
        double t=Math.Pow(Math.Clamp(nits/10000,0,1),2610.0/16384);
        return Math.Pow((3424.0/4096+2413.0/128*t)/(1+2392.0/128*t),2523.0/32);
    }

    public static double Shoulder(double n,double peak,double knee){
        if(n<=knee)return n;
        double span=peak-knee;
        return knee+span*(n-knee)/(span+n-knee);
    }

    public static Vector3 Native(Vector3 input,ToneSettings s){
        if(!s.Correction||s.Strength==0||s.Comparison!=Comparison.FullHdr)return input;
        double y=Vector3.Dot(input,Y);
        if(y<=1e-8)return input;
        double z=Math.Pow(y*80/s.HdrReference,s.Contrast);
        z*=1+(s.Shadow-1)*Math.Pow(Math.Max(0,1-z),4);
        double knee=s.PeakNits*(1-.18*s.RollOff);
        double n=Shoulder(z*s.PaperWhite*s.Midtone,s.PeakNits,knee);
        return Vector3.Lerp(input,Finish(input,y,n,s,1),(float)s.Strength);
    }

    // Restrict chroma along a ray from the neutral axis. Preserve signed scRGB for wide colors.
    public static Vector3 Finish(Vector3 rgb,double y,double n,ToneSettings s,double weight){
        n*=1-weight*s.FloorNits/(n+s.FloorNits+1e-8);
        double t=Math.Clamp((n-s.PaperWhite)/Math.Max(s.PeakNits-s.PaperWhite,1),0,1);
        double gain=s.Saturation*(1-weight*s.HighlightDesaturation*t*t*(3-2*t));
        var chroma=rgb/(float)y-Vector3.One;
        double color=Math.Clamp((Math.Max(chroma.X,Math.Max(chroma.Y,chroma.Z))-.75)/1.25,0,1);
        chroma*=(float)(n*gain*(1+.25*s.GamutExpansion*color*color));
        var d=To2020(chroma);
        float lo=Math.Min(d.X,Math.Min(d.Y,d.Z)),hi=Math.Max(d.X,Math.Max(d.Y,d.Z));
        double radius=Math.Max(-lo/Math.Max(n,1e-6),hi/Math.Max(s.PeakNits-n,1e-6));
        double fit=radius>.94?Shoulder(radius,1,.94)/radius:1;
        return (new Vector3((float)n)+chroma*(float)fit)/80;
    }
}
