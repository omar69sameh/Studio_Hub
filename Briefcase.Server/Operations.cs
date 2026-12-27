using System.Text.Json;
using Briefcase.Central;
using Npgsql;

static class Operations
{
    internal static bool Reports(Member m) => m.Role=="Admin" && m.Can(Rights.AllProjects) ||
        m.Role=="Accountant" && m.Can(Rights.BillingQueue|Rights.Finance);
    static bool Billing(Member m) => m.Can(Rights.BillingQueue|Rights.Pay|Rights.Finance);
    static IResult Denied()=>Results.StatusCode(403);
    public static void Map(WebApplication app,NpgsqlDataSource db,Func<HttpContext,Member> user)
    {
        app.MapPost("/attendance/{action}",(HttpContext c,string action)=>Clock(db,user(c),action));
        app.MapPost("/attendance/correct",(HttpContext c,ExitEdit edit)=>Correct(db,user(c),edit));
        app.MapGet("/attendance/{month}",(HttpContext c,DateOnly month)=>Attendance(db,user(c),month));
        app.MapGet("/desktop/shifts",(HttpContext c,NpgsqlDataSource source)=>Attendance(source,user(c),default));
        app.MapGet("/reports/{month}",(HttpContext c,DateOnly month)=>Monthly(db,user(c),month));
        app.MapPost("/projects/{id:guid}/summary",(HttpContext c,Guid id,BriefResult input)=>Publish(db,user(c),id,input));
        app.MapGet("/invoices",(HttpContext c,NpgsqlDataSource source)=>History(source,user(c)));
        app.MapPost("/invoices",(HttpContext c,Line[] lines)=>Issue(db,user(c),lines));
    }

