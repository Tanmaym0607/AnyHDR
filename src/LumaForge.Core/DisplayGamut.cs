using System.Numerics;
namespace LumaForge.Core;

// Rows map linear Rec.709 into the panel's normalized RGB coordinates for boundary tests.
// Published pixels keep scRGB primaries. The OS still performs the device transform.
public readonly record struct DisplayGamut(Vector3 Red,Vector3 Green,Vector3 Blue){
    public static DisplayGamut FromXy(Vector2 r,Vector2 g,Vector2 b,Vector2 w){
        static bool Valid(Vector2 c)=>c.X>0&&c.Y>0&&c.X+c.Y<=1.001f;
        if(!Valid(r)||!Valid(g)||!Valid(b)||!Valid(w)||Vector2.Distance(w,new(.3127f,.329f))>.015f||
            r.X<.55||g.Y<.5||b.Y>.2)return default;
        static Vector3 Xyz(Vector2 c)=>new(c.X/c.Y,1,(1-c.X-c.Y)/c.Y);
        var red=Xyz(r);var green=Xyz(g);var blue=Xyz(b);
        var d65=new Vector3(.95045593f,1,1.08905775f);
        // Reciprocal basis normalized to D65 avoids a white tint from rounded metadata.
        Vector3 Row(Vector3 v){
            float den=Vector3.Dot(v,d65);
            if(!float.IsFinite(den)||den<.001f)return default;
            v/=den;
            return new(Vector3.Dot(v,new(.4123908f,.2126390f,.0193308f)),
                       Vector3.Dot(v,new(.3575843f,.7151687f,.1191948f)),
                       Vector3.Dot(v,new(.1804808f,.0721923f,.9505322f)));
        }
        var result=new DisplayGamut(Row(Vector3.Cross(green,blue)),Row(Vector3.Cross(blue,red)),Row(Vector3.Cross(red,green)));
        if(result.Red.X is <.35f or >1.4f||result.Green.Y is <.35f or >1.4f||result.Blue.Z is <.35f or >1.4f||
            !float.IsFinite(result.Red.X+result.Green.Y+result.Blue.Z))return default;
        return result;
    }
}
