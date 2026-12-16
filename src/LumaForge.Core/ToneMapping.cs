using System.Numerics;
namespace LumaForge.Core;

// Append only. Existing settings persist enum ordinals.
public enum ConversionMode { Automatic, ForceSdrToHdr, GammaOnly, NativeHdrPassthrough, Disabled, NativeHdrCorrection }
public enum SourceStatus { Unknown, ConfirmedSdr, ConfirmedNativeHdr, ProbableSdr, ProbableHdr, WindowsAutoHdr, NvidiaRtxHdr, OtherHdr }
public enum Comparison { Original, GammaOnly, FullHdr }

public sealed record ToneSettings
{
    public double Gamma { get; init; } = 0; // zero selects piecewise sRGB
    public double PaperWhite { get; init; } = 160;
    public double PeakNits { get; init; } = 1000;
    public double Expansion { get; init; } = .25;
    public double Threshold { get; init; } = .82;
    public double RollOff { get; init; } = 1.3;
    public double Midtone { get; init; } = 1;
    public double Shadow { get; init; } = 1;
    public double Contrast { get; init; } = 1;
    public double Saturation { get; init; } = 1;
    public double BlackLift { get; init; }
    public double Intensity {get;init;}=1;
    public double GamutExpansion {get;init;}
    public bool Adaptive {get;init;}
    public bool SpatialHighlights {get;init;}
    public bool Correction {get;init;}
    public double Strength {get;init;}=1;
    public double FloorNits {get;init;}
    public double HighlightDesaturation {get;init;}=.12;
    public double HdrReference {get;init;}=203;
    public Comparison Comparison { get; init; } = Comparison.FullHdr;
    public ToneSettings Validate()
    {
        static void Range(double x,double lo,double hi,string name){if(!double.IsFinite(x)||x<lo||x>hi)throw new ArgumentOutOfRangeException(name);}
        if(Gamma!=0)Range(Gamma,1.8,3,nameof(Gamma));
        Range(PaperWhite,80,400,nameof(PaperWhite)); Range(PeakNits,400,2000,nameof(PeakNits));
        if(PaperWhite>PeakNits)throw new ArgumentException("Paper white exceeds peak");
        Range(Expansion,0,1,nameof(Expansion)); Range(Threshold,.2,.95,nameof(Threshold)); Range(RollOff,.5,3,nameof(RollOff));
        Range(Midtone,.5,2,nameof(Midtone)); Range(Shadow,.5,2,nameof(Shadow)); Range(Contrast,.5,2,nameof(Contrast));
        Range(Saturation,0,2,nameof(Saturation)); Range(BlackLift,0,5,nameof(BlackLift));
        Range(Intensity,0,1,nameof(Intensity));Range(GamutExpansion,0,1,nameof(GamutExpansion));
        Range(Strength,0,1,nameof(Strength));Range(FloorNits,0,2,nameof(FloorNits));
        Range(HighlightDesaturation,0,1,nameof(HighlightDesaturation));Range(HdrReference,80,400,nameof(HdrReference));
        if(!Enum.IsDefined(Comparison))throw new ArgumentOutOfRangeException(nameof(Comparison));
        return this;
    }
}
public static class TonePresets
{
    public static ToneSettings Natural => new(){Correction=true};
    public static ToneSettings Reference => Natural with {
        SpatialHighlights=true,Adaptive=true,PeakNits=450,Expansion=1,
        Threshold=.72,RollOff=1,HighlightDesaturation=.06
    };
    public static readonly IReadOnlyDictionary<string,ToneSettings> Choices=new Dictionary<string,ToneSettings>{
        ["Accurate / Natural"]=Natural,
        ["Faithful"]=Natural with {Expansion=.12,Threshold=.88,RollOff=1.4},
        ["Reference HDR"]=Reference,
        ["Cinematic"]=Natural with {Adaptive=true,PaperWhite=170,Expansion=.48,Threshold=.73,RollOff=1.5,Contrast=1.04,Shadow=1.12,Saturation=.98},
        ["Balanced"]=Natural with {Adaptive=true,PaperWhite=180,Expansion=.5,Threshold=.75,RollOff=1.15},
        ["Vivid"]=Natural with {Adaptive=true,Gamma=2.2,PaperWhite=200,Expansion=.75,Threshold=.7,Saturation=1.08},
        ["Punchy HDR"]=Natural with {Adaptive=true,Gamma=2.3,PaperWhite=200,Expansion=1,Threshold=.65,RollOff=1,Contrast=1.05,Saturation=1.12},
        ["Vibrant"]=Natural with {Adaptive=true,PaperWhite=180,Expansion=.62,Threshold=.74,GamutExpansion=.35,Saturation=1.04},
    };
}
public static class ToneMapping
{
    public static readonly double[] Presets=[0,2,2.2,2.3,2.4,2.6,2.8];
    public static double Decode(double e)=>e<=.04045?e/12.92:Math.Pow((e+.055)/1.055,2.4);
    public static double Encode(double l)=>l<=.0031308?12.92*l:1.055*Math.Pow(l,1/2.4)-.055;
    public static double Response(double encoded,double gamma)=>gamma==0?Decode(Math.Clamp(encoded,0,1)):Math.Pow(Math.Clamp(encoded,0,1),gamma);
    public static double LinearResponse(double linear,double gamma)=>gamma==0?Math.Clamp(linear,0,1):Response(Encode(Math.Clamp(linear,0,1)),gamma);
    public static double Luminance(double y,ToneSettings s)
    {
        y=Math.Clamp(y,0,1);
        if(s.Comparison!=Comparison.FullHdr)return y*s.PaperWhite;
        // Rational exposure preserves endpoints and monotonicity, unlike additive shadow curves.
        double original=y;
        y=Math.Pow(y,s.Contrast);
        // Toe adjustment acts mainly in shadows; unlike a second exponent it cannot
        // cancel contrast across the entire curve. Endpoints and monotonicity hold.
        y*=1+(s.Shadow-1)*Math.Pow(1-y,4);
        y=y*s.Midtone/(1+y*(s.Midtone-1));
        y=original+s.Intensity*(y-original);
        double t=Math.Clamp((y-s.Threshold)/(1-s.Threshold),0,1);
        t=Math.Pow(t,s.RollOff); double h=t*t*(3-2*t);
        return s.BlackLift+(s.PaperWhite-s.BlackLift)*y+(s.PeakNits-s.PaperWhite)*s.Expansion*s.Intensity*h;
    }
    // A point sample has no surroundings. Use zero for uniform fields, one for the
    // upper envelope in the graph, or the measured local contrast for an image.
    public static double HighlightWeight(double center,double nearMax,double farMax){
        static double Window(double d){
            double t=Math.Clamp((d-.08)/.57,0,1);
            return t*t*(3-2*t);
        }
        return Window(center-farMax)*(.35+.65*Window(center-nearMax));
    }
    public static Vector3 Map(Vector3 input,ToneSettings s,bool linear=false,double sourceWhite=80,bool native=false,double sceneScale=1,double spatialWeight=0)
    {
        if(native)return HdrColor.Native(input,s);
        if(linear&&s.Comparison==Comparison.Original)return input;
        if(linear) input/= (float)(sourceWhite/80);
        double Convert(float x)=>s.Comparison==Comparison.Original?(linear?Math.Clamp(x,0,1):Decode(Math.Clamp(x,0,1))):(linear?LinearResponse(x,s.Gamma):Response(x,s.Gamma));
        var rgb=new Vector3((float)Convert(input.X),(float)Convert(input.Y),(float)Convert(input.Z));
        if(s.Comparison!=Comparison.FullHdr)return rgb*(float)(sourceWhite/80);
        float y=Vector3.Dot(rgb,new(.2126f,.7152f,.0722f));
        if(y<=1e-8)return new((float)(s.BlackLift/80));
        var original=rgb;
        rgb=new Vector3(y)+(rgb-new Vector3(y))*(float)(s.Comparison==Comparison.FullHdr?s.Saturation:1);
        float n=(float)Luminance(y,s);
        double scale=(s.Adaptive?sceneScale:1)*(s.SpatialHighlights?Math.Clamp(spatialWeight,0,1):1);
        if(scale!=1)n-=(float)((n-Luminance(y,s with{Expansion=0}))*(1-scale));
        rgb*=n/y;
        // Desaturate toward equal-luminance gray just enough to fit the positive Rec.709 RGB cube.
        float amount=1;
        foreach(float c in new[]{rgb.X,rgb.Y,rgb.Z}) {
            if(c> s.PeakNits)amount=Math.Min(amount,(float)((s.PeakNits-n)/(c-n)));
            if(c<0)amount=Math.Min(amount,n/(n-c));
        }
        var bounded=Vector3.Clamp(new Vector3(n)+(rgb-new Vector3(n))*Math.Clamp(amount,0,1),Vector3.Zero,new((float)s.PeakNits))/80;
        double grade=s.Correction?s.Strength:0;
        double mix=Math.Max(grade,s.GamutExpansion);
        return mix==0?bounded:Vector3.Lerp(bounded,HdrColor.Finish(original,y,n,s,grade/mix),(float)mix);
    }
    public static bool ShouldConvert(ConversionMode mode,SourceStatus status)=>!ProfilePolicy.IsHdr(status) && mode switch {
        ConversionMode.ForceSdrToHdr or ConversionMode.GammaOnly=>true,
        ConversionMode.Automatic=>status==SourceStatus.ConfirmedSdr,
        _=>false
    };
}
