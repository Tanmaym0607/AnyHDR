using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using LumaForge.Core;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;
namespace LumaForge.Engine;

public sealed record CapturedPair(int Width,int Height,Half[] Source,Half[] Converted,double SourceWhite,ToneSettings Tone,string Adapter,double AgeMs,ProcessingPath Route,SourceStatus Evidence,Half[] Display,double DisplayLimit);
public sealed partial class GpuPipeline:IDisposable
{
    readonly object gate=new();
    ID3D11Device device=null!; ID3D11DeviceContext context=null!;
    IDXGISwapChain3? swap; ID3D11Texture2D? back,copy; ID3D11RenderTargetView? target;
    ID3D11ShaderResourceView? source; ID3D11VertexShader vs=null!; ID3D11PixelShader ps=null!;
    ID3D11Buffer constants=null!; string shader=null!;
    ID3D11Query? disjoint,start,end; bool pendingQuery;
    IDirect3DDevice? captureDevice; GraphicsCaptureItem? item; Direct3D11CaptureFramePool? pool; GraphicsCaptureSession? session;
    ToneSettings settings=new(); bool disposed; uint width,height; long received,presented,dropped,lastTicks,lastRenderTicks,lastAcquired,lastCached,processed,cached;
    readonly Stopwatch clock=Stopwatch.StartNew();
    double sourceWhite=200; volatile bool enabled=true; bool hasSource,cachedLinear;
    nint waitHandle;
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(nint handle,uint milliseconds);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(nint handle);
    public string Adapter {get;private set;}="Unknown";
    public string? Error {get;private set;}
    public double? ShaderMilliseconds {get;private set;}
    public double PresentCallMilliseconds {get;private set;}
    public double? CaptureAgeMilliseconds {get;private set;}
    string CaptureAgeText=>CaptureAgeMilliseconds is {} age?$"{age:F2} ms":"unavailable (clock domains differ)";
    public bool HdrSurfaceReady=>swap!=null;
    public bool HasFreshFrame=>HasProcessedFrame&&Interlocked.Read(ref presented)>0&&Stopwatch.GetElapsedTime(Interlocked.Read(ref lastTicks)).TotalMilliseconds<500&&Error==null;
    public bool HasProcessedFrame=>Interlocked.Read(ref lastRenderTicks)>0&&Stopwatch.GetElapsedTime(Interlocked.Read(ref lastRenderTicks)).TotalMilliseconds<500&&Error==null;
    public bool TargetClosed {get;private set;}
    static string Age(long t)=>t==0?"none":$"{Stopwatch.GetElapsedTime(t).TotalMilliseconds:F1} ms";
    public (long Presented,long Dropped) FrameCounts=>(Interlocked.Read(ref presented),Interlocked.Read(ref dropped));
    int bufferCount=2;
    string cadence="inactive";
    public double? LocalMemoryMiB(){
        try{
            using var factory=CreateDXGIFactory1<IDXGIFactory2>();
            using var adapter=FindAdapter(factory,deviceLuid);
            using var query=adapter.QueryInterface<IDXGIAdapter3>();
            return query.QueryVideoMemoryInfo(0,MemorySegmentGroup.Local).CurrentUsage/1048576d;
        }catch(SharpGen.Runtime.SharpGenException){return null;}
    }
    public string Metrics {get{if(!Monitor.TryEnter(gate))return "GPU busy · metrics pending";try{return $"GPU: {Adapter}\nInput: {width} × {height}, R16G16B16A16_FLOAT scRGB\nOutput: {OutputDescription} · display limit {displayLimit:0} nits (0 = off) · {Route} · adaptive {UseScene}\nSource age: {Age(lastAcquired)} · processed age: {Age(lastRenderTicks)} · cached redraws: {cached} ({Age(lastCached)})\nProcessing FPS: {processed/Math.Max(clock.Elapsed.TotalSeconds,.001):F1} · {settings.Comparison} · gamma {settings.Gamma:0.00} · paper {settings.PaperWhite} · peak {settings.PeakNits} · source white {sourceWhite:0.0} nits\nFrames acquired: {received}; presented: {presented}; locally dropped: {dropped}\nAverage capture / present FPS: {received/Math.Max(clock.Elapsed.TotalSeconds,.001):F1} / {presented/Math.Max(clock.Elapsed.TotalSeconds,.001):F1}\nGPU draw: {(ShaderMilliseconds is {} ms?$"{ms:F3} ms":"pending / unavailable")}\nCapture age at callback: {CaptureAgeText}\nPresent CPU call: {PresentCallMilliseconds:F3} ms (not display latency)\nCapture buffers: {(pool==null?0:bufferCount)}; WGC minimum interval {cadence}\nInput evidence: {Evidence} · {RangeText} · application swap chain unavailable\nVRR, physical luminance, input latency: Not verified\n{Error}";}finally{Monitor.Exit(gate);}}}
    [StructLayout(LayoutKind.Sequential)]struct Parameters{public Vector4 A,B,C,D,E,F,G,R,Green,Blue,Window;}
    public GpuPipeline(nint hwnd,uint width,uint height,long adapterLuid=0,bool offscreen=false,bool probeWaitable=false,bool preferHdr10=false)
    {
        try {
            using var factory=CreateDXGIFactory1<IDXGIFactory2>();
            using var adapter=FindAdapter(factory,adapterLuid);
            Adapter=adapter.Description1.Description;
            deviceLuid=adapter.Description1.Luid;
            D3D11CreateDevice(adapter,DriverType.Unknown,DeviceCreationFlags.BgraSupport,[FeatureLevel.Level_11_0],out device,out _,out context).CheckError();
            using(var multi=context.QueryInterface<ID3D11Multithread>())multi.SetMultithreadProtected(true);
            shader=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Shaders","Convert.hlsl"));
            vs=device.CreateVertexShader(Compiler.Compile(shader,"VS","Convert.hlsl","vs_5_0").Span);
            ps=device.CreatePixelShader(Compiler.Compile(shader,"PS","Convert.hlsl","ps_5_0").Span);
            naturalPs=device.CreatePixelShader(Compiler.Compile(shader,"NaturalPS","Convert.hlsl","ps_5_0").Span);
            constants=device.CreateBuffer((uint)Marshal.SizeOf<Parameters>(),BindFlags.ConstantBuffer);
            disjoint=device.CreateQuery(new QueryDescription(QueryType.TimestampDisjoint));
            start=device.CreateQuery(new QueryDescription(QueryType.Timestamp));end=device.CreateQuery(new QueryDescription(QueryType.Timestamp));
            if(!offscreen){
                using var chain=factory.CreateSwapChainForHwnd(device,hwnd,new SwapChainDescription1{Width=width,Height=height,Format=Format.R16G16B16A16_Float,BufferCount=2,BufferUsage=Usage.RenderTargetOutput,SampleDescription=new(1,0),SwapEffect=SwapEffect.FlipDiscard,Scaling=Scaling.Stretch,AlphaMode=AlphaMode.Ignore,Flags=SwapChainFlags.FrameLatencyWaitableObject});
                swap=chain.QueryInterface<IDXGISwapChain3>();
                if((swap.CheckColorSpaceSupport(ColorSpaceType.RgbFullG10NoneP709)&SwapChainColorSpaceSupportFlags.Present)==0)throw new NotSupportedException("Display does not support scRGB presentation");
                swap.SetColorSpace1(ColorSpaceType.RgbFullG10NoneP709);
                if(preferHdr10)TryHdr10(width,height);
                using(var latency=swap.QueryInterface<IDXGISwapChain2>()){latency.MaximumFrameLatency=1;if(probeWaitable)waitHandle=latency.FrameLatencyWaitableObject;}
                factory.MakeWindowAssociation(hwnd,WindowAssociationFlags.IgnoreAltEnter);
            }
            Resize(width,height);
        }catch{Dispose();throw;}
    }
    public static bool HasRtxAdapter(){
        using var factory=CreateDXGIFactory1<IDXGIFactory2>();
        for(uint i=0;factory.EnumAdapters1(i,out var a).Success;i++)using(a)if(a.Description1.Description.Contains("NVIDIA",StringComparison.OrdinalIgnoreCase)&&a.Description1.Description.Contains("RTX",StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    static IDXGIAdapter1 FindAdapter(IDXGIFactory2 factory,long luid){
        for(uint i=0;factory.EnumAdapters1(i,out var a).Success;i++){
            if((a.Description1.Flags&AdapterFlags.Software)==0&&(luid==0||a.Description1.Luid==luid))return a;a.Dispose();
        }
        throw new NotSupportedException("Requested display GPU is unavailable; no silent CPU fallback");
    }
    public void Update(ToneSettings value,double white,ProcessingPath route=ProcessingPath.ReconstructSdr,double limit=0,
        SourceStatus evidence=SourceStatus.Unknown,DisplayGamut gamut=default,double fullFrame=0,ColorRequest color=default){
        value.Validate();
        if(!double.IsFinite(white)||white<40||white>1000)throw new ArgumentOutOfRangeException(nameof(white));
        lock(gate){if(disposed)return;
            if(!double.IsFinite(limit)||limit is <0 or >10000)throw new ArgumentOutOfRangeException(nameof(limit));
            if(route==ProcessingPath.Bypass)throw new ArgumentException("Passthrough needs no processing session");
            Evidence=evidence;
            var selective=color.Permitted(value,route,evidence)?color:default;
            if(correction!=selective||sourceWhite!=white){
                if(correction.Method!=selective.Method||selective.Strength==0)ResetShadows();
                correction=selective;parametersDirty=true;configured=false;
            }
            if(configured&&settings==value&&sourceWhite==white&&Route==route&&displayLimit==limit&&panelGamut==gamut&&panelFullFrame==fullFrame)return;
            panelGamut=gamut;panelFullFrame=fullFrame;
            bool before=UseScene;
            if(sourceWhite!=white||Route!=route){ResetRange();sceneTime=0;}
            configured=true;settings=value;sourceWhite=white;Route=route;displayLimit=limit;
            if(!UseScene||!before)sceneTime=0;
            parametersDirty=true;
            if(hasSource&&enabled&&back!=null)Draw(0,cachedLinear,true);}}
    long hiddenAt;
    public void SetEnabled(bool value){
        enabled=value;
        if(value){
            hiddenAt=0;
            if(item!=null&&pool==null&&!disposed&&!TargetClosed&&CaptureClosed.IsCompleted)StartPool();
        }else if(hiddenAt==0)hiddenAt=Environment.TickCount64;
        else if(pool!=null&&Environment.TickCount64-hiddenAt>=5000)SuspendCapture();
    }
    // Called on the owner thread only. Preserve the last copied frame for paused exports.
    public void SuspendCapture(){
        if(enabled||pool==null)return;
        GraphicsCaptureSession? oldSession;
        Direct3D11CaptureFramePool oldPool;
        lock(gate){
            oldPool=pool;oldPool.FrameArrived-=FrameArrived;pool=null;
            oldSession=session;session=null;
        }
        CloseCapture(oldSession,oldPool,null);
        lock(gate){
            if(swap==null)return;
            // Hidden flip buffers are not needed by Snapshot, which uses the source cache.
            ReleaseMaster();
            context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
            target?.Dispose();target=null;back?.Dispose();back=null;
            swap.ResizeBuffers(2,1,1,hdr10?Format.R10G10B10A2_UNorm:Format.R16G16B16A16_Float,SwapChainFlags.FrameLatencyWaitableObject).CheckError();
            context.Flush();
        }
    }
    void Resize(uint w,uint h){
        if(w==0||h==0)return;
        hasSource=false;sceneTime=0;ResetRange();
        if(w==width&&h==height&&back!=null)return;
        ReleaseMaster();
        context.OMSetRenderTargets((ID3D11RenderTargetView)null!);context.PSSetShaderResource(0,null!);
        target?.Dispose();back?.Dispose();source?.Dispose();copy?.Dispose();
        target=null;back=null;source=null;copy=null;
        if(swap!=null){if(width!=0||height!=0||fallback)ResizeSwap(w,h);back=swap.GetBuffer<ID3D11Texture2D>(0);}
        else back=device.CreateTexture2D(new Texture2DDescription{Width=w,Height=h,MipLevels=1,ArraySize=1,Format=Format.R16G16B16A16_Float,SampleDescription=new(1,0),BindFlags=BindFlags.RenderTarget});
        target=device.CreateRenderTargetView(back);
        copy=device.CreateTexture2D(new Texture2DDescription{Width=w,Height=h,MipLevels=1,ArraySize=1,Format=Format.R16G16B16A16_Float,SampleDescription=new(1,0),BindFlags=BindFlags.ShaderResource});
        source=device.CreateShaderResourceView(copy);width=w;height=h;
    }
    public void Capture(nint window){
        RecordingCompatibility.RequireGame(window);
        CaptureWindow(window);
    }
    // Only for isolated synthetic test harnesses with a separate producer HWND.
    public void CaptureFixture(System.Windows.Forms.Form fixture,bool single=false){
        bufferCount=single?1:2;
        if(fixture is PresentationWindow&&swap!=null)throw new InvalidOperationException("Presentation feedback blocked");
        CaptureWindow(fixture.Handle);
    }
    void CaptureWindow(nint window){
        lock(gate){
            if(pool!=null)throw new InvalidOperationException("Capture is already running");
            if(!GraphicsCaptureSession.IsSupported())throw new NotSupportedException("Windows Graphics Capture is unavailable");
            item=CaptureInterop.ForWindow(window);item.Closed+=ItemClosed;
            if(item.Size.Width>0&&item.Size.Height>0)Resize((uint)item.Size.Width,(uint)item.Size.Height);
            captureDevice=CaptureInterop.Wrap(device);
            StartPool();
        }
    }
    void StartPool(){
        lock(gate){
            if(back==null&&swap!=null){
                ResizeSwap(width,height);
                back=swap.GetBuffer<ID3D11Texture2D>(0);
                target=device.CreateRenderTargetView(back);
                Interlocked.Exchange(ref lastRenderTicks,0);
            }
            var size=item!.Size;
            if(size.Width<=0||size.Height<=0)size=new((int)width,(int)height);
            pool=Direct3D11CaptureFramePool.CreateFreeThreaded(captureDevice!,DirectXPixelFormat.R16G16B16A16Float,bufferCount,size);
            pool.FrameArrived+=FrameArrived;session=pool.CreateCaptureSession(item);session.IsCursorCaptureEnabled=false;
            cadence=CaptureInterop.RequestSourceCadence(session);
            session.StartCapture();
        }
    }
    void ItemClosed(GraphicsCaptureItem sender,object args){TargetClosed=true;}
    void FrameArrived(Direct3D11CaptureFramePool sender,object args){
        lock(gate){
            if(disposed||Error!=null||sender!=pool)return;
            try{
                var frame=sender.TryGetNextFrame();if(frame==null)return;
                Direct3D11CaptureFrame? newer;
                // Bound draining so an unusually fast producer cannot starve presentation.
                for(int i=0;i<2&&(newer=sender.TryGetNextFrame())!=null;i++){frame.Dispose();frame=newer;dropped++;received++;}
                var size=frame.ContentSize;
                using(frame){
                    received++;Interlocked.Exchange(ref lastAcquired,Stopwatch.GetTimestamp());
                    if(size.Width<=0||size.Height<=0||!enabled){dropped++;return;}
                    if((uint)size.Width!=width||(uint)size.Height!=height){dropped++;}
                    else{
                        using var texture=CaptureInterop.Texture(frame.Surface);
                        var desc=texture.Description;
                        if(desc.Width!=width||desc.Height!=height||desc.Format!=Format.R16G16B16A16_Float){dropped++;return;}
                        if(waitHandle!=0&&presented>0&&WaitForSingleObject(waitHandle,0)!=0){dropped++;return;}
                        context.CopyResource(copy!,texture);
                        hasSource=true;cachedLinear=true;
                        double age=Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency-frame.SystemRelativeTime.TotalMilliseconds;
                        CaptureAgeMilliseconds=age>=0&&age<60000?age:null;
                        Draw(0,true);
                    }
                }
                if((uint)size.Width!=width||(uint)size.Height!=height){Resize((uint)size.Width,(uint)size.Height);sender.Recreate(captureDevice!,DirectXPixelFormat.R16G16B16A16Float,bufferCount,size);}
            }catch(Exception ex){Error=ex.ToString();}
        }
    }
    public void DrawPattern(int mode=1){lock(gate){if(!disposed)Draw(Math.Clamp(mode,1,4),false);}}
    void Draw(int pattern,bool linear,bool redraw=false,ID3D11RenderTargetView? export=null,bool displayExport=false){
        bool dual=sink!=null&&export==null&&pattern==0&&!redraw;
        bool analyze=UseScene&&pattern==0&&(sceneTime==0||!redraw&&export==null);
        SetParameters(pattern,linear,export!=null&&!displayExport,analyze,displayExport);
        if(dual){
            try{BindMaster();}
            catch(Exception ex){SinkError=ex.Message;sink=null;ReleaseMaster();dual=false;}
        }
        if(!dual)context.OMSetRenderTargets(export??target!);
        context.RSSetViewport(0,0,width,height);
        bool simple=linear&&pattern==0&&!settings.SpatialHighlights&&Route==ProcessingPath.ReconstructSdr&&!hdr10&&displayLimit==0&&
            settings is {Comparison:Comparison.FullHdr,Gamma:0,Contrast:1,Shadow:1,Midtone:1,Adaptive:false,Correction:false,GamutExpansion:0};
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);context.VSSetShader(vs);context.PSSetShader(dual?dualPs!:simple?naturalPs:ps);
        context.PSSetConstantBuffer(0,constants);context.PSSetShaderResource(0,source!);
        if(swap!=null&&pattern==0&&!redraw&&export==null){
            CheckRange();
            if(parametersDirty)SetParameters(pattern,linear,false,false);
        }
        if(pendingQuery&&context.GetData(disjoint!,AsyncGetDataFlags.DoNotFlush,out QueryDataTimestampDisjoint timing)&&context.GetData(start!,AsyncGetDataFlags.DoNotFlush,out ulong t0)&&context.GetData(end!,AsyncGetDataFlags.DoNotFlush,out ulong t1)){
            if(!timing.Disjoint&&timing.Frequency>0)ShaderMilliseconds=(t1-t0)*1000.0/timing.Frequency;pendingQuery=false;
        }
        bool measure=swap!=null&&!pendingQuery&&export==null&&!redraw&&processed%16==0;
        if(measure){context.Begin(disjoint!);context.End(start!);}
        if(analyze)Analyze();
        if(UseScene)context.PSSetShaderResource(1,sceneView!);
        context.Draw(3,0);
        if(UseScene)context.PSSetShaderResource(1,null!);
        if(export!=null){}else if(redraw){cached++;lastCached=Stopwatch.GetTimestamp();}else{processed++;Interlocked.Exchange(ref lastRenderTicks,Stopwatch.GetTimestamp());}
        if(measure){context.End(end!);context.End(disjoint!);pendingQuery=true;}
        context.PSSetShaderResource(0,null!);
        if(dual)PublishMaster();
        if(export==null&&swap!=null){long t=Stopwatch.GetTimestamp();var result=swap.Present(0,PresentFlags.DoNotWait);PresentCallMilliseconds=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if(result.Code==unchecked((int)0x887A000A)){dropped++;return;}result.CheckError();
            if(result.Code!=0){dropped++;return;}
            presented++;Interlocked.Exchange(ref lastTicks,Stopwatch.GetTimestamp());
        }
    }
    public unsafe CapturedPair Snapshot(){
        lock(gate){
            if(disposed||!hasSource||!cachedLinear)throw new InvalidOperationException("Return to the game until at least one source frame has been captured.");
            var desc=copy!.Description;
            desc.BindFlags=BindFlags.RenderTarget;
            using var output=device.CreateTexture2D(desc);
            using var view=device.CreateRenderTargetView(output);
            Draw(0,true,export:view);
            context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
            desc.BindFlags=BindFlags.None;desc.Usage=ResourceUsage.Staging;desc.CPUAccessFlags=CpuAccessFlags.Read;
            using var staging=device.CreateTexture2D(desc);
            Half[] Read(ID3D11Texture2D texture){
                context.CopyResource(staging,texture);
                var data=context.Map(staging,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
                try{
                    int stride=checked((int)width*4);
                    var pixels=new Half[checked(stride*(int)height)];
                    for(int y=0;y<(int)height;y++)
                        new ReadOnlySpan<Half>((byte*)data.DataPointer+(long)y*data.RowPitch,stride).CopyTo(pixels.AsSpan(y*stride,stride));
                    return pixels;
                }finally{context.Unmap(staging,0);}
            }
            var original=Read(copy);
            var converted=Read(output);
            Draw(0,true,export:view,displayExport:true);
            context.OMSetRenderTargets((ID3D11RenderTargetView)null!);
            return new((int)width,(int)height,original,converted,sourceWhite,settings,Adapter,lastAcquired==0?0:Stopwatch.GetElapsedTime(lastAcquired).TotalMilliseconds,Route,Evidence,Read(output),displayLimit);
        }
    }
    // Explicit diagnostic path only: no readback in ordinary conversion.
    public unsafe Vector3[] TestPixels(Vector3[] encoded,ToneSettings tone,bool linear=false,ProcessingPath route=ProcessingPath.ReconstructSdr,double limit=0){
        lock(gate){
            if(width!=encoded.Length||height!=1)Resize((uint)encoded.Length,1);
            hasSource=false;Update(tone,200,route,limit);
            var pixels=new Half[encoded.Length*4];
            for(int i=0;i<encoded.Length;i++){pixels[i*4]=(Half)encoded[i].X;pixels[i*4+1]=(Half)encoded[i].Y;pixels[i*4+2]=(Half)encoded[i].Z;pixels[i*4+3]=(Half)1;}
            context.UpdateSubresource(pixels,copy!,0,(uint)(encoded.Length*8));hasSource=true;cachedLinear=linear;Draw(0,linear);
            return ReadTestPixels();
        }
    }
    // Read the existing offscreen target without uploading another source frame.
    public unsafe Vector3[] ReadTestPixels(){
        lock(gate){
            if(swap!=null||!hasSource)throw new InvalidOperationException("Offscreen diagnostic source required");
            var desc=back!.Description;desc.Usage=ResourceUsage.Staging;desc.BindFlags=BindFlags.None;desc.CPUAccessFlags=CpuAccessFlags.Read;
            using var staging=device.CreateTexture2D(desc);context.CopyResource(staging,back);
            var mapped=context.Map(staging,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None);
            try{var values=(Half*)mapped.DataPointer;var output=new Vector3[width*height];
                for(int y=0;y<height;y++)for(int x=0;x<width;x++){
                    int offset=(int)(y*mapped.RowPitch/2)+x*4;
                    output[y*width+x]=new((float)values[offset],(float)values[offset+1],(float)values[offset+2]);
                }
                return output;}finally{context.Unmap(staging,0);}
        }
    }
    // WGC close can synchronously wait on an HWND owner's dispatcher, especially
    // just after Closed. Never wait for that RPC on the window thread.
    public Task CaptureClosed {get;private set;}=Task.CompletedTask;
    void CloseCapture(GraphicsCaptureSession? retiring,Direct3D11CaptureFramePool? frames,IDirect3DDevice? wrapper){
        if(retiring==null&&frames==null&&wrapper==null)return;
        var previous=CaptureClosed;
        CaptureClosed=Task.Run(async ()=>{
            await previous.ConfigureAwait(false);
            try{retiring?.Dispose();}
            finally{try{frames?.Dispose();}finally{wrapper?.Dispose();}}
        });
        _=CaptureClosed.ContinueWith(t=>Debug.WriteLine(t.Exception),TaskContinuationOptions.OnlyOnFaulted);
    }
    public void Dispose(){
        // Detach first, then close capture outside the context lock (callbacks may be waiting for it).
        lock(gate){if(disposed)return;disposed=true;if(pool!=null)pool.FrameArrived-=FrameArrived;if(item!=null)item.Closed-=ItemClosed;}
        CloseCapture(session,pool,captureDevice);
        session=null;pool=null;captureDevice=null;
        lock(gate){context?.ClearState();context?.Flush();source?.Dispose();copy?.Dispose();target?.Dispose();back?.Dispose();if(waitHandle!=0)CloseHandle(waitHandle);swap?.Dispose();end?.Dispose();start?.Dispose();disjoint?.Dispose();DisposeRange();ReleaseAdvanced();constants?.Dispose();ps?.Dispose();vs?.Dispose();context?.Dispose();device?.Dispose();}
    }
}

