namespace LumaForge.Core;
public sealed record TabPlayback(int Tab,bool Playing,bool Paused,bool Visible,bool Fullscreen,string Transfer,bool NativeHdrAvailable=false,bool Skip=false,string? ProbeId=null);
public sealed record BrowserSignal(string Session,string Site,int Tabs,string Browser="Unknown",bool Playing=false,bool Paused=false,bool Visible=false,bool Fullscreen=false,string Transfer="unknown",int Tab=0,TabPlayback[]? Items=null,bool NativeHdrAvailable=false,bool Skip=false,string? ProbeId=null)
{
    public IEnumerable<BrowserSignal> Expand(){
        if(Items==null){yield return this;yield break;}
        foreach(var item in Items)yield return this with{Items=null,Tab=item.Tab,Playing=item.Playing,Paused=item.Paused,Visible=item.Visible,Fullscreen=item.Fullscreen,Transfer=item.Transfer,NativeHdrAvailable=item.NativeHdrAvailable,Skip=item.Skip,ProbeId=item.ProbeId};
    }
    public bool IsValid=> (ProbeId==null||Guid.TryParseExact(ProbeId,"N",out _))&&(Items==null||Items.Length<=12&&Items.All(i=>i!=null)&&Expand().All(s=>s.IsValid))&&Guid.TryParseExact(Session,"N",out _)&&Site is ("youtube.com" or "video")&&Tabs>=0&&Tabs<=200&&Tab>=0&&!(Paused&&Playing)&&Transfer is ("pq" or "hlg" or "sdr" or "unknown")&&Browser is {Length:<=64}&&(Browser=="Unknown"||BrowserPolicy.Identify(Browser)!=null);
}
public sealed record BrowserReply(bool HdrActive,string StreamStatus,string Message,int[]? RefreshTabs=null,string[]? ProbeTokens=null);
