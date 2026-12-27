using System.Text.Json;
using Briefcase.Central;
using Npgsql;
using NpgsqlTypes;

static class Projects
{
    const string Select = """
        SELECT p.id, p.version, title, agency, status, designer, deadline, fee, currency, review, paid,
          (SELECT json_agg(json_build_object('Version',e.version,'Actor',actor,'Action',action,
            'At',recorded,'FileName',filename,'Note',note) ORDER BY e.version)
            FROM events e WHERE e.project_id=p.id)
        ,delivered,invoice,summary,schedule,notes
        FROM projects p
        """;

    static Item Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetInt32(1),
        new(r.GetString(2),r.GetString(3),r.GetString(4),r[5] as string,
            r.IsDBNull(6) ? null : r.GetFieldValue<DateOnly>(6),r[7] as decimal?,r[8] as string),
        r.GetString(9),r.GetBoolean(10),JsonSerializer.Deserialize<Entry[]>(r.GetString(11))!,
        r.IsDBNull(12)?null:r.GetFieldValue<DateOnly>(12),r[13] as string,
        r.IsDBNull(14)?null:JsonSerializer.Deserialize<BriefResult>(r.GetString(14)),
        r.IsDBNull(15)?[]:JsonSerializer.Deserialize<Appointment[]>(r.GetString(15)),
        r.IsDBNull(16)?null:JsonSerializer.Deserialize<ReportNotes>(r.GetString(16)));

    static bool Visible(Member user, Item item) =>
        user.Can(Rights.AllProjects) || user.Can(Rights.Assigned) && item.Plan.Designer==user.Name ||
        user.Can(Rights.ReviewQueue) && item.Review!="Draft" ||
        user.Can(Rights.BillingQueue) && item.Plan.Fee!=null;

    static Item ProjectFor(Member user, Item item)
    {
        var history=item.History.AsEnumerable();
        if (!user.Can(Rights.Finance))
        {
            item=item with { Plan=item.Plan with { Fee=null,Currency=null },Paid=false };
            history=history.Where(e=>e.Action!="paid");
        }
        if ((user.Rights & (Rights.AllProjects|Rights.ReviewQueue|Rights.Assigned))==0)
            history=history.Where(e=>e.Action is "paid" or "approve");
        return item with { History=history.ToArray(),Invoice=user.Can(Rights.Finance)?item.Invoice:null,
            Analysis=user.Can(Rights.Files)?item.Analysis:null,
            Notes=Operations.Reports(user)?item.Notes:null,
            Schedule=user.Can(Rights.Files)?item.Schedule:null };
    }

    public static async Task<Item[]> List(NpgsqlDataSource db, Member user)
    {
        await using var cmd = db.CreateCommand(Select + " ORDER BY title,id");
        await using var r = await cmd.ExecuteReaderAsync();
        List<Item> result = [];
        while (await r.ReadAsync())
        {
            var item = Read(r);
            if (Visible(user,item)) result.Add(ProjectFor(user,item));
        }
        return result.ToArray();
    }

    public static async Task<IResult> Download(NpgsqlDataSource db, Member user, Guid id, int version)
    {
        if (!user.Can(Rights.Files)) return Results.NotFound();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        await using var query=new NpgsqlCommand(Select+" WHERE p.id=$1 FOR SHARE",conn);
        query.Parameters.AddWithValue(id);
        await using (var r=await query.ExecuteReaderAsync())
            if (!await r.ReadAsync() || !Visible(user,Read(r))) return Results.NotFound();
        await using var cmd=new NpgsqlCommand("SELECT content FROM events WHERE project_id=$1 AND version=$2",conn);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(version);
        return await cmd.ExecuteScalarAsync() is byte[] bytes
            ? Results.Bytes(bytes,"application/octet-stream") : Results.NotFound();
    }

    static async Task<bool> Valid(NpgsqlConnection conn,Plan p)
    {
        if (string.IsNullOrWhiteSpace(p.Title) || p.Title.Length>160 || p.Title != p.Title.Trim() ||
            p.Agency != p.Agency?.Trim() ||
            string.IsNullOrWhiteSpace(p.Agency) || p.Agency.Length>120 ||
            p.Status is not (Plan.Hold or Plan.Work or Plan.Variation or Plan.Done) ||
            p.Status != Plan.Hold && p.Designer == null ||
            p.Status is Plan.Work or Plan.Variation && (p.Fee == null || p.Deadline == null) ||
            (p.Fee == null) != (p.Currency == null) ||
            p.Fee is decimal fee && (fee<=0 || fee>=1000000000000m || decimal.Round(fee,2)!=fee ||
                p.Currency is not {Length:3} || !p.Currency.All(char.IsAsciiLetterUpper))) return false;
        if (p.Designer == null) return true;
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM members WHERE name=$1 AND role='Designer' AND NOT suspended",conn);
        cmd.Parameters.AddWithValue(p.Designer);
        return await cmd.ExecuteScalarAsync() != null;
    }

    public static async Task<IResult> Save(NpgsqlDataSource db,Member user,Guid? id,Change c)
    {
        if ((id == null) != (c.Action == "create") ||
            (c.Plan != null) != (c.Action is "create" or "edit") ||
            (c.File != null) != (c.Action is "create" or "revise" or "submit") ||
            c.File is {} f && (string.IsNullOrWhiteSpace(f.Name) || f.Name.Length>180 ||
                f.Name.Any(ch => char.IsControl(ch) || ch is '/' or '\\' or ':') ||
                f.Content is not {Length: >0 and <= 16777216}) ||
            c.Note?.Length > 1500 || (c.Action=="changes" ? string.IsNullOrWhiteSpace(c.Note) : c.Note!=null) ||
            new[]{c.Note,c.Plan?.Title,c.Plan?.Agency,c.Plan?.Designer}.Any(s=>s?.Contains('\0')==true))
            return Results.BadRequest();

        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        Item item;
        if (id is Guid key)
        {
            await using var query = new NpgsqlCommand(Select+" WHERE p.id=$1 FOR UPDATE",conn);
            query.Parameters.AddWithValue(key);
            await using var r = await query.ExecuteReaderAsync();
            if (!await r.ReadAsync() || !Visible(user,item=Read(r))) return Results.NotFound();
        }
        else item = new(Guid.NewGuid(),0,c.Plan!,"Draft",false,[]);
        if (c.Version != item.Version) return Results.Conflict();
        if (c.Plan != null && !await Valid(conn,c.Plan)) return Results.BadRequest();
        switch (c.Action)
        {
            case "create" when user.Can(Rights.Intake): break;
            case "edit" when user.Can(Rights.Edit):
                if (item.Invoice!=null && item.Plan!=c.Plan) return Results.Conflict();
                if (item.Paid && (item.Plan.Fee!=c.Plan!.Fee || item.Plan.Currency!=c.Plan.Currency ||
                    item.Plan.Agency!=c.Plan.Agency)) return Results.Conflict();
                item = item with { Plan=c.Plan! }; break;
            case "revise" when user.Can(Rights.Revise):
                item = item with { Review="Draft",Analysis=null }; break;
            case "schedule" or "cancel" when user.Can(Rights.Edit|Rights.Files):
                if(c.Event is not { } a || a.Id==Guid.Empty || a.Kind is not ("Meeting" or "Checkpoint") ||
                    string.IsNullOrWhiteSpace(a.Label) || a.Label.Length>200 || a.Label.Contains('\0') ||
                    a.At.Kind!=DateTimeKind.Utc || a.At.Year is <2000 or >2100) return Results.BadRequest();
                var rest=(item.Schedule??[]).Where(x=>x.Id!=a.Id).ToArray();
                if(c.Action=="cancel" && rest.Length==item.Schedule?.Length) return Results.Conflict();
                if(rest.Length>=500) return Results.BadRequest();
                item=item with { Schedule=c.Action=="cancel"?rest:[..rest,a] };
                break;
            case "notes" when user.Can(Rights.Edit) && Operations.Reports(user) && user.Role=="Admin":
                if(c.Notes is not {} notes || notes.Feedback is not ("" or "Positive" or "Negative") ||
                    new[]{notes.Team,notes.Agency}.Any(n=>n==null || n.Length>2000 || n.Contains('\0'))) return Results.BadRequest();
                item=item with { Notes=notes };
                break;
            case "submit" when user.Can(Rights.Submit) && item.Plan.Designer==user.Name && item.Plan.Status is Plan.Work or Plan.Variation &&
                    item.Review is "Draft" or "Changes requested":
                item = item with { Review="Submitted" }; break;
            case "changes" or "approve" when user.Can(Rights.Review) && item.Review=="Submitted":
                item = item with { Review=c.Action=="approve" ? "Approved" : "Changes requested" }; break;
            case "paid" when user.Can(Rights.Pay) && !item.Paid && item.Plan.Status==Plan.Done:
                item = item with { Paid=true }; break;
            default: return Results.StatusCode(403);
        }

        item = item with { Version=item.Version+1 };
        var p = item.Plan;
        await using var save = new NpgsqlCommand(id==null ?
            "INSERT INTO projects(id,version,title,agency,status,designer,deadline,fee,currency,review,paid) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)" :
            "UPDATE projects SET version=$2,title=$3,agency=$4,status=$5,designer=$6,deadline=$7,fee=$8,currency=$9,review=$10,paid=$11 WHERE id=$1",conn);
        save.Parameters.AddWithValue(item.Id);
        save.Parameters.AddWithValue(item.Version);
        save.Parameters.AddWithValue(p.Title);
        save.Parameters.AddWithValue(p.Agency);
        save.Parameters.AddWithValue(p.Status);
        save.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)p.Designer ?? DBNull.Value);
        save.Parameters.AddWithValue(NpgsqlDbType.Date,(object?)p.Deadline ?? DBNull.Value);
        save.Parameters.AddWithValue(NpgsqlDbType.Numeric,(object?)p.Fee ?? DBNull.Value);
        save.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)p.Currency ?? DBNull.Value);
        save.Parameters.AddWithValue(item.Review);
        save.Parameters.AddWithValue(item.Paid);
        await save.ExecuteNonQueryAsync();
        await using var extra=new NpgsqlCommand("""
            UPDATE projects SET delivered=CASE WHEN status='Completed'
                THEN coalesce(delivered,(now() AT TIME ZONE 'Africa/Cairo')::date) END,
                schedule=$2, notes=$3, summary=CASE WHEN $4 THEN NULL ELSE summary END
                WHERE id=$1 RETURNING delivered
            """,conn);
        extra.Parameters.AddWithValue(item.Id);
        extra.Parameters.AddWithValue(NpgsqlDbType.Jsonb,JsonSerializer.Serialize(item.Schedule??[]));
        extra.Parameters.AddWithValue(NpgsqlDbType.Jsonb,item.Notes==null?DBNull.Value:JsonSerializer.Serialize(item.Notes));
        extra.Parameters.AddWithValue(c.Action=="revise");
        await using(var reader=await extra.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            item=item with { Delivered=reader.IsDBNull(0)?null:reader.GetFieldValue<DateOnly>(0) };
        }
        await using var log = new NpgsqlCommand("""
            INSERT INTO events(project_id,version,actor,action,filename,content,note,snapshot,device)
            VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9) RETURNING recorded
            """,conn);
        log.Parameters.AddWithValue(item.Id);
        log.Parameters.AddWithValue(item.Version);
        log.Parameters.AddWithValue(user.Name);
        log.Parameters.AddWithValue(c.Action);
        log.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)c.File?.Name ?? DBNull.Value);
        log.Parameters.AddWithValue(NpgsqlDbType.Bytea,(object?)c.File?.Content ?? DBNull.Value);
        log.Parameters.AddWithValue(NpgsqlDbType.Text,(object?)c.Note ?? DBNull.Value);
        log.Parameters.AddWithValue(NpgsqlDbType.Jsonb,JsonSerializer.Serialize(new { item.Plan,item.Review,item.Paid }));
        log.Parameters.AddWithValue(user.Device);
        var time = (DateTime)(await log.ExecuteScalarAsync())!;
        await tx.CommitAsync();
        return Results.Ok(ProjectFor(user,item with {
            History=[..item.History,new(item.Version,user.Name,c.Action,time,c.File?.Name,c.Note)] }));
    }
}
