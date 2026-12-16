using System.Diagnostics;
using LumaForge.Core;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace LumaForge.Engine;

// Borrowed until Submit returns. A sink must enqueue GPU work immediately or drop the frame.
// Never block, retain the resource, mutate context state or call back into the pipeline.
public readonly record struct LinearFrame(ID3D11Texture2D Texture,uint Width,uint Height,long AdapterLuid,
    long Timestamp,ProcessingPath Path,ToneSettings Tone,double SdrWhiteNits){
    public const int NitsPerUnit=80;
    public const ColorSpaceType Encoding=ColorSpaceType.RgbFullG10NoneP709;
}
public interface ILinearFrameSink { void Submit(in LinearFrame frame); }

public sealed partial class GpuPipeline {
    public ProcessingPath Route {get;private set;}=ProcessingPath.ReconstructSdr;
    public SourceStatus Evidence {get;private set;}
    public string OutputDescription=>hdr10?"10-bit BT.2020 PQ":fallback?"FP16 scRGB (HDR10 unavailable)":"FP16 scRGB";
    public string? SinkError {get;private set;}
    bool hdr10,fallback,configured,parametersDirty=true;
    ColorRequest correction;
    public ColorRequest Correction {get{lock(gate)return correction;}}
    double displayLimit;
    DisplayGamut panelGamut;
    double panelFullFrame;
    int lastPattern;
    bool lastLinear,lastExport,lastDisplayExport;
    long sceneTime,deviceLuid;
    ID3D11ComputeShader? analyzer;
    ID3D11Texture2D? history,master;
    ID3D11UnorderedAccessView? historyWrite;
    ID3D11ShaderResourceView? sceneView;
    ID3D11RenderTargetView? masterTarget;
    ID3D11PixelShader? dualPs;
    ID3D11PixelShader naturalPs=null!;
    ID3D11RenderTargetView[]? targets;
    ILinearFrameSink? sink;
    bool UseScene=>settings.Adaptive&&settings.Comparison==Comparison.FullHdr&&Route==ProcessingPath.ReconstructSdr;

