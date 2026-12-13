using System.Globalization;
using System.Windows.Data;
using LumaForge.Core;
namespace LumaForge.App;
public sealed class BrowserModeLabel:IValueConverter {
    public object Convert(object value,Type type,object parameter,CultureInfo culture)=>value switch{
        ConversionMode.Automatic=>"Automatic",
        ConversionMode.ForceSdrToHdr=>"SDR to HDR · explicit SDR override",
        ConversionMode.GammaOnly=>"SDR gamma only",
        ConversionMode.NativeHdrCorrection=>"Native HDR correction",
        ConversionMode.NativeHdrPassthrough=>"Native HDR passthrough",
        ConversionMode.Disabled=>"Disabled",
        SourceStatus.Unknown=>"Unknown",
        SourceStatus.ConfirmedSdr=>"SDR · confirmed",
        SourceStatus.ConfirmedNativeHdr=>"Native HDR · confirmed",
        SourceStatus.WindowsAutoHdr=>"Windows Auto HDR · confirmed",
        SourceStatus.NvidiaRtxHdr=>"NVIDIA RTX HDR · confirmed",
        SourceStatus.OtherHdr=>"Other HDR processing · confirmed",
        SourceStatus.ProbableHdr=>"Likely HDR · settings hint",
        SourceStatus.ProbableSdr=>"Likely SDR · settings hint",
        BrowserMode.HdrOnly=>"Native HDR Only",
        BrowserMode.Smart=>"Smart",
        _=>"Off"
    };
    public object ConvertBack(object value,Type type,object parameter,CultureInfo culture)=>throw new NotSupportedException();
}