    static Shift Read(NpgsqlDataReader r)=>new(r.GetString(0),r.GetFieldValue<DateOnly>(1),r.GetDateTime(2),r[3] as DateTime?,r[4] as DateTime?,r[5] as string);
    static async Task<IResult> Correct(NpgsqlDataSource db,Member m,ExitEdit edit)
    {
        if(edit.Exit.Kind!=DateTimeKind.Utc || edit.Exit.Year is <2000 or >2100)return Results.BadRequest();
        if(!await Desktop.HasPermission(db,m,edit.Approve ? P.ReviewDepartures : P.Attendance))return Denied();
        if(edit.Approve ? m.Role!="Admin" || !m.Can(Rights.AllProjects) || edit.Name==m.Name :
            edit.Name!=m.Name || m.Role is "Admin" or "Accountant")return Denied();
        await using var cmd=db.CreateCommand("""
            UPDATE shifts s SET proposed=CASE WHEN $4 THEN proposed ELSE $3 END,
                departure=CASE WHEN $4 THEN $3 END,approved_by=CASE WHEN $4 THEN $5 END
            WHERE member=$1 AND day=$2 AND departure IS NULL AND (proposed IS NOT NULL)=$4
            AND $3>=arrival AND ($3 AT TIME ZONE 'Africa/Cairo') < day+1+time '07:00'
            AND (now() AT TIME ZONE 'Africa/Cairo') >= day+1+time '07:00'
            AND NOT EXISTS(SELECT FROM shifts later WHERE later.member=s.member AND later.day>s.day AND later.arrival<=$3)
            """);
        cmd.Parameters.AddWithValue(edit.Name);
        cmd.Parameters.AddWithValue(edit.Day);
        cmd.Parameters.AddWithValue(edit.Exit);
        cmd.Parameters.AddWithValue(edit.Approve);
        cmd.Parameters.AddWithValue(m.Name);
        return await cmd.ExecuteNonQueryAsync()==1?Results.Ok(new Receipt()):Results.Conflict();
    }
    static async Task<IResult> Clock(NpgsqlDataSource db,Member m,string action)
    {
        if(action is not ("arrival" or "departure")) return Results.BadRequest();
        if(!await Desktop.HasPermission(db,m,P.Attendance))return Denied();
        await using var cmd=db.CreateCommand(action=="arrival" ? """
            INSERT INTO shifts(member,day) VALUES($1,coalesce((SELECT day FROM shifts
                WHERE member=$1 AND departure IS NULL AND day=(now() AT TIME ZONE 'Africa/Cairo')::date-1
                AND (now() AT TIME ZONE 'Africa/Cairo')::time < time '07:00'),(now() AT TIME ZONE 'Africa/Cairo')::date))
            ON CONFLICT(member,day) DO UPDATE SET arrival=shifts.arrival RETURNING *
            """ : """
            UPDATE shifts SET departure=coalesce(departure,now()) WHERE member=$1
            AND day=(SELECT max(day) FROM shifts WHERE member=$1 AND day<= (now() AT TIME ZONE 'Africa/Cairo')::date
                AND day+1+time '07:00' > (now() AT TIME ZONE 'Africa/Cairo')) RETURNING *
            """);
        cmd.Parameters.AddWithValue(m.Name);
        await using var r=await cmd.ExecuteReaderAsync();
        return await r.ReadAsync()?Results.Ok(new[]{Read(r)}):Results.Conflict();
    }
    static async Task<IResult> Attendance(NpgsqlDataSource db,Member m,DateOnly month)
    {
        if(month.Day!=1 || month.Year>=9999)return Results.BadRequest();
        await using var cmd=db.CreateCommand("SELECT * FROM shifts WHERE day>=$1 AND day<$2 AND ($3 OR member=$4) ORDER BY day DESC,member");
        cmd.Parameters.AddWithValue(month);
        cmd.Parameters.AddWithValue(month==default?DateOnly.MaxValue:month.AddMonths(1));
        // The original desktop export includes the whole roster only for authorized roles.
        bool all=month==default
            ? await Desktop.HasPermission(db,m,P.AttendanceExport) || await Desktop.HasPermission(db,m,P.ReviewDepartures)
            : m.Role=="Admin" && m.Can(Rights.AllProjects) && await Desktop.HasPermission(db,m,P.ReviewDepartures);
        cmd.Parameters.AddWithValue(all);
        cmd.Parameters.AddWithValue(m.Name);
        await using var r=await cmd.ExecuteReaderAsync();
        List<Shift> rows=[];
        while(await r.ReadAsync()) rows.Add(Read(r));
        return Results.Ok(rows);
    }
    static async Task<IResult> Monthly(NpgsqlDataSource db,Member m,DateOnly month)
    {
        if(!Reports(m))return Denied();
        if(month.Day!=1 || month.Year>=9999)return Results.BadRequest();
        await using var cmd=db.CreateCommand("""
            SELECT id,p.version,title,agency,designer,status,(recorded AT TIME ZONE 'Africa/Cairo')::date,deadline,delivered,notes,
            (SELECT (max(v.recorded) AT TIME ZONE 'Africa/Cairo')::date FROM events v WHERE v.project_id=p.id
              AND v.action='submit' AND (v.recorded AT TIME ZONE 'Africa/Cairo')::date<$2),
            (SELECT count(*)::int FROM events v WHERE v.project_id=p.id AND v.action='changes'
              AND (v.recorded AT TIME ZONE 'Africa/Cairo')::date<$2)
            FROM projects p JOIN events e ON e.project_id=p.id AND e.version=1
            WHERE (recorded AT TIME ZONE 'Africa/Cairo')::date<$2 AND (delivered IS NULL OR delivered>=$1)
            ORDER BY agency,title,id
            """);
        cmd.Parameters.AddWithValue(month);
        cmd.Parameters.AddWithValue(month.AddMonths(1));
        await using var r=await cmd.ExecuteReaderAsync();
        List<MonthRow> rows=[];
        while(await r.ReadAsync())rows.Add(new(r.GetGuid(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r[4] as string,
            r.GetString(5),r.GetFieldValue<DateOnly>(6),r.IsDBNull(7)?null:r.GetFieldValue<DateOnly>(7),
            r.IsDBNull(8)?null:r.GetFieldValue<DateOnly>(8),r.IsDBNull(9)?null:JsonSerializer.Deserialize<ReportNotes>(r.GetString(9)),
            r.IsDBNull(10)?null:r.GetFieldValue<DateOnly>(10),r.GetInt32(11)));
        return Results.Ok(rows);
    }
    static async Task<IResult> Publish(NpgsqlDataSource db,Member m,Guid id,BriefResult input)
    {
        if(!m.Can(Rights.AllProjects|Rights.Files) || !(m.Can(Rights.Intake)||m.Can(Rights.Revise)))return Denied();
        if(string.IsNullOrWhiteSpace(input.English)||input.English.Length>80000||input.Arabic?.Length>80000 ||
           input.English.Contains('\0')||input.Arabic?.Contains('\0')==true)return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        await using var locked=new NpgsqlCommand("SELECT id FROM projects WHERE id=$1 FOR UPDATE",conn);
        locked.Parameters.AddWithValue(id);
        if(await locked.ExecuteScalarAsync()==null)return Results.NotFound();
        await using var cmd=new NpgsqlCommand("""
            UPDATE projects SET summary=$3::jsonb WHERE id=$1 AND
            $2=(SELECT max(version) FROM events WHERE project_id=$1 AND action IN ('create','revise'))
            AND (summary IS NULL OR (summary->>'English'=$4 AND summary->>'Arabic' IS NULL))
            """,conn);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(input.Source);
        cmd.Parameters.AddWithValue(JsonSerializer.Serialize(input));
        cmd.Parameters.AddWithValue(input.English);
        if(await cmd.ExecuteNonQueryAsync()!=1)return Results.Conflict();
        await tx.CommitAsync();
        return Results.Ok(new Receipt());
    }
    static async Task<IResult> History(NpgsqlDataSource db,Member m)
    {
        if(!Billing(m))return Denied();
        await using var cmd=db.CreateCommand("SELECT snapshot FROM invoices ORDER BY number DESC");
        await using var r=await cmd.ExecuteReaderAsync();
        List<Bill> bills=[];
        while(await r.ReadAsync())bills.Add(JsonSerializer.Deserialize<Bill>(r.GetString(0))!);
        return Results.Ok(bills);
    }
    static async Task<IResult> Issue(NpgsqlDataSource db,Member m,Line[] lines)
    {
        if(!Billing(m))return Denied();
        if(lines.Length is 0 or >500 || lines.Any(x=>x==null) || lines.DistinctBy(x=>x.Project).Count()!=lines.Length)
            return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var ids=lines.Select(x=>x.Project).ToArray();
        await using var query=new NpgsqlCommand("""
            SELECT id,version,title,fee,agency,currency,delivered FROM projects
            WHERE id=ANY($1) AND status='Completed' AND delivered IS NOT NULL AND fee IS NOT NULL
            AND invoice IS NULL AND NOT paid ORDER BY id FOR UPDATE
            """,conn);
        query.Parameters.AddWithValue(ids);
        List<Line> verified=[];
        (string Agency,string Currency,DateOnly Month)? group=null;
        await using(var r=await query.ExecuteReaderAsync())
        while(await r.ReadAsync())
        {
            var date=r.GetFieldValue<DateOnly>(6);
            var key=(r.GetString(4),r.GetString(5),new DateOnly(date.Year,date.Month,1));
            group??=key;
            if(group.Value!=key)return Results.BadRequest();
            verified.Add(new(r.GetGuid(0),r.GetInt32(1),r.GetString(2),r.GetDecimal(3)));
        }
        if(group==null || !verified.ToHashSet().SetEquals(lines))return Results.Conflict();
        await using var seq=new NpgsqlCommand("SELECT nextval('invoice_numbers'),(now() AT TIME ZONE 'Africa/Cairo')::date",conn);
        Bill bill;
        await using(var r=await seq.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            bill=new($"BC-{r.GetInt64(0):D6}",r.GetFieldValue<DateOnly>(1),group.Value.Agency,group.Value.Currency,group.Value.Month,verified.ToArray());
        }
        await using var save=new NpgsqlCommand("INSERT INTO invoices VALUES($1,$2,$3::jsonb)",conn);
        save.Parameters.AddWithValue(bill.Number);
        save.Parameters.AddWithValue(m.Name);
        save.Parameters.AddWithValue(JsonSerializer.Serialize(bill));
        await save.ExecuteNonQueryAsync();
        await using var mark=new NpgsqlCommand("UPDATE projects SET invoice=$1 WHERE id=ANY($2)",conn);
        mark.Parameters.AddWithValue(bill.Number);
        mark.Parameters.AddWithValue(ids);
        await mark.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return Results.Ok(bill);
    }
}
