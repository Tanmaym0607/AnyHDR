using System.Buffers.Binary;
using System.Runtime.InteropServices;
using LumaForge.Core;

namespace LumaForge.Platform;

// Query only the SDR association. Never install a profile or derive a TRC from the HDR association.
public readonly record struct SdrReference(double Gamma,string Description,SdrGamut Colors=SdrGamut.Automatic){
    public static SdrReference Fallback=>new(2.2,"Approximation · standard SDR reference, no supported SDR profile curve");
    [DllImport("Mscms.dll",ExactSpelling=true)]
    static extern int ColorProfileGetDisplayDefault(int scope,Dxgi.LUID adapter,uint source,int type,int subtype,out nint path);
    [DllImport("kernel32.dll")]static extern nint LocalFree(nint memory);
    public static SdrReference Read(MonitorInfo monitor){
        if(!monitor.HasDisplayConfigIds||!OperatingSystem.IsWindowsVersionAtLeast(10,0,20348))return Fallback;
        try{
            foreach(int scope in new[]{1,0}){
                // CPT_ICC, CPST_STANDARD_DISPLAY_COLOR_MODE, current user then machine.
                int hr=ColorProfileGetDisplayDefault(scope,monitor.DisplayConfigAdapterId,monitor.DisplayConfigSourceId,0,7,out var ptr);
                if(ptr==0)continue;
                string? file;
                try{file=Marshal.PtrToStringUni(ptr);}finally{LocalFree(ptr);}
                if(hr<0||string.IsNullOrEmpty(file))continue;
                var path=Path.Combine(Environment.SystemDirectory,"spool","drivers","color",Path.GetFileName(file));
                using var stream=File.OpenRead(path);
                if(stream.Length is <132 or >4194304)return Fallback;
                byte[] data=new byte[(int)stream.Length];stream.ReadExactly(data);
                var gamut=Primaries(data);
                double? power=Power(data);
                string curve=power switch{null=>"standard SDR approximation",0=>"sRGB transfer",_=>$"neutral exponent {power:F3}"};
                return new(power??2.2,$"SDR ICC {Path.GetFileName(path)} · {curve}",gamut);
            }
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or EntryPointNotFoundException or DllNotFoundException){
            Log.DebugRateLimited("sdr-profile",ex.Message,TimeSpan.FromMinutes(1));
        }
        return Fallback;
    }
    // Compare all three D50-adapted colorants. An installed file or its name alone is insufficient.
    public static SdrGamut Primaries(ReadOnlySpan<byte> data){
        static uint U32(ReadOnlySpan<byte> s)=>BinaryPrimitives.ReadUInt32BigEndian(s);
        if(data.Length<132||U32(data)!=data.Length||!data.Slice(36,4).SequenceEqual("acsp"u8)
            ||!data.Slice(12,8).SequenceEqual("mntrRGB "u8))return SdrGamut.Automatic;
        uint count=U32(data[128..]);if(count>256||132+12*count>data.Length)return SdrGamut.Automatic;
        ReadOnlySpan<double> p3=[.5151,.2412,-.001,.292,.6922,.0419,.1572,.0666,.7844];
        ReadOnlySpan<double> srgb=[.436,.2225,.0139,.3851,.7169,.0971,.1431,.0606,.7142];
        int seen=0;double dp=0,ds=0;
        for(int i=0;i<count;i++){
            var tag=data[(132+12*i)..];
            int index=U32(tag) switch{0x7258595A=>0,0x6758595A=>1,0x6258595A=>2,_=>-1};
            if(index<0)continue;
            uint offset=U32(tag[4..]),size=U32(tag[8..]);
            if((seen&(1<<index))!=0||offset<132+12*count||offset>data.Length||size<20||size>data.Length-offset)return SdrGamut.Automatic;
            var xyz=data[(int)offset..];if(!xyz[..4].SequenceEqual("XYZ "u8))return SdrGamut.Automatic;
            for(int j=0;j<3;j++){
                double v=BinaryPrimitives.ReadInt32BigEndian(xyz[(8+4*j)..])/65536d;
                dp=Math.Max(dp,Math.Abs(v-p3[index*3+j]));ds=Math.Max(ds,Math.Abs(v-srgb[index*3+j]));
            }
            seen|=1<<index;
        }
        return seen!=7?SdrGamut.Automatic:dp<.012?SdrGamut.P3:ds<.012?SdrGamut.Srgb:SdrGamut.Automatic;
    }
    static double Sampled(ReadOnlySpan<byte> trc){
        uint n=BinaryPrimitives.ReadUInt32BigEndian(trc[8..]);
        if(n<128||n>65536||12+n*2>trc.Length)return -1;
        double prior=0,sum=0,sq=0,srgbError=0;
        for(int i=0;i<n;i++){
            double x=i/(n-1d),v=BinaryPrimitives.ReadUInt16BigEndian(trc[(12+i*2)..])/65535d;
            if(v<prior||i==0&&v>.001||i==n-1&&v<.999)return -1;
            prior=v;
            srgbError=Math.Max(srgbError,Math.Abs(v-ToneMapping.Decode(x)));
            if(x>.1&&x<.9){sum+=Math.Log(x)*Math.Log(Math.Max(1e-6,v));sq+=Math.Log(x)*Math.Log(x);}
        }
        if(srgbError<.001)return 0;
        double g=sum/sq;
        for(int i=0;i<n;i++){
            double v=BinaryPrimitives.ReadUInt16BigEndian(trc[(12+i*2)..])/65535d;
            if(Math.Abs(v-Math.Pow(i/(n-1d),g))>.002)return -1;
        }
        return Math.Round(g,3);
    }
    // ICC.1 table 68, types 3 and 4. Require the sRGB coefficients, including a
    // zero offset for both segments on type 4, within fixed-point rounding.
    static bool IsSrgb(ReadOnlySpan<byte> trc){
        int type=BinaryPrimitives.ReadUInt16BigEndian(trc[8..]);
        if(type is not (3 or 4))return false;
        int n=type==3?5:7;
        if(trc.Length<12+4*n)return false;
        ReadOnlySpan<double> expected=[2.4,1/1.055,.055/1.055,1/12.92,.04045,0,0];
        for(int i=0;i<n;i++)
            if(Math.Abs(BinaryPrimitives.ReadInt32BigEndian(trc[(12+4*i)..])-expected[i]*65536)>2)return false;
        return true;
    }
    // Accept only three agreeing neutral curves. Zero denotes piecewise sRGB.
    public static double? Power(ReadOnlySpan<byte> data){
        static uint U32(ReadOnlySpan<byte> s)=>BinaryPrimitives.ReadUInt32BigEndian(s);
        static int U16(ReadOnlySpan<byte> s)=>BinaryPrimitives.ReadUInt16BigEndian(s);
        if(data.Length<132||U32(data)!=data.Length||!data.Slice(36,4).SequenceEqual("acsp"u8)
            ||!data.Slice(12,8).SequenceEqual("mntrRGB "u8))return null;
        uint count=U32(data[128..]);if(count>256||132+12*count>data.Length)return null;
        int seen=0;double response=0;
        for(int i=0;i<count;i++){
            var tag=data[(132+12*i)..];
            int bit=U32(tag) switch{0x72545243=>1,0x67545243=>2,0x62545243=>4,_=>0};
            if(bit==0)continue;
            uint offset=U32(tag[4..]),size=U32(tag[8..]);
            if((seen&bit)!=0||offset<132+12*count||offset>data.Length||size<14||size>data.Length-offset)return null;
            var trc=data.Slice((int)offset,(int)size);
            double gamma=U32(trc) switch{
                0x63757276 when U32(trc[8..])==1=>U16(trc[12..])==0?-1:U16(trc[12..])/256d,
                0x63757276=>Sampled(trc),
                0x70617261 when size>=16&&U16(trc[8..])==0&&U32(trc[12..])!=0=>U32(trc[12..])/65536d,
                0x70617261 when IsSrgb(trc)=>0,
                _=>-1
            };
            if(gamma!=0&&gamma is <2 or >2.61||seen!=0&&Math.Abs(gamma-response)>.003)return null;
            seen|=bit;response=gamma;
        }
        return seen==7?response:null;
    }
}
