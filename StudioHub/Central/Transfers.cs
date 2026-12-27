using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Briefcase.Central;

public record FileSpec(string Project,string Digest,long Size)
{
    public const int Chunk=4*1024*1024;
    public const long Limit=256L*1024*1024*1024;
}
public record FileTicket(Guid Id,long Offset,bool Ready);
public record StoredFile(Guid Id,string Digest,long Size);

public sealed partial class Workspace
{
    public event Action<string>? TransferProgress;
    readonly SemaphoreSlim transfers=new(2);

    void Progress(string action,long bytes,long total)=>
        TransferProgress?.Invoke($"{action} · {100*bytes/Math.Max(1,total)}% · {bytes/1048576d:N1} / {total/1048576d:N1} MB");

    async Task<T> Transfer<T>(Func<Task<T>> work)
    {
        await transfers.WaitAsync();
        try
        {
            for(int attempt=0;;attempt++)
            {
                try{return await work();}
                catch(Exception ex) when(attempt<3 && (ex is TaskCanceledException ||
                    ex is HttpRequestException {StatusCode:null or HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout
                        or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout} ||
                    ex is HttpIOException))
                {
                    TransferProgress?.Invoke("Connection interrupted · Resuming transfer…");
                    await Task.Delay(500<<attempt);
                }
            }
        }
        finally{transfers.Release();}
    }

    public Task<StoredFile> Upload(string project,Stream input,Guid? package=null) =>
        Observe("Upload",()=>UploadCore(project,input,package));

    async Task<StoredFile> UploadCore(string project,Stream input,Guid? package)
    {
        long size=input.Length;
        if(size>FileSpec.Limit)throw new IOException("Select a file up to 256 GB.");
        TransferProgress?.Invoke("Checking file…");
        input.Position=0;
        string digest=Convert.ToHexString(await SHA256.HashDataAsync(input));
        var spec=new FileSpec(project,digest,size);
        return await Transfer(async ()=>{
            var ticket=await Post<FileTicket>("desktop/files",spec);
            var url=$"desktop/files/{ticket.Id}";
            input.Position=ticket.Offset;
            Progress("Uploading",input.Position,size);
            if(input.Position<size)
            {
                byte[] buffer=new byte[FileSpec.Chunk];
                while(input.Position<size)
                {
                    long offset=input.Position;
                    int count=(int)Math.Min(size-offset,buffer.Length);
                    await input.ReadExactlyAsync(buffer.AsMemory(0,count));
                    string hash=Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0,count)));
                    using var part=new ByteArrayContent(buffer,0,count);
                    using var sent=await http.PutAsync($"{url}?offset={offset}&hash={hash}",part);
                    sent.EnsureSuccessStatusCode();
                    Progress("Uploading",input.Position,size);
                }
            }
            if(!ticket.Ready||package!=null)
            {
                TransferProgress?.Invoke("Verifying upload…");
                // Only the server's full-file check may need more than the usual 30 seconds.
                using var verify=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})
                    {BaseAddress=http.BaseAddress, Timeout=TimeSpan.FromMinutes(30)};
                foreach(var header in http.DefaultRequestHeaders)
                    verify.DefaultRequestHeaders.TryAddWithoutValidation(header.Key,header.Value);
                using var sent=await verify.PostAsync(url+"/finish"+(package==null?"":"?package="+package),null);
                if(sent.StatusCode==HttpStatusCode.UnprocessableEntity)
                    throw new IOException("File verification failed. Check the original and retry.");
                sent.EnsureSuccessStatusCode();
            }
            return new StoredFile(ticket.Id,digest,size);
        });
    }

    public Task<bool> Download(Guid id,string destination,StoredFile? expected=null)=>
        Observe("Download",()=>DownloadCore(id,destination,expected));

    Task<bool> DownloadCore(Guid id,string destination,StoredFile? expected)=>Transfer(async ()=>{
        string url=expected==null?$"desktop/packages/{id}":$"desktop/files/{id}";
        string temp=destination+".part";
        long offset=System.IO.File.Exists(temp)?new FileInfo(temp).Length:0;
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        if(offset>0)request.Headers.Range=new RangeHeaderValue(offset,null);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead);
        if(offset>0 && response.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            System.IO.File.Delete(temp);
            throw new HttpRequestException("Restarting stale partial download.");
        }
        response.EnsureSuccessStatusCode();
        if(response.StatusCode!=HttpStatusCode.PartialContent)offset=0;
        else if(response.Content.Headers.ContentRange?.From!=offset)throw new IOException("Invalid download range.");
        var digest=response.Headers.TryGetValues("X-File-SHA256",out var values)?values.Single():null;
        if(expected!=null && digest!=expected.Digest)throw new IOException("File identity changed.");
        long size=offset+(response.Content.Headers.ContentLength??throw new IOException("Missing file size."));
        bool valid;
        await using(var output=new FileStream(temp,offset==0?FileMode.Create:FileMode.Open,FileAccess.ReadWrite,FileShare.None,65536,true))
        {
            output.Position=offset;
            await using var stream=await response.Content.ReadAsStreamAsync();
            var buffer=new byte[131072];
            using var stall=new CancellationTokenSource();
            long last=-1;
            while(true)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(30));
                int count=await stream.ReadAsync(buffer,stall.Token);
                if(count==0)break;
                await output.WriteAsync(buffer.AsMemory(0,count));
                if(output.Position/FileSpec.Chunk!=last || output.Position==size)
                {
                    last=output.Position/FileSpec.Chunk;
                    Progress("Downloading",output.Position,size);
                }
            }
            output.Position=0;
            valid=output.Length==size && (expected==null||expected.Size==size) &&
                (digest==null || Convert.ToHexString(await SHA256.HashDataAsync(output))==digest);
        }
        if(!valid)
        {
            System.IO.File.Delete(temp);
            throw new IOException("Download verification failed. Retry the download.");
        }
        System.IO.File.Move(temp,destination);
        return true;
    });
}
