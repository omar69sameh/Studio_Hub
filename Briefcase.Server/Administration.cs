using Briefcase.Central;
using Npgsql;

sealed partial class IdentityService
{
    internal static bool ValidName(string name) => name is { Length:>=2 and <=48 } &&
        name.All(c=>char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_');

    async Task<PermissionPanel> Panel()
    {
        await using var conn=await db.OpenConnectionAsync();
        var identities=new Dictionary<string,(int Revision,long Generation)>();
        List<Profile> members=[];
        List<Device> devices=[];
        List<string> events=[];
        await using (var cmd=Sql(conn,"SELECT name,role,rights,suspended,revision,team_lead,leader,last_login,generation FROM members ORDER BY name"))
        await using (var r=await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
            {
                if (!r.GetBoolean(3)) identities[r.GetString(0)]=(r.GetInt32(4),r.GetInt64(8));
                if (r.GetString(1)=="Developer") continue;
                members.Add(new(r.GetString(0),r.GetString(1),r.IsDBNull(2) ? Access.Defaults[r.GetString(1)] :
                    (Rights)r.GetInt32(2),r.GetBoolean(3),r.GetInt32(4),r.GetBoolean(5),r[6] as string,r[7] as DateTime?));
            }
        var active=sessions.Values.Where(t=>t.Expires>DateTime.UtcNow && t.Seen>DateTime.UtcNow.AddSeconds(-45) &&
            !t.User.MustChange && identities.TryGetValue(t.User.Name,out var state) &&
            state==(t.User.Revision,t.Generation)).ToLookup(t=>(t.Fingerprint,t.DeviceVersion));
        await using (var cmd=Sql(conn,"""
            SELECT id,label || ' · ' || left(key_hash,12),requested_by,mode,owner_name,primary_device,revision,seen,key_hash,remote_allowed,platform,app_version,daily_progress
            FROM devices ORDER BY (mode='Pending') DESC,seen DESC
            """))
        await using (var r=await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
            {
                var live=active[(r.GetString(8),r.GetInt32(6))].ToArray();
                devices.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetString(3),r[4] as string,
                    r.GetBoolean(5),r.GetInt32(6),live.Select(t=>t.Seen).Append(r.GetDateTime(7)).Max(),r.GetBoolean(9),
                    r.GetString(10),r.GetString(11),live.Select(t=>t.User.Name).Distinct().ToArray(),r.GetBoolean(12)));
            }
        await using (var cmd=Sql(conn,"SELECT at,actor,action,detail FROM access_log ORDER BY id DESC LIMIT 100"))
        await using (var r=await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
                events.Add($"{r.GetDateTime(0).ToLocalTime():dd MMM yyyy h:mm:ss tt}   ·   {r.GetString(1)}   ·   {r.GetString(2)}   ·   {r.GetString(3)}");
        await using var size=Sql(conn,"SELECT pg_database_size(current_database())");
        return new(members.ToArray(),devices.ToArray(),events.ToArray(),(long)(await size.ExecuteScalarAsync())!);
    }

    async Task<IResult> SignOut(Profile p)
    {
        if (!ValidName(p.Name) || p.Name=="developer") return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        await using var cmd=Sql(conn,"UPDATE members SET revision=revision+1 WHERE name=$1 AND revision=$2 AND role<>'Developer'",p.Name,p.Revision);
        if (await cmd.ExecuteNonQueryAsync()!=1) return Results.Conflict();
        await Log(conn,"developer","Ended sessions",p.Name);
        await tx.CommitAsync();
        return Results.Ok(new Receipt());
    }

    async Task<IResult> Save(Profile p,bool reset)
    {
        if (!ValidName(p.Name) || p.Name=="developer" || p.Role==null || !Access.Defaults.ContainsKey(p.Role) ||
            !Access.Valid(p.Rights) || (reset && p.Revision==0)) return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        // Serialize hierarchy changes so demotion cannot race a new assignment.
        await using var hierarchy=Sql(conn,"SELECT pg_advisory_xact_lock(21421)");
        await hierarchy.ExecuteNonQueryAsync();
        if (!reset)
        {
            if ((p.Lead || p.Leader!=null) && p.Role!="Designer") return Results.BadRequest();
            if (p.Leader!=null)
            {
                if (p.Lead || !ValidName(p.Leader) || p.Leader==p.Name) return Results.BadRequest();
                await using var valid=Sql(conn,"SELECT 1 FROM members WHERE name=$1 AND team_lead AND NOT suspended",p.Leader);
                if (await valid.ExecuteScalarAsync()==null) return Results.BadRequest();
            }
        }
        string? secret=null;
        string detail;
        if (p.Revision==0)
        {
            secret=Secret(10);
            await using var add=Sql(conn,"""
                INSERT INTO members(name,role,rights,suspended,password_hash) VALUES ($1,$2,$3,$4,$5)
                ON CONFLICT DO NOTHING
                """,p.Name,p.Role,(int)p.Rights,p.Suspended,hasher.HashPassword(p.Name,secret));
            if (await add.ExecuteNonQueryAsync()!=1) return Results.Conflict();
            detail=$"{p.Name} · {p.Role} · {p.Rights} · suspended {p.Suspended}";
        }
        else
        {
            await using var lookup=Sql(conn,"""
                SELECT role,rights,suspended,team_lead,leader FROM members
                WHERE name=$1 AND revision=$2 AND role<>'Developer' FOR UPDATE
                """,p.Name,p.Revision);
            string before;
            await using (var r=await lookup.ExecuteReaderAsync())
            {
                if (!await r.ReadAsync()) return Results.Conflict();
                var old=r.IsDBNull(1) ? Access.Defaults[r.GetString(0)] : (Rights)r.GetInt32(1);
                before=$"{r.GetString(0)} · {old} · suspended {r.GetBoolean(2)} · lead {r.GetBoolean(3)} · reports to {r[4]}";
            }
            if (reset)
            {
                secret=Secret(10);
                await using var change=Sql(conn,"""
                    UPDATE members SET password_hash=$2, must_change=true,failures=0,locked_until=NULL,
                        revision=revision+1 WHERE name=$1
                    """,p.Name,hasher.HashPassword(p.Name,secret));
                await change.ExecuteNonQueryAsync();
                detail=p.Name;
            }
            else
            {
                await using var change=Sql(conn,"""
                    UPDATE members SET role=$2, rights=$3,suspended=$4,revision=revision+1,
                      desktop_profile=CASE WHEN role<>$2 THEN desktop_profile-'Permissions' ELSE desktop_profile END
                    WHERE name=$1
                    """,p.Name,p.Role,(int)p.Rights,p.Suspended);
                await change.ExecuteNonQueryAsync();
                detail=$"{p.Name} · {before} → {p.Role} · {p.Rights} · suspended {p.Suspended}";
            }
        }
        if (!reset)
        {
            await using var team=Sql(conn,"UPDATE members SET team_lead=$2, leader=nullif($3,'') WHERE name=$1",p.Name,p.Lead,p.Leader??"");
            await team.ExecuteNonQueryAsync();
            detail+=$" · lead {p.Lead} · reports to {p.Leader}";
            if (!p.Lead)
            {
                await using var detach=Sql(conn,"UPDATE members SET leader=NULL,revision=revision+1 WHERE leader=$1 RETURNING name",p.Name);
                await using var reports=await detach.ExecuteReaderAsync();
                while (await reports.ReadAsync()) detail+=" · unassigned "+reports.GetString(0);
            }
        }
        await Log(conn,"developer",reset ? "Password reset" : p.Revision==0 ? "Account created" : "Access changed",detail);
        await tx.CommitAsync();
        return Results.Ok(new Receipt(secret));
    }

    async Task<IResult> Approve(DeviceEdit input)
    {
        if(input.Progress && input.Mode!="Studio")return Results.BadRequest();
        if (input.Remote && input.Mode!="Personal" || input.Mode is not ("Studio" or "Developer" or "Personal" or "Blocked") ||
            (input.Mode=="Personal" ? !ValidName(input.Owner!) : input.Owner!=null)) return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        await using var lookup=Sql(conn,"""
            SELECT label,mode,owner_name,primary_device,remote_allowed FROM devices WHERE id=$1 AND revision=$2 FOR UPDATE
            """,input.Id,input.Revision);
        string before;
        await using (var r=await lookup.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return Results.Conflict();
            if (r.GetBoolean(3) && input.Mode is not ("Developer" or "Studio")) return Results.BadRequest();
            before=$"{r.GetString(0)} · {input.Id} · {r.GetString(1)} {r[2]} · remote {r.GetBoolean(4)}";
        }
        await using var cmd=Sql(conn,"""
            UPDATE devices SET remote_allowed=$4,mode=$2,owner_name=nullif($3,''),daily_progress=$5,revision=revision+1 WHERE id=$1
            AND ($3='' OR EXISTS(SELECT 1 FROM members WHERE name=$3 AND NOT suspended AND role<>'Developer'))
            """,input.Id,input.Mode,input.Owner??"",input.Remote,input.Progress);
        if (await cmd.ExecuteNonQueryAsync()!=1) return Results.BadRequest();
        await Log(conn,"developer","Device changed",$"{before} → {input.Mode} {input.Owner} · remote {input.Remote} · daily progress {input.Progress}");
        await tx.CommitAsync();
        return Results.Ok(new Receipt());
    }
}
