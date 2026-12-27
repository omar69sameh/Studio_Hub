using Briefcase.Central;
using Npgsql;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

static partial class Desktop
{
    // Never use a client's file name on disk. One immutable object per upload identity.
    sealed record Upload(Guid Id,string Project,string Author,string Digest,long Bytes,bool Ready)
    {
        public string PathIn(string root)=>Path.Combine(root,Project[8..],Id.ToString("N"));
    }

    static async Task<Upload?> Lookup(NpgsqlConnection conn,Guid id,bool write=false)
    {
        await using var q=new NpgsqlCommand("SELECT project,author,digest,bytes,ready FROM desktop_files WHERE id=$1"+
            (write?" FOR UPDATE":""),conn);
        q.Parameters.AddWithValue(id);
        await using var r=await q.ExecuteReaderAsync();
        return await r.ReadAsync()?new(id,r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.GetBoolean(4)):null;
    }

    static IEnumerable<JsonObject> References(JsonNode? node)
    {
        if(node is JsonObject obj)
        {
            if(obj.ContainsKey("FileRef"))yield return obj;
            foreach(var pair in obj)foreach(var item in References(pair.Value))yield return item;
        }
        else if(node is JsonArray list)
            foreach(var child in list)foreach(var item in References(child))yield return item;
    }

    static async Task<bool> ValidFiles(NpgsqlConnection conn,string key,JsonNode? prior,JsonNode next,Staff actor)
    {
        var old=References(prior).Select(x=>x["FileRef"]?.ToString()).ToHashSet();
        var known=new Dictionary<Guid,Upload>();
        foreach(var item in References(next))
        {
            if(!Guid.TryParseExact(item["FileRef"]?.ToString(),"D",out var id))return false;
            if(!known.TryGetValue(id,out var file))
            {
                file=await Lookup(conn,id);
                if(file==null || !file.Ready || file.Project!=key ||
                    (file.Author!=actor.Login && !old.Contains(id.ToString())))return false;
                known.Add(id,file);
            }
            if(item["Digest"]?.ToString()!=file.Digest || item["Size"]?.ToString()!=file.Bytes.ToString() ||
                item["Content"]!=null)return false;
        }
        return true;
    }

    static async Task<IResult> Download(NpgsqlConnection conn,Guid id,string root,HttpRequest request,bool package=false)
    {
        if(await Lookup(conn,id) is not {Ready:true} file)return Results.NotFound();
        var path=file.PathIn(root);
        if(!File.Exists(path)||new FileInfo(path).Length!=file.Bytes)return Results.StatusCode(503);
        request.HttpContext.Response.Headers["X-File-SHA256"]=file.Digest;
        return Results.File(path,package?"application/zip":"application/octet-stream",enableRangeProcessing:true);
    }

    static void MapFiles(WebApplication app,NpgsqlDataSource db,Func<HttpContext,Member> actor,string root)
    {
        System.IO.Directory.CreateDirectory(root);
        app.MapGet("/desktop/files/{id:guid}",async (HttpContext c,Guid id)=>{
            var member=actor(c);
            await using var conn=await db.OpenConnectionAsync();
            var people=await Directory(conn);
            var a=people.Single(x=>x.Login==member.Name);
            await using var find=new NpgsqlCommand("SELECT body FROM desktop_records WHERE key=(SELECT project FROM desktop_files WHERE id=$1)",conn);
            find.Parameters.AddWithValue(id);
            if(await find.ExecuteScalarAsync() is not string body ||
                !References(View("project:",JsonNode.Parse(body)!,a,people)).Any(x=>x["FileRef"]?.ToString()==id.ToString()))
                return Results.NotFound();
            return await Download(conn,id,root,c.Request);
        });
        app.MapPost("/desktop/files",async (HttpContext c,FileSpec spec)=>{
            var member=actor(c);
            if(spec.Project==null || !Regex.IsMatch(spec.Project,@"\ASH-[0-9]{3,9}\z") ||
               spec.Digest==null || !Regex.IsMatch(spec.Digest,@"\A[A-F0-9]{64}\z") ||
               spec.Size<0 || spec.Size>FileSpec.Limit)return Results.BadRequest();
            await using var conn=await db.OpenConnectionAsync();
            var people=await Directory(conn);
            var a=people.Single(x=>x.Login==member.Name);
            string key="project:"+spec.Project;
            await using var find=new NpgsqlCommand("SELECT body FROM desktop_records WHERE key=$1",conn);
            find.Parameters.AddWithValue(key);
            var body=await find.ExecuteScalarAsync() as string;
            if(body==null ? !Can(a,P.Intake) : !Visible(a,JsonNode.Parse(body)!,people) ||
                ((P)a.Permissions&(P.Intake|P.Brief|P.Deliver|P.SendCheckups|P.SubmitCreative|P.ManageMeetings|P.Assign|P.Updates|P.ClientFeedback|P.Memory|P.Finance|P.Work))==0)
                return Results.StatusCode(403);
            await using var insert=new NpgsqlCommand("""
                INSERT INTO desktop_files(project,author,digest,bytes) VALUES($1,$2,$3,$4)
                ON CONFLICT(project,author,digest) DO UPDATE SET bytes=desktop_files.bytes RETURNING id
                """,conn);
            insert.Parameters.AddWithValue(key);
            insert.Parameters.AddWithValue(member.Name);
            insert.Parameters.AddWithValue(spec.Digest);
            insert.Parameters.AddWithValue(spec.Size);
            var id=(Guid)(await insert.ExecuteScalarAsync())!;
            var file=(await Lookup(conn,id))!;
            if(file.Bytes!=spec.Size)return Results.Conflict();
            if(file.Ready && (!File.Exists(file.PathIn(root)) || new FileInfo(file.PathIn(root)).Length!=file.Bytes))
                return Results.StatusCode(503);
            var path=file.PathIn(root);
            var part=new FileInfo(path+".part");
            return Results.Ok(new FileTicket(id,file.Ready||File.Exists(path)?file.Bytes:part.Exists?part.Length:0,file.Ready));
        });
        app.MapPut("/desktop/files/{id:guid}",(HttpContext c,Guid id,long offset,string hash)=>
            Receive(db,actor(c),root,id,c.Request,offset,hash,null));
        app.MapPost("/desktop/files/{id:guid}/finish",(HttpContext c,Guid id,Guid? package)=>
            Receive(db,actor(c),root,id,c.Request,null,null,package));
    }

