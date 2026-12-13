using System.IO.Pipes;
using System.Text.Json;
using LumaForge.Core;
// Firefox supplies the manifest path followed by its extension ID.
bool firefox=args.Length>=2&&args[1]=="anyhdr@anyhdr.local"&&Path.IsPathFullyQualified(args[0]);
if(!firefox&&(args.Length==0||!System.Text.RegularExpressions.Regex.IsMatch(args[0],@"^chrome-extension://[a-p]{32}/$")))return 2;
string session=Guid.NewGuid().ToString("N");
string browser=firefox?"firefox":ParentBrowser.Identify();
string pipeName=Guid.TryParseExact(Environment.GetEnvironmentVariable("LUMAFORGE_TEST_PIPE_ID"),"N",out var diagnosticId)?"LumaForge.Test."+diagnosticId.ToString("N"):"LumaForge.Hdr.Browser";
using Stream input=Console.OpenStandardInput(),output=Console.OpenStandardOutput();
byte[] header=new byte[4];
// A browser can exit without delivering tabs.onRemoved. Release only this port's feed.
async Task Disconnect(){
    try{
        using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var timeout=new CancellationTokenSource(800);
        await pipe.ConnectAsync(timeout.Token);
        byte[] body=JsonSerializer.SerializeToUtf8Bytes(new BrowserSignal(session,"video",0,browser,Items:[]));
        await pipe.WriteAsync(BitConverter.GetBytes(body.Length),timeout.Token);
        await pipe.WriteAsync(body,timeout.Token);
        await pipe.ReadExactlyAsync(header,timeout.Token);
        int length=BitConverter.ToInt32(header);
        if(length is >0 and <=4096)await pipe.ReadExactlyAsync(new byte[length],timeout.Token);
    }catch(Exception e)when(e is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException){}
}
while(true){
    try{
        int first=input.Read(header,0,4);if(first==0){await Disconnect();return 0;}if(first<4)input.ReadExactly(header.AsSpan(first));
        int length=BitConverter.ToInt32(header);if(length<2||length>4096)return 3;
        byte[] payload=new byte[length];input.ReadExactly(payload);
        using var doc=JsonDocument.Parse(payload);var root=doc.RootElement;
        if(!root.TryGetProperty("site",out var site)||site.GetString() is not ("youtube.com" or "video")||!root.TryGetProperty("tabs",out var tabs)||!tabs.TryGetInt32(out int count)||count<0||count>200)return 3;
        bool Flag(string key)=>root.TryGetProperty(key,out var v)&&v.GetBoolean();
        var signal=new BrowserSignal(session,site.GetString()!,count,browser,Flag("playing"),Flag("paused"),Flag("visible"),Flag("fullscreen"),root.TryGetProperty("transfer",out var transfer)?transfer.GetString()??"unknown":"unknown",root.TryGetProperty("tab",out var tab)?tab.GetInt32():0);
        if(root.TryGetProperty("items",out var items)){
            if(items.ValueKind!=JsonValueKind.Array||items.GetArrayLength()>12)return 3;
            signal=signal with{Items=items.Deserialize<TabPlayback[]>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true})};
        }
        if(!signal.IsValid)return 3;
        BrowserReply reply;
        try{
            using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await pipe.ConnectAsync(deadline.Token);byte[] body=JsonSerializer.SerializeToUtf8Bytes(signal);if(body.Length>4096)return 3;await pipe.WriteAsync(BitConverter.GetBytes(body.Length),deadline.Token);await pipe.WriteAsync(body,deadline.Token);await pipe.FlushAsync(deadline.Token);
            await pipe.ReadExactlyAsync(header,deadline.Token);int size=BitConverter.ToInt32(header);if(size<2||size>4096)return 3;
            byte[] response=new byte[size];await pipe.ReadExactlyAsync(response,deadline.Token);reply=JsonSerializer.Deserialize<BrowserReply>(response)??throw new InvalidDataException();
        }catch(Exception ex)when(ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException){reply=new(false,"Unknown","Open AnyHDR as the same Windows user and enable the YouTube companion option");}
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(reply);output.Write(BitConverter.GetBytes(bytes.Length));output.Write(bytes);output.Flush();
    }catch(EndOfStreamException){return 0;}catch(Exception ex)when(ex is JsonException or InvalidOperationException or FormatException){return 3;}
}
