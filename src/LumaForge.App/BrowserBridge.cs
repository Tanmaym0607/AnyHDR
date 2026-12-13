using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using LumaForge.Core;
using LumaForge.Platform;
namespace LumaForge.App;
internal sealed class BrowserBridge:IDisposable
{
    readonly CancellationTokenSource stop=new();
    public BrowserBridge(Func<BrowserSignal,Task<BrowserReply>> handler,string pipeName="LumaForge.Hdr.Browser"){_=Task.Run(()=>Run(handler,pipeName));}
    async Task Run(Func<BrowserSignal,Task<BrowserReply>> handler,string pipeName){
        while(!stop.IsCancellationRequested){
            try{
                using var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(TimeSpan.FromSeconds(5));
                byte[] header=new byte[4];await pipe.ReadExactlyAsync(header,timeout.Token);int length=BitConverter.ToInt32(header);
                if(length<2||length>4096)continue;
                byte[] data=new byte[length];await pipe.ReadExactlyAsync(data,timeout.Token);var signal=JsonSerializer.Deserialize<BrowserSignal>(data);
                if(signal?.IsValid!=true)continue;
                var reply=await handler(signal);byte[] result=JsonSerializer.SerializeToUtf8Bytes(reply);await pipe.WriteAsync(BitConverter.GetBytes(result.Length),timeout.Token);await pipe.WriteAsync(result,timeout.Token);await pipe.FlushAsync(timeout.Token);
            }catch(OperationCanceledException){ }catch(Exception ex){Log.DebugRateLimited("browser-bridge",ex.Message,TimeSpan.FromMinutes(1));await Task.Delay(300);}
        }
    }
    public void Dispose(){stop.Cancel();}
}
