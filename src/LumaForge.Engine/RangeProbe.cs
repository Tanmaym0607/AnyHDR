using System.Diagnostics;
using LumaForge.Core;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;
using MapFlags=Vortice.Direct3D11.MapFlags;

namespace LumaForge.Engine;
public sealed partial class GpuPipeline {
    ID3D11ComputeShader? probeShader,shadowShader;
    readonly ShadowTracker tracker=new();
    public ShadowState Shadows {get{lock(gate)return tracker.State;}}
    bool Tracking=>correction is {Method:ColorMethod.Adaptive,Strength:>0};
    bool sampling;
    long lastShadow;
    void ResetShadows(){
        tracker.Reset();lastShadow=0;sampling=false;probeAt=0;parametersDirty=true;
    }
    void AcceptShadow(float floor,float confidence,float mean,long now){
        if(mean<0)tracker.Reset();
        else tracker.Observe(floor,confidence,mean,lastShadow==0?0:Stopwatch.GetElapsedTime(lastShadow,now).TotalSeconds);
        lastShadow=now;parametersDirty=true;
    }
    ID3D11Texture2D? probeCount,probeRead;
    ID3D11UnorderedAccessView? probeWrite;
    long probeAt;
    int consecutive,overWhite=-1;
    bool probePending;
    public bool ExtendedRangeDetected=>Volatile.Read(ref consecutive)>=3;
    string RangeText=>overWhite<0?"awaiting range samples":
        $"{overWhite}/1024 samples above 135% SDR white · {(ExtendedRangeDetected?"likely extended range":"inconclusive")}";

    void CheckRange(bool force=false){
        long now=Stopwatch.GetTimestamp();
        if(probePending){
            var result=context.Map(probeRead!,0,MapMode.Read,MapFlags.DoNotWait,out var data);
            if(result.Code==unchecked((int)0x887A000A))return;
            result.CheckError();
            try{
                float Read(int offset)=>BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data.DataPointer,offset));
                overWhite=(int)Read(0);
                if(sampling&&Tracking)AcceptShadow(Read(4),Read(8),Read(12),now);
            }
            finally{context.Unmap(probeRead!,0);}
            probePending=false;
            Volatile.Write(ref consecutive,overWhite>=16?Math.Min(3,consecutive+1):0);
        }
        if(!force&&probeAt!=0&&Stopwatch.GetElapsedTime(probeAt,now).TotalSeconds<(Tracking?tracker.Interval:1))return;
        if(probeShader==null){
            probeShader=device.CreateComputeShader(Compiler.Compile(shader,"ProbeRange","Convert.hlsl","cs_5_0").Span);
            var desc=new Texture2DDescription{Width=4,Height=1,Format=Format.R32_Float,
                MipLevels=1,ArraySize=1,SampleDescription=new(1,0),BindFlags=BindFlags.UnorderedAccess};
            probeCount=device.CreateTexture2D(desc);
            probeWrite=device.CreateUnorderedAccessView(probeCount);
            desc.BindFlags=BindFlags.None;desc.Usage=ResourceUsage.Staging;desc.CPUAccessFlags=CpuAccessFlags.Read;
            probeRead=device.CreateTexture2D(desc);
        }
        sampling=Tracking;
        if(sampling)shadowShader??=device.CreateComputeShader(Compiler.Compile(shader,"ProbeShadows","Convert.hlsl","cs_5_0").Span);
        context.CSSetShader(sampling?shadowShader!:probeShader);context.CSSetConstantBuffer(0,constants);
        context.CSSetShaderResource(0,source!);context.CSSetUnorderedAccessView(0,probeWrite!,0);
        context.Dispatch(1,1,1);
        context.CSSetUnorderedAccessView(0,null!,0);context.CSSetShaderResource(0,null!);
        context.CopyResource(probeRead!,probeCount!);
        probeAt=now;probePending=true;
    }
    void ResetRange(){ResetShadows();probeAt=0;probePending=false;overWhite=-1;consecutive=0;}
    void DisposeRange(){shadowShader?.Dispose();probeShader?.Dispose();probeWrite?.Dispose();probeCount?.Dispose();probeRead?.Dispose();}
}