    static async Task<IResult> Receive(NpgsqlDataSource db,Member member,string root,Guid id,HttpRequest request,
        long? offset,string? hash,Guid? package)
    {
        var token=request.HttpContext.RequestAborted;
        byte[]? buffer=null;
        if(offset!=null)
        {
            if(request.ContentLength is not (>0 and <=FileSpec.Chunk))return Results.BadRequest();
            buffer=new byte[(int)request.ContentLength.Value];
            await request.Body.ReadExactlyAsync(buffer,token);
            if(Convert.ToHexString(SHA256.HashData(buffer))!=hash)return Results.BadRequest();
        }
        await using var conn=await db.OpenConnectionAsync(token);
        await using var tx=await conn.BeginTransactionAsync(token);
        if(await Lookup(conn,id,true) is not {} file || file.Author!=member.Name)return Results.NotFound();
        string path=file.PathIn(root),part=path+".part";
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if(buffer!=null)
        {
            if(file.Ready||File.Exists(path)||offset>file.Bytes-buffer.Length)return Results.Conflict();
            await using var output=new FileStream(part,FileMode.OpenOrCreate,FileAccess.Write,FileShare.Read,65536,true);
            if(output.Length!=offset)return Results.Conflict();
            output.Position=output.Length;
            await output.WriteAsync(buffer,token);
            output.Flush(true);
        }
        else
        {
            if(!file.Ready)
            {
                bool moved=File.Exists(path);
                if(!moved && file.Bytes==0 && !File.Exists(part))File.Create(part).Dispose();
                if(!moved && !File.Exists(part))return Results.Conflict();
                string digest;
                await using(var input=File.OpenRead(moved?path:part))
                {
                    if(input.Length!=file.Bytes)return Results.Conflict();
                    digest=Convert.ToHexString(await SHA256.HashDataAsync(input,token));
                }
                if(digest!=file.Digest)
                {
                    if(!moved)File.Delete(part);
                    return Results.UnprocessableEntity();
                }
                if(!moved)File.Move(part,path);
                await using var done=new NpgsqlCommand("UPDATE desktop_files SET ready=true WHERE id=$1",conn);
                done.Parameters.AddWithValue(id);
                await done.ExecuteNonQueryAsync(token);
            }
            if(package is Guid key)
            {
                await using var link=new NpgsqlCommand("""
                    INSERT INTO desktop_packages(id,project,author,content,file_id) VALUES($1,$2,$3,''::bytea,$4)
                    ON CONFLICT(id) DO UPDATE SET file_id=excluded.file_id WHERE desktop_packages.file_id=excluded.file_id
                    """,conn);
                link.Parameters.AddWithValue(key);
                link.Parameters.AddWithValue(file.Project);
                link.Parameters.AddWithValue(member.Name);
                link.Parameters.AddWithValue(id);
                if(await link.ExecuteNonQueryAsync(token)!=1)return Results.Conflict();
            }
        }
        await tx.CommitAsync(token);
        return Results.Ok();
    }
}
