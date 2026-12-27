using Briefcase.Central;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;

public sealed record BriefAttachment
{
    readonly byte[]? bytes;
    readonly Func<string>? resolve;
    Func<string>? fallback;
    string? uploadedDigest;
    internal void OnUploaded(string digest,Func<string> download)
    {
        fallback=download;
        uploadedDigest=digest;
    }
    string LocalPath()
    {
        try{return resolve!();}
        catch(IOException) when(fallback!=null){return fallback();}
    }
    public string Name {get;init;}
    internal long Length {get;}
    internal bool Previewable=>Length<=64L*1024*1024;
    internal StoredFile? Reference {get;}
    [JsonConstructor]
    public BriefAttachment(string Name,byte[] Content)
    {
        this.Name=Name;
        bytes=Content;
        Length=Content.LongLength;
    }
    internal BriefAttachment(string name,long size,Func<string> path,StoredFile? reference=null)
    {
        Name=name;
        Length=size;
        resolve=path;
        Reference=reference;
    }
    public byte[] Content
    {
        get=>bytes??(Previewable?File.ReadAllBytes(LocalPath()):throw new IOException("Save a copy to open this large file."));
        init=>bytes=value;
    }
    public override string ToString()=>Name;
    internal Stream Open()=>bytes!=null?new MemoryStream(bytes,false):File.OpenRead(LocalPath());
    internal string Digest()
    {
        if(Reference!=null)return Reference.Digest;
        if(uploadedDigest!=null)return uploadedDigest;
        using var stream=Open();
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal void SaveCopy(string path,bool replace=false)
    {
        using var source=Open();
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var target=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))source.CopyTo(target);
            File.Move(tmp,path,replace);
        }
        finally{File.Delete(tmp);}
    }
}

internal sealed partial class DemoStore
{
    internal event Action<string>? FileProgress;
    readonly ConditionalWeakTable<BriefAttachment,Binding> bindings=new();
    sealed record Binding(string Project,StoredFile? File);
    int? intakeNumber;
    internal void PrepareFiles(string? project,BriefAttachment[] files)
    {
        if(!Connected || files.Length==0)return;
        project??=$"SH-{intakeNumber??=Send(c=>c.ReserveProjectNumber()):000}";
        foreach(var file in files)Bind(project,file);
    }
    StoredFile? Bind(string project,BriefAttachment file)
    {
        if(bindings.TryGetValue(file,out var cached) && cached.Project==project)return cached.File;
        using var source=file.Open();
        var uploaded=Send(c=>c.Upload(project,source));
        file.OnUploaded(uploaded.Digest,()=>Resolve(uploaded));
        bindings.AddOrUpdate(file,new(project,uploaded));
        return uploaded;
    }
    internal BriefAttachment StageArchive(string path)
    {
        var zip=Path.Combine(temporaryRoot!,Guid.NewGuid()+".zip");
        try
        {
            bool any=false;
            using(var archive=ZipFile.Open(zip,ZipArchiveMode.Create))
                foreach(var (source,name) in BriefFolder.FolderFiles(archive,path))
                {
                    archive.CreateEntryFromFile(source,name,CompressionLevel.Fastest);
                    any=true;
                }
            if(!any)throw new ArgumentException("Choose a folder containing at least one file.");
            return new(Path.GetFileName(Path.TrimEndingDirectorySeparator(path))+".zip",new FileInfo(zip).Length,()=>zip);
        }
        catch{File.Delete(zip);throw;}
    }
    JsonSerializerOptions NetworkJson(string project)
    {
        var options=new JsonSerializerOptions(JsonOptions);
        options.Converters.Add(new SharedAttachment(this,project));
        return options;
    }
    readonly object downloadLock=new();
    string Resolve(StoredFile stored)
    {
        lock(downloadLock)
        {
            var path=Path.Combine(temporaryRoot!,stored.Id.ToString("N"));
            if(!File.Exists(path))Send(c=>c.Download(stored.Id,path,stored));
            return path;
        }
    }
    sealed class SharedAttachment(DemoStore store,string project):JsonConverter<BriefAttachment>
    {
        public override BriefAttachment Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {
            using var doc=JsonDocument.ParseValue(ref reader);
            var item=doc.RootElement;
            string name=item.GetProperty("Name").GetString()!;
            StoredFile? stored=null;
            BriefAttachment file;
            if(item.TryGetProperty("FileRef",out var id))
            {
                stored=new(id.GetGuid(),item.GetProperty("Digest").GetString()!,item.GetProperty("Size").GetInt64());
                file=new(name,stored.Size,()=>store.Resolve(stored),stored);
            }
            else file=new(name,item.GetProperty("Content").GetBytesFromBase64());
            store.bindings.Add(file,new(project,stored));
            return file;
        }
        public override void Write(Utf8JsonWriter writer,BriefAttachment file,JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("Name",file.Name);
            if(store.Bind(project,file) is {} stored)
            {
                writer.WriteString("FileRef",stored.Id);
                writer.WriteString("Digest",stored.Digest);
                writer.WriteNumber("Size",stored.Size);
            }
            else writer.WriteBase64String("Content",file.Content);
            writer.WriteEndObject();
        }
    }
}
