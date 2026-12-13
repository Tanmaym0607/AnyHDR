using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
namespace LumaForge.Engine;
internal static unsafe class CaptureInterop
{
    [DllImport("combase.dll",CharSet=CharSet.Unicode)]static extern int WindowsCreateString(string value,int length,out nint result);
    [DllImport("combase.dll")]static extern int WindowsDeleteString(nint value);
    [DllImport("combase.dll")]static extern int RoGetActivationFactory(nint name,in Guid iid,out nint factory);
    [DllImport("d3d11.dll")]static extern int CreateDirect3D11DeviceFromDXGIDevice(nint device,out nint result);
    // IGraphicsCaptureSession5 (newer than our 19041 projection). Request delivery
    // on source changes with no extra interval. Unsupported systems keep OS defaults.
    public static string RequestSourceCadence(GraphicsCaptureSession session){
        var iid=new Guid("67c0ea62-1f85-5061-925a-239be0ac09cb");
        if(session is not WinRT.IWinRTObject obj||Marshal.QueryInterface(obj.NativeObject.ThisPtr,ref iid,out var api)<0)return "OS default";
        try{
            var table=*(nint**)api;
            var get=(delegate* unmanaged[Stdcall]<nint,long*,int>)table[6];
            var set=(delegate* unmanaged[Stdcall]<nint,long,int>)table[7];
            long prior=0,actual=0;
            if(get(api,&prior)<0||set(api,0)<0||get(api,&actual)<0)return "OS controlled";
            return $"{prior/10000d:0.###} → {actual/10000d:0.###} ms";
        }finally{Marshal.Release(api);}
    }
    public static GraphicsCaptureItem ForWindow(nint window){
        const string name="Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(name,name.Length,out var str));
        nint factory=0,item=0;
        try{
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(str,new Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"),out factory));
            Guid iid=new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint,nint,Guid*,nint*,int>)(*(nint**)factory)[3])(factory,window,&iid,&item));
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(item);
        }finally{if(item!=0)Marshal.Release(item);if(factory!=0)Marshal.Release(factory);WindowsDeleteString(str);}
    }
    public static IDirect3DDevice Wrap(ID3D11Device device){using var dxgi=device.QueryInterface<IDXGIDevice>();Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer,out var ptr));try{return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(ptr);}finally{Marshal.Release(ptr);}}
    public static ID3D11Texture2D Texture(IDirect3DSurface surface){
        nint ptr=WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(surface),access=0,texture=0;
        try{Guid accessId=new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");Marshal.ThrowExceptionForHR(Marshal.QueryInterface(ptr,ref accessId,out access));Guid iid=typeof(ID3D11Texture2D).GUID;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)(*(nint**)access)[3])(access,&iid,&texture));
            return new ID3D11Texture2D(texture);
        }finally{if(access!=0)Marshal.Release(access);Marshal.Release(ptr);}
    }
}
