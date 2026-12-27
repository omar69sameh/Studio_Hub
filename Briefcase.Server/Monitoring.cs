using Briefcase.Central;
using Npgsql;
using System.Text.Json;
using System.Diagnostics;

static partial class Monitoring
{
    static readonly string[] States=["Open","Investigating","Resolved","Ignored"];
    static readonly string[] Areas=["Projects","Sign in","Brief summary","Accounting","Reports","Downloads","Desktop","System"];
    static readonly string[] Failures=["Upload","Download","Sync","Connection","Application","English","Arabic","Invoice","Report","Update","Backup","Database"];

    public static async Task<IResult> Report(NpgsqlDataSource db,Member user,Fault fault)
    {
        var kind=fault.Category;
        var ai=kind is "Arabic" or "English" or "Arabic success" or "English success";
        if(!Areas.Contains(fault.Area) || (!ai && !Failures.Contains(kind)) ||
           fault.DurationMs is <0 or >86400000 || user.Role!="Developer" && kind is "Backup" or "Database")
            return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        if(ai)
        {
            await using var metric=new NpgsqlCommand("INSERT INTO ai_metrics(kind,success,elapsed_ms) VALUES($1,$2,$3)",conn);
            metric.Parameters.AddWithValue(kind.Split(' ')[0]);
            metric.Parameters.AddWithValue(kind.EndsWith("success"));
            metric.Parameters.AddWithValue(fault.DurationMs);
            await metric.ExecuteNonQueryAsync();
        }
        if(!kind.EndsWith("success"))
        {
            await using var cmd=new NpgsqlCommand("""
                WITH updated AS (
                    INSERT INTO incidents(category,actor,device,area,version) VALUES ($1,$2,$3,$4,$5)
                    ON CONFLICT(category,actor,device,area) DO UPDATE SET
                        at=now(),version=$5,revision=incidents.revision+1,
                        state=CASE WHEN incidents.state='Resolved' THEN 'Open' ELSE incidents.state END
                    RETURNING id
                ) INSERT INTO occurrences(issue) SELECT id FROM updated
                """,conn);
            foreach(var arg in new[]{kind,user.Name,user.Device,fault.Area,user.Version}) cmd.Parameters.AddWithValue(arg);
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return Results.Ok(new Receipt());
    }

    public static async Task<IResult> Change(NpgsqlDataSource db,Member user,IssueChange input)
    {
        if(!States.Contains(input.State)) return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var cmd=new NpgsqlCommand("""
            WITH locked AS (SELECT id,state FROM incidents WHERE id=$1 AND revision=$2 FOR UPDATE),
            changed AS (UPDATE incidents i SET state=$3,revision=revision+1 FROM locked l
                         WHERE i.id=l.id RETURNING l.state,i.id)
            INSERT INTO access_log(actor,device,action,detail)
                SELECT $4,$5,'Error status changed','#'||id||' · '||state||' → '||$3 FROM changed
            """,conn);
        cmd.Parameters.AddWithValue(input.Id);
        cmd.Parameters.AddWithValue(input.Revision);
        cmd.Parameters.AddWithValue(input.State);
        cmd.Parameters.AddWithValue(user.Name);
        cmd.Parameters.AddWithValue(user.Device);
        return await cmd.ExecuteNonQueryAsync()==1 ? Results.Ok(new Receipt()) : Results.Conflict();
    }

    public static async Task<IResult> Activity(NpgsqlDataSource db,DateOnly start,DateOnly end)
    {
        var today=DateOnly.FromDateTime(DateTime.Today);
        if(start>end || start<today.AddYears(-1) || end>today) return Results.BadRequest();
        List<AuditRow> rows=[];
        await using var conn=await db.OpenConnectionAsync();
        await using var cmd=new NpgsqlCommand("""
            SELECT e.project_id::text||':'||e.version,e.recorded,e.actor,coalesce(e.device,'Unknown'),e.action,
                   e.snapshot::text,old.snapshot::text
            FROM events e LEFT JOIN events old ON old.project_id=e.project_id AND old.version=e.version-1
            WHERE e.recorded >= $1 AND e.recorded < $2
            """,conn);
        var from=start.ToDateTime(TimeOnly.MinValue,DateTimeKind.Local).ToUniversalTime();
        var until=end.AddDays(1).ToDateTime(TimeOnly.MinValue,DateTimeKind.Local).ToUniversalTime();
        cmd.Parameters.AddWithValue(from);
        cmd.Parameters.AddWithValue(until);
        await using(var r=await cmd.ExecuteReaderAsync())
        while(await r.ReadAsync())
        {
            var current=Fields(r.GetString(5));
            var previous=Fields(r[6] as string);
            var diff=current.Where(x=>previous.GetValueOrDefault(x.Key)!=x.Value)
                .Select(x=>new[]{x.Key,previous.GetValueOrDefault(x.Key,"—"),x.Value}).ToArray();
            var action=r.GetString(4) switch {
                "create"=>"Created project","edit"=>"Updated project details","submit"=>"Submitted final files",
                "revise"=>"Revised brief","changes"=>"Requested changes","approve"=>"Approved submission",
                "paid"=>"Recorded payment",var other=>other };
            rows.Add(new(r.GetString(0),r.GetDateTime(1),r.GetString(2),r.GetString(3),action,
                current.GetValueOrDefault("Title","Project"),"Saved","Projects",diff));
        }
        await using var native=new NpgsqlCommand("""
            SELECT revision,at,actor,device,changed,details FROM desktop_changes WHERE at >= $1 AND at < $2
            """,conn);
        native.Parameters.AddWithValue(from);
        native.Parameters.AddWithValue(until);
        await using(var r=await native.ExecuteReaderAsync())
        while(await r.ReadAsync())
        {
            var keys=r.GetFieldValue<string[]>(4);
            var changes=r.IsDBNull(5)?[]:JsonSerializer.Deserialize<string[][]>(r.GetString(5))!;
            var label=keys[0].Split(':')[0] switch {
                "project"=>"Project saved","day"=>"Daily progress saved","person"=>"Team profile saved",
                "reviews"=>"Monthly feedback saved","reports"=>"Report saved",_=>"Studio records saved"};
            rows.Add(new("desktop-"+r.GetInt64(0),r.GetDateTime(1),r.GetString(2),r.GetString(3),label,
                string.Join(", ",keys),"Saved","Projects",changes));
        }
        await using var logs=new NpgsqlCommand("""
            SELECT id,at,actor,coalesce(device,'Unknown'),action,detail FROM access_log WHERE at >= $1 AND at < $2
            """,conn);
        logs.Parameters.AddWithValue(from);
        logs.Parameters.AddWithValue(until);
        await using(var r=await logs.ExecuteReaderAsync())
        while(await r.ReadAsync())
        {
            var action=r.GetString(4);
            var result=action switch {"Account locked" or "Sign-in failed" or "Blocked device attempt" or "Device access denied"=>"Failed",
                "Device request"=>"Pending",_=>"Success"};
            var detail=r.GetString(5);
            var parts=detail.Split(" → ",2);
            rows.Add(new("a"+r.GetInt64(0),r.GetDateTime(1),r.GetString(2),r.GetString(3),action,
                parts.Length==2 ? parts[0].Split(" · ")[0] : detail,result,action=="Error status changed"?"System":"Security",
                parts.Length==2 ? [["Access",parts[0],parts[1]]] : []));
        }
        await using var failed=new NpgsqlCommand("""
            SELECT id,o.at,actor,device,category,area FROM incidents i JOIN occurrences o ON o.issue=i.id
            WHERE o.at >= $1 AND o.at < $2
            """,conn);
        failed.Parameters.AddWithValue(from);
        failed.Parameters.AddWithValue(until);
        await using(var r=await failed.ExecuteReaderAsync())
        while(await r.ReadAsync())
            rows.Add(new("f"+r.GetInt64(0)+"-"+r.GetDateTime(1).Ticks,r.GetDateTime(1),r.GetString(2),r.GetString(3),
                r.GetString(4)+" failed",r.GetString(5),"Failed","System",[],r.GetInt64(0)));
        return Results.Ok(rows.OrderByDescending(a=>a.At));
    }

    static Dictionary<string,string> Fields(string? json)
    {
        Dictionary<string,string> fields=[];
        if(json==null) return fields;
        using var doc=JsonDocument.Parse(json);
        foreach(var pair in doc.RootElement.EnumerateObject())
            if(pair.Name=="Plan")
            {
                foreach(var f in pair.Value.EnumerateObject())
                    fields[f.Name]=f.Value.ValueKind==JsonValueKind.Null?"—":f.Value.ToString();
            }
            else if(pair.Name is "Review" or "Paid") fields[pair.Name]=pair.Value.ToString();
        return fields;
    }

    static readonly DateTime Started=Process.GetCurrentProcess().StartTime.ToUniversalTime();
    // Read only the version from the IT-managed mirror. The Windows client verifies the actual update.
    static string? PublishedVersion()
    {
        if(Environment.GetEnvironmentVariable("BRIEFCASE_CONTAINER")!="1")return null;
        try
        {
            using var reader=System.Xml.XmlReader.Create("/srv/channel/StudioHub.application",
                new(){MaxCharactersInDocument=131072,XmlResolver=null,DtdProcessing=System.Xml.DtdProcessing.Prohibit});
            var doc=System.Xml.Linq.XDocument.Load(reader);
            var identity=doc.Root?.Element("{urn:schemas-microsoft-com:asm.v1}assemblyIdentity");
            if(identity?.Attribute("name")?.Value=="StudioHub.application" &&
                Version.TryParse(identity.Attribute("version")?.Value,out var version) && version.Revision>=0)
                return version.ToString();
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Xml.XmlException){}
        return null;
    }

    public static async Task<Health> Read(NpgsqlDataSource db)
    {
        await using var conn=await db.OpenConnectionAsync();
        Measurement? latest=null;
        List<Trend> days=[];
        List<Incident> issues=[];
        List<string> alerts=[];
        await using(var cmd=new NpgsqlCommand("""
            SELECT at,cpu,memory,free_bytes,total_bytes,latency,connections,ollama FROM observations
            WHERE at>=now()-interval '45 seconds' ORDER BY at DESC LIMIT 1
            """,conn))
        await using(var r=await cmd.ExecuteReaderAsync())
            if(await r.ReadAsync()) latest=new(r.GetDateTime(0),r[1] as float?,r[2] as float?,r[3] as long?,
                r[4] as long?,r.GetInt32(5),r.GetInt32(6),r.GetString(7));
        await using(var cmd=new NpgsqlCommand("""
            SELECT at::date,avg(cpu),avg(memory) FROM observations WHERE at::date>=current_date-29 GROUP BY 1 ORDER BY 1
            """,conn))
        await using(var r=await cmd.ExecuteReaderAsync())
            while(await r.ReadAsync()) days.Add(new(r.GetFieldValue<DateOnly>(0),r[1] as double?,r[2] as double?));
        await using(var cmd=new NpgsqlCommand("""
            SELECT i.id,category,actor,device,area,version,i.at,state,revision,count(*)::integer
            FROM incidents i JOIN occurrences o ON o.issue=i.id GROUP BY i.id ORDER BY i.at DESC
            """,conn))
        await using(var r=await cmd.ExecuteReaderAsync())
            while(await r.ReadAsync()) issues.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),
                r.GetString(4),r.GetString(5),r.GetDateTime(6),r.GetString(7),r.GetInt32(8),r.GetInt32(9)));
        AiSummary ai;
        await using(var cmd=new NpgsqlCommand("""
            SELECT count(*)::int,(count(*) FILTER(WHERE NOT success))::int,
                (avg(elapsed_ms) FILTER(WHERE success AND kind='English'))::int,
                (avg(elapsed_ms) FILTER(WHERE success AND kind='Arabic'))::int
            FROM ai_metrics WHERE at>=current_date
            """,conn))
        await using(var r=await cmd.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            ai=new(r.GetInt32(0),r.GetInt32(1),r[2] as int?,r[3] as int?);
        }
        if(latest?.Total>0 && latest.Free is long free && free<latest.Total*.15)
            alerts.Add(free<latest.Total*.05?"Critical · Less than 5% storage free":"Less than 15% storage free");
        await using(var cmd=new NpgsqlCommand("""
            SELECT min(cpu),min(memory) FROM observations
            WHERE at>=now()-interval '320 seconds'
            HAVING count(*)>=20 AND max(at)-min(at)>=interval '5 minutes'
            """,conn))
        await using(var r=await cmd.ExecuteReaderAsync())
            if(await r.ReadAsync())
            {
                if(r[0] is float cpu && cpu>90) alerts.Add("CPU above 90% for five minutes");
                if(r[1] is float ram && ram>90) alerts.Add("Memory above 90% for five minutes");
            }
        await using(var cmd=new NpgsqlCommand("""
            SELECT action,actor FROM access_log WHERE at>now()-interval '15 minutes'
            AND (action IN ('Account locked','Blocked device attempt') OR (actor='developer' AND action='Signed in'))
            GROUP BY action,actor
            """,conn))
        await using(var r=await cmd.ExecuteReaderAsync())
            while(await r.ReadAsync()) alerts.Add(r.GetString(1)+" · "+r.GetString(0));
        await using var backup=new NpgsqlCommand("SELECT completed_at FROM backup_status WHERE singleton",conn);
        var completed=await backup.ExecuteScalarAsync() as DateTime?;
        var published=PublishedVersion();
        if(latest==null) alerts.Add("Server measurements overdue");
        if(Environment.GetEnvironmentVariable("BRIEFCASE_CONTAINER")=="1")
        {
            if(completed==null)alerts.Add("No verified backup recorded");
            else if(completed<DateTime.UtcNow.AddHours(-26))alerts.Add("Backup overdue");
            if(latest?.Total is not >0)alerts.Add("Project storage unavailable");
            if(published==null)alerts.Add("Published version unavailable");
        }
        return new(latest,Started,days.ToArray(),issues.ToArray(),ai,alerts.ToArray(),completed,published);
    }
}
