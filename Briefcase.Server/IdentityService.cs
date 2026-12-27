using System.Collections.Concurrent;
using System.Security.Cryptography;
using Briefcase.Central;
using Microsoft.AspNetCore.Identity;
using Npgsql;

record Member(string Name,string Role,Rights Rights,bool MustChange,int Revision,string Device="Unknown",string Version="Unknown",bool Progress=false)
{
    public bool Can(Rights permission) => Rights.HasFlag(permission);
}

sealed partial class IdentityService(NpgsqlDataSource db, PasswordHasher<string> hasher)
{
    record Ticket(Member User,string Fingerprint,int DeviceVersion,long Generation,DateTime Expires,DateTime Seen);
    readonly ConcurrentDictionary<string,Ticket> sessions = new();
    static string Secret(int count=32) => Convert.ToHexString(RandomNumberGenerator.GetBytes(count));
    static NpgsqlCommand Sql(NpgsqlConnection conn,string query,params object[] args)
    {
        var cmd = new NpgsqlCommand(query,conn);
        foreach (var value in args) cmd.Parameters.AddWithValue(value);
        return cmd;
    }

    readonly AsyncLocal<string?> requestDevice=new();
    async Task Log(NpgsqlConnection conn,string actor,string action,string detail)
    {
        await using var cmd = Sql(conn,"INSERT INTO access_log(actor,action,detail,device) VALUES ($1,$2,$3,$4)",actor,action,detail,requestDevice.Value??"Unknown");
        await cmd.ExecuteNonQueryAsync();
    }

    public void Configure(WebApplication app)
    {
        app.Use(async (ctx,next) =>
        {
            var request=ctx.Request;
            ctx.Response.Headers.CacheControl="no-store";
            if (request.Host.Host!="127.0.0.1" || request.Headers.ContainsKey("Origin"))
            { ctx.Response.StatusCode=403; return; }
            var key=request.Headers["X-Device-Key"].ToString();
            if (key.Length!=64 || !key.All(char.IsAsciiHexDigit))
            { ctx.Response.StatusCode=401; return; }
            var fingerprint=Convert.ToHexString(SHA256.HashData(Convert.FromHexString(key)));
            ctx.Items["device"]=fingerprint;
            if (request.Path=="/login") { await next(); return; }
            var token=request.Headers.Authorization.ToString();
            if (!sessions.TryGetValue(token,out var ticket) || ticket.Fingerprint!=fingerprint ||
                ticket.Expires<=DateTime.UtcNow || !await Current(ticket,IsRemote(ctx)))
            { ctx.Response.StatusCode=401; return; }
            sessions.TryUpdate(token,ticket with { Seen=DateTime.UtcNow },ticket);
            var user=ticket.User;
            requestDevice.Value=user.Device;
            if (request.Path!="/password" && request.Path!="/session" &&
                (user.MustChange || (request.Path!="/telemetry" && request.Path.StartsWithSegments("/access") != (user.Role=="Developer"))))
            { ctx.Response.StatusCode=403; return; }
            ctx.Items["user"]=user;
            await next();
        });
        app.MapPost("/login",SignIn);
        app.MapGet("/session",()=>Results.NoContent());
        app.MapDelete("/session",async (HttpContext context)=>{
            var actor=(Member)context.Items["user"]!;
            await using var conn=await db.OpenConnectionAsync();
            await Log(conn,actor.Name,"Signed out","Session ended");
            sessions.TryRemove(context.Request.Headers.Authorization.ToString(),out _);
            return Results.NoContent();
        });
        app.MapPost("/password",ChangePassword);
        app.MapPost("/telemetry",(HttpContext ctx,Fault fault)=>Monitoring.Report(db,(Member)ctx.Items["user"]!,fault));
        var access=app.MapGroup("/access");
        access.AddEndpointFilter(async (ctx,next) =>
            ctx.HttpContext.Items["user"] is Member {Role:"Developer",MustChange:false}
                ? await next(ctx) : Results.StatusCode(403));
        access.MapGet("",Panel);
        access.MapGet("/activity",(DateOnly start,DateOnly end)=>Monitoring.Activity(db,start,end));
        access.MapGet("/health",()=>Monitoring.Read(db));
        access.MapPost("/issue",(HttpContext c,IssueChange input)=>Monitoring.Change(db,(Member)c.Items["user"]!,input));
        access.MapPost("/member",(Profile profile)=>Save(profile,false));
        access.MapPost("/signout",SignOut);
        access.MapPost("/reset",(Profile profile)=>Save(profile,true));
        access.MapPost("/device",Approve);
    }

