namespace LumaForge.Core;

public enum SdrGamut { Automatic, Srgb, P3 }
public enum ColorMethod { Fixed, Match, Adaptive }

// Normalized linear Rec.709 luminance. The display shader scales all channels by the same ratio.
public readonly record struct ColorRequest(ColorMethod Method,double ReferenceGamma=2.2,int Strength=30,SdrGamut Colors=SdrGamut.Srgb,double BrightLimit=0){
    public bool Permitted(ToneSettings tone,ProcessingPath path,SourceStatus evidence)=>
        path==ProcessingPath.ReconstructSdr&&evidence==SourceStatus.ConfirmedSdr&&
        tone is {Comparison:Comparison.GammaOnly,Gamma:0}&&Method switch{
            ColorMethod.Match=>ReferenceGamma==0||ReferenceGamma is >=2 and <=2.61,
            ColorMethod.Adaptive=>Strength is >=0 and <=100&&(ReferenceGamma==0||ReferenceGamma is >=2 and <=2.61),
            _=>false
        };
    static double Fade(double a,double b,double y){
        double t=Math.Clamp((y-a)/(b-a),0,1);
        return 1-t*t*(3-2*t);
    }
    public double Map(double y,ShadowState state=default){
        if(y<=0||y>=.25)return y;
        if(Method==ColorMethod.Fixed||Method==ColorMethod.Adaptive&&Strength==0)return y;
        double amount=Method==ColorMethod.Match?1:Math.Min(1,Strength/30d);
        double reference=ReferenceGamma==0?y:y+.70*amount*Fade(.03,.25,y)*(ToneMapping.LinearResponse(y,ReferenceGamma)-y);
        if(Method==ColorMethod.Match)return reference;
        return reference*(1-Gain(state)*Fade(state.Floor,Math.Max(.035,4*state.Floor),y));
    }
    public double Gain(ShadowState state)=>Math.Clamp(Strength*.008*state.Weight,0,.8);
}
public readonly record struct ShadowState(double Floor,double Confidence,double Weight,int Samples);

// An elevated neutral plateau is evidence, never proof. Require sustained agreement,
// retain a dead band for sample jitter and forget old evidence across capture gaps.
public sealed class ShadowTracker {
    public ShadowState State {get;private set;}
    double mean,dwell;
    bool engaged;
    int quiet;
    public double Interval=>quiet>=8?.9:.25;
    public void Reset(){State=default;mean=dwell=0;engaged=false;quiet=0;}
    public void Observe(double floor,double confidence,double average,double elapsed){
        if(elapsed>2||!double.IsFinite(average+floor+confidence+elapsed)||elapsed<0){Reset();return;}
        var prior=State;
        double dt=Math.Clamp(elapsed,0,.5);
        bool cut=prior.Samples>0&&(Math.Abs(average-mean)>.14||confidence>.4&&prior.Confidence>.4&&Math.Abs(floor-prior.Floor)>.002);
        quiet=!cut&&Math.Abs(average-mean)<.002&&Math.Abs(confidence-prior.Confidence)<.035&&Math.Abs(floor-prior.Floor)<.0007?quiet+1:0;
        mean=average;
        if(floor is <.001 or >.012)confidence=0;
        if(cut||confidence<(engaged?.42:.65)){dwell=0;engaged=false;}
        else if((dwell+=dt)>=.75)engaged=true;
        double target=engaged?Math.Min(1,confidence):0;
        double weight=prior.Weight;
        if(Math.Abs(target-weight)>.035||target==0)
            weight+=Math.Clamp((target-weight)*(1-Math.Exp(-dt/(engaged?1.15:.65))),-.48*dt,.32*dt);
        if(weight<.002)weight=0;
        double level=prior.Floor;
        if(confidence>=.42){
            if(prior.Weight==0)level=floor;
            else if(engaged&&Math.Abs(floor-level)>.00065)level+=Math.Clamp(floor-level,-.001*dt,.001*dt);
        }else if(weight==0)level=0;
        State=new(level,Math.Clamp(confidence,0,1),weight,prior.Samples+1);
    }
}
