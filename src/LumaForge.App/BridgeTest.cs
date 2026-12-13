using System.Diagnostics;
using System.IO;
using System.Text.Json;
using LumaForge.Core;
namespace LumaForge.App;
internal static class BridgeTest
{
    public static async Task<string> Run(string hostDll){
        bool released=false;int calls=0;var id=Guid.NewGuid();
        using var bridge=new BrowserBridge(signal=>{if(signal.Tabs==0&&signal.Items is {Length:0})released=true;Interlocked.Increment(ref calls);return Task.FromResult(new BrowserReply(false,"Unknown",signal.Tabs==2&&signal.Expand().Any(v=>v.Playing&&v.NativeHdrAvailable&&v.Transfer=="sdr"&&v.Tab==17)&&signal.Expand().Count()==2?"Protocol test acknowledged":"Unexpected tab count"));},"LumaForge.Test."+id.ToString("N"));
        var info=new ProcessStartInfo("dotnet"){RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        info.ArgumentList.Add(hostDll);info.ArgumentList.Add("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/");
        info.Environment["LUMAFORGE_TEST_PIPE_ID"]=id.ToString("N");
        using var process=Process.Start(info)??throw new IOException("Cannot start native host");
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            foreach(var site in new[]{"youtube.com","video"}){
            byte[] payload=JsonSerializer.SerializeToUtf8Bytes(new{site,tabs=2,items=new[]{new{playing=true,fullscreen=true,visible=true,transfer="sdr",nativeHdrAvailable=true,tab=17},new{playing=false,fullscreen=false,visible=false,transfer="unknown",nativeHdrAvailable=false,tab=18}}});await process.StandardInput.BaseStream.WriteAsync(BitConverter.GetBytes(payload.Length));await process.StandardInput.BaseStream.WriteAsync(payload);await process.StandardInput.BaseStream.FlushAsync();
            var header=new byte[4];await process.StandardOutput.BaseStream.ReadExactlyAsync(header,timeout.Token);int size=BitConverter.ToInt32(header);if(size<2||size>4096)throw new InvalidDataException("Invalid response frame");
            var bytes=new byte[size];await process.StandardOutput.BaseStream.ReadExactlyAsync(bytes,timeout.Token);var reply=JsonSerializer.Deserialize<BrowserReply>(bytes);
            if(reply?.Message!="Protocol test acknowledged"||reply.StreamStatus!="Unknown"||calls!=(site=="youtube.com"?1:2))throw new InvalidDataException("Native host/pipe round trip failed");
            }
            process.StandardInput.Close();await process.WaitForExitAsync(timeout.Token);if(!released||process.ExitCode!=0)throw new IOException("Host did not exit cleanly");
            return "PASS: Native Messaging framing → current-user named pipe → bounded reply; clean host EOF shutdown. No browser installed or display settings changed.";
        }catch(Exception ex){if(process.HasExited)throw new IOException($"Native host exited {process.ExitCode}: {await process.StandardError.ReadToEndAsync()}",ex);throw;}finally{if(!process.HasExited)process.Kill();}
    }
}