    static bool IsRemote(HttpContext ctx)=>ctx.Request.Headers["X-Briefcase-Network"].ToString()=="remote";

    async Task<bool> Current(Ticket ticket,bool remote)
    {
        await using var cmd=db.CreateCommand("""
            SELECT 1 FROM members m CROSS JOIN devices d
            WHERE m.name=$1 AND m.revision=$2 AND NOT m.suspended AND d.key_hash=$3 AND d.revision=$4 AND m.generation=$5
              AND (NOT $6 OR m.role='Developer' OR (d.mode='Personal' AND d.remote_allowed))
              AND CASE WHEN m.role='Developer' THEN d.primary_device OR d.mode='Developer'
                       ELSE d.mode='Studio' OR (d.mode='Personal' AND d.owner_name=m.name) END
            """);
        cmd.Parameters.AddWithValue(ticket.User.Name);
        cmd.Parameters.AddWithValue(ticket.User.Revision);
        cmd.Parameters.AddWithValue(ticket.Fingerprint);
        cmd.Parameters.AddWithValue(ticket.DeviceVersion);
        cmd.Parameters.AddWithValue(ticket.Generation);
        cmd.Parameters.AddWithValue(remote);
        return await cmd.ExecuteScalarAsync()!=null;
    }

    async Task<IResult> SignIn(HttpContext ctx,Login login)
    {
        if (login.Name is not {Length:>0 and <=160} || (!ValidName(login.Name) && !login.Name.Contains('@')) || login.Password is not {Length:>0 and <=128})
            return Results.Unauthorized();
        var hash=(string)ctx.Items["device"]!;
        var label=Uri.UnescapeDataString(ctx.Request.Headers["X-Device-Name"].ToString());
        if (string.IsNullOrWhiteSpace(label) || label.Length>80 || label.Any(char.IsControl)) return Results.BadRequest();
        requestDevice.Value=label;
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        Member user;
        bool valid,upgrade;
        await using (var lookup=Sql(conn,"""
            SELECT role,password_hash,rights,must_change,revision,locked_until>now(),name
            FROM members WHERE (name=$1 OR login_email=$1) AND NOT suspended FOR UPDATE
            """,login.Name))
        await using (var r=await lookup.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return Results.Unauthorized();
            if (r[5] is true) return Results.StatusCode(429);
            var role=r.GetString(0);
            user=new(r.GetString(6),role,r.IsDBNull(2) ? Access.Defaults.GetValueOrDefault(role) : (Rights)r.GetInt32(2),
                r.GetBoolean(3),r.GetInt32(4));
            var stored=r.GetString(1);
            upgrade=stored.StartsWith("desktop:",StringComparison.Ordinal);
            valid=upgrade?LauncherAccounts.Matches(stored,login.Password):
                hasher.VerifyHashedPassword(user.Name,stored,login.Password)!=PasswordVerificationResult.Failed;
        }
        if (!valid)
        {
            await using var fail=Sql(conn,"""
                UPDATE members SET failures=(failures+1)%5,
                  locked_until=CASE WHEN failures>=4 THEN now()+interval '5 minutes' END WHERE name=$1
                """,user.Name);
            await fail.ExecuteNonQueryAsync();
            await using var locked=Sql(conn,"SELECT locked_until IS NOT NULL FROM members WHERE name=$1",user.Name);
            await Log(conn,user.Name,(await locked.ExecuteScalarAsync()) is true ? "Account locked" : "Sign-in failed",label);
            await tx.CommitAsync();
            return Results.Unauthorized();
        }
        await using var clear=Sql(conn,"UPDATE members SET failures=0,locked_until=NULL WHERE name=$1",user.Name);
        await clear.ExecuteNonQueryAsync();
        if(upgrade)
        {
            await using var migrate=Sql(conn,"UPDATE members SET password_hash=$2 WHERE name=$1",user.Name,hasher.HashPassword(user.Name,login.Password));
            await migrate.ExecuteNonQueryAsync();
        }
        // The developer row lock serializes first enrollment, including a previously pending workstation.
        var platform=Uri.UnescapeDataString(ctx.Request.Headers["X-Platform"].ToString());
        var build=ctx.Request.Headers["X-Version"].ToString();
        if (platform.Length>120 || platform.Any(char.IsControl) || build.Length>40 || build.Any(char.IsControl))
            return Results.BadRequest();
        await using var register=Sql(conn,"""
            INSERT INTO devices(key_hash,label,requested_by,mode,platform,app_version) VALUES ($1,$2,$3,'Pending',$4,$5)
            ON CONFLICT(key_hash) DO UPDATE SET seen=now(),platform=$4,app_version=$5
            """,hash,label,user.Name,platform,build);
        await register.ExecuteNonQueryAsync();
        if (user.Role=="Developer" && !IsRemote(ctx))
        {
            await using var first=Sql(conn,"""
                UPDATE devices SET primary_device=true, mode='Developer',revision=revision+1
                WHERE key_hash=$1 AND NOT EXISTS(SELECT 1 FROM devices WHERE primary_device)
                """,hash);
            if (await first.ExecuteNonQueryAsync()==1) await Log(conn,user.Name,"First developer device",label);
        }
        int version;
        bool allowed;
        string mode;
        await using (var device=Sql(conn,"SELECT mode,owner_name,primary_device,revision,daily_progress,remote_allowed FROM devices WHERE key_hash=$1",hash))
        await using (var r=await device.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            mode=r.GetString(0);
            user=user with {Progress=mode=="Studio" && r.GetBoolean(4)};
            allowed=user.Role=="Developer" ? r.GetBoolean(2) || mode=="Developer" :
                mode=="Studio" || (mode=="Personal" && r[1] as string==user.Name);
            if(IsRemote(ctx) && user.Role!="Developer")
                allowed=allowed && mode=="Personal" && r.GetBoolean(5);
            version=r.GetInt32(3);
        }
        long generation=0;
        if (allowed)
        {
            await using var update=Sql(conn,"""
                UPDATE members SET last_login=now(), generation=generation+CASE WHEN role='Developer' THEN 0 ELSE 1 END
                WHERE name=$1 RETURNING generation
                """,user.Name);
            generation=(long)(await update.ExecuteScalarAsync())!;
        }
        user=user with {Device=label,Version=build};
        if(allowed && user.Role!="Developer" && sessions.Values.Any(t=>t.User.Name==user.Name && t.Generation==generation-1 &&
            t.User.Revision==user.Revision && t.Expires>DateTime.UtcNow && !t.User.MustChange))
            await Log(conn,user.Name,"Previous session replaced",label);
        await Log(conn,user.Name,allowed ? "Signed in" : mode switch {
            "Blocked"=>"Blocked device attempt","Pending"=>"Device request",_=>"Device access denied"},label);
        await tx.CommitAsync();
        if (!allowed) return Results.StatusCode(403);
        List<string> designers=[];
        if (!user.MustChange && (user.Rights & (Rights.Intake|Rights.Edit))!=0)
        {
            await using var people=Sql(conn,"SELECT name FROM members WHERE role='Designer' AND NOT suspended ORDER BY name");
            await using var r=await people.ExecuteReaderAsync();
            while (await r.ReadAsync()) designers.Add(r.GetString(0));
        }
        foreach (var pair in sessions)
            if (pair.Value.Expires<=DateTime.UtcNow) sessions.TryRemove(pair.Key,out _);
        var token=Secret();
        sessions["Bearer "+token]=new(user,hash,version,generation,DateTime.UtcNow.AddHours(8),DateTime.UtcNow);
        return Results.Ok(new Session(user.Name,user.Role,token,designers.ToArray(),user.Rights,user.MustChange,user.Progress));
    }

    async Task<IResult> ChangePassword(HttpContext ctx,PasswordEdit edit)
    {
        var user=(Member)ctx.Items["user"]!;
        if (edit.Current is not {Length:>0 and <=128} || string.IsNullOrWhiteSpace(edit.Replacement) ||
            edit.Replacement.Length is <12 or >128 || edit.Replacement==edit.Current) return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        await using var lookup=Sql(conn,"SELECT password_hash FROM members WHERE name=$1 AND revision=$2 FOR UPDATE",
            user.Name,user.Revision);
        if (await lookup.ExecuteScalarAsync() is not string hash ||
            hasher.VerifyHashedPassword(user.Name,hash,edit.Current)==PasswordVerificationResult.Failed)
            return Results.Unauthorized();
        await using var update=Sql(conn,"""
            UPDATE members SET password_hash=$2,must_change=false,revision=revision+1,
                failures=0,locked_until=NULL WHERE name=$1
            """,user.Name,hasher.HashPassword(user.Name,edit.Replacement));
        await update.ExecuteNonQueryAsync();
        await Log(conn,user.Name,"Password changed","All sessions ended");
        await tx.CommitAsync();
        return Results.Ok(new Receipt());
    }
}