    void TryHdr10(uint w,uint h){
        try{
            swap!.ResizeBuffers(2,w,h,Format.R10G10B10A2_UNorm,SwapChainFlags.FrameLatencyWaitableObject).CheckError();
            var color=ColorSpaceType.RgbFullG2084NoneP2020;
            if((swap.CheckColorSpaceSupport(color)&SwapChainColorSpaceSupportFlags.Present)==0)
                throw new NotSupportedException("PQ presentation unavailable");
            swap.SetColorSpace1(color);
            hdr10=true;fallback=false;
        }catch(Exception ex)when(ex is NotSupportedException or SharpGen.Runtime.SharpGenException){
            fallback=true;
        }
    }
    void ResizeSwap(uint w,uint h){
        if(hdr10)TryHdr10(w,h);
        if(!hdr10||fallback){
            hdr10=false;
            swap!.ResizeBuffers(2,w,h,Format.R16G16B16A16_Float,SwapChainFlags.FrameLatencyWaitableObject).CheckError();
            swap.SetColorSpace1(ColorSpaceType.RgbFullG10NoneP709);
        }
        parametersDirty=true;
    }
    void SetParameters(int pattern,bool linear,bool export,bool analyze,bool displayExport=false){
        if(!parametersDirty&&!analyze&&lastLinear==linear&&lastPattern==pattern&&lastExport==export&&lastDisplayExport==displayExport)return;
        lastDisplayExport=displayExport;
        var s=settings;
        float historyWeight=0;
        if(analyze){
            long now=Stopwatch.GetTimestamp();
            double elapsed=Stopwatch.GetElapsedTime(sceneTime,now).TotalSeconds;
            if(sceneTime!=0&&elapsed<.5)historyWeight=(float)Math.Exp(-elapsed/.35);
            sceneTime=now;
        }
        bool scoped=!export&&linear&&pattern==0&&(Tracking||correction.Method==ColorMethod.Match);
        float headroom=Tracking&&scoped?(float)Math.Clamp(correction.BrightLimit/sourceWhite-1,0,.65):0;
        var p=new Parameters{
            A=new((float)s.Gamma,(float)s.PaperWhite,(float)s.PeakNits,(float)s.Expansion),
            B=new((float)s.Threshold,(float)s.RollOff,(float)s.Midtone,(float)s.Shadow),
            C=new((float)s.Contrast,(float)s.Saturation,(float)s.BlackLift,(float)s.Comparison),
            D=new((float)sourceWhite,linear?1:0,pattern,Route==ProcessingPath.CorrectHdr?1:0),
            E=new((float)s.Intensity,(float)s.GamutExpansion,s.Correction?(float)s.Strength:0,(float)s.FloorNits),
            F=new((float)s.HighlightDesaturation,(float)s.HdrReference,UseScene&&pattern==0?1:0,historyWeight),
            G=new(export?0:(float)displayLimit,!export&&!displayExport&&hdr10?1:0,(float)panelFullFrame,panelGamut!=default?1:0),
            R=new(panelGamut.Red,!export&&linear&&Tracking?(float)correction.Gain(tracker.State):0),
            Green=new(panelGamut.Green,(float)tracker.State.Floor),
            Blue=new(panelGamut.Blue,scoped?(float)correction.ReferenceGamma:0),
            Window=new(scoped&&correction.Colors==SdrGamut.P3?1:0,headroom,Tracking?Math.Min(1,correction.Strength/30f):1,
                s.SpatialHighlights&&linear&&pattern==0&&Route==ProcessingPath.ReconstructSdr?1:0)
        };
        context.UpdateSubresource(in p,constants);
        parametersDirty=false;lastLinear=linear;lastPattern=pattern;lastExport=export;
    }
    void Analyze(){
        if(analyzer==null){
            analyzer=device.CreateComputeShader(Compiler.Compile(shader,"Analyze","Convert.hlsl","cs_5_0").Span);
            history=device.CreateTexture2D(new Texture2DDescription{Width=1,Height=1,Format=Format.R32_Float,
                MipLevels=1,ArraySize=1,SampleDescription=new(1,0),BindFlags=BindFlags.ShaderResource|BindFlags.UnorderedAccess});
            historyWrite=device.CreateUnorderedAccessView(history);
            sceneView=device.CreateShaderResourceView(history);
        }
        context.CSSetShader(analyzer);context.CSSetConstantBuffer(0,constants);
        context.CSSetShaderResource(0,source!);context.CSSetUnorderedAccessView(0,historyWrite!,0);
        context.Dispatch(1,1,1);
        context.CSSetUnorderedAccessView(0,null!,0);context.CSSetShaderResource(0,null!);
    }

    public void SetSink(ILinearFrameSink? consumer){
        lock(gate){
            ObjectDisposedException.ThrowIf(disposed,this);
            if(consumer!=null)dualPs??=device.CreatePixelShader(Compiler.Compile(shader,"Dual","Convert.hlsl","ps_5_0").Span);
            else ReleaseMaster();
            sink=consumer;SinkError=null;
        }
    }
    void BindMaster(){
        if(master==null){
            var desc=copy!.Description;desc.BindFlags|=BindFlags.RenderTarget;
            master=device.CreateTexture2D(desc);masterTarget=device.CreateRenderTargetView(master);
            targets=[target!,masterTarget];
        }
        context.OMSetRenderTargets(targets!);
    }
    void PublishMaster(){
        context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
        try{sink!.Submit(new LinearFrame(master!,width,height,deviceLuid,lastAcquired,Route,settings,sourceWhite));}
        catch(Exception ex){SinkError=ex.Message;sink=null;ReleaseMaster();}
    }
    void ReleaseMaster(){
        targets=null;masterTarget?.Dispose();masterTarget=null;master?.Dispose();master=null;
    }
    void ReleaseAdvanced(){
        ReleaseMaster();dualPs?.Dispose();naturalPs?.Dispose();analyzer?.Dispose();sceneView?.Dispose();historyWrite?.Dispose();history?.Dispose();
    }
}
