using Briefcase.Central;
using Npgsql;
using StudioHub;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// The original desktop editor has a richer aggregate than Plan. Preserve all its fields,
// but never send a credential file or accept a filename supplied by a workstation.
static partial class Desktop
{
    public static void Map(WebApplication app,NpgsqlDataSource db,Func<HttpContext,Member> actor,string root)
    {
        MapFiles(app,db,actor,root);
        app.MapGet("/desktop",(HttpContext c,long after)=>Read(db,actor(c),after));
        app.MapPost("/desktop",(HttpContext c,NativeRow[] changes)=>Write(db,actor(c),changes));
        app.MapPost("/desktop/number",(HttpContext c,NpgsqlDataSource source)=>ReserveNumber(source,actor(c)));
        app.MapPut("/desktop/packages/{project}/{id:guid}",(HttpContext c,string project,Guid id)=>Package(db,actor(c),id,project,c.Request));
        app.MapGet("/desktop/packages/{id:guid}",(HttpContext c,Guid id)=>Package(db,actor(c),id,null,c.Request,root));
    }
    // Allocate once per intake. Never reuse an ID after a client loses its connection.
    static async Task<IResult> ReserveNumber(NpgsqlDataSource db,Member member)
    {
        await using var conn=await db.OpenConnectionAsync();
        var staff=(await Directory(conn)).Single(x=>x.Login==member.Name);
        if(!Can(staff,P.Intake))return Results.StatusCode(403);
        await using var cmd=new NpgsqlCommand("UPDATE desktop_project_counter SET last_id=last_id+1 RETURNING last_id",conn);
        return Results.Ok((int)(await cmd.ExecuteScalarAsync())!);
    }
    static async Task<IResult> Package(NpgsqlDataSource db,Member member,Guid id,string? project,HttpRequest request,string? root=null)
    {
        await using var conn=await db.OpenConnectionAsync();
        var people=await Directory(conn);
        var a=people.Single(x=>x.Login==member.Name);
        await using var find=new NpgsqlCommand(project==null?
            "SELECT body FROM desktop_records WHERE key=(SELECT project FROM desktop_packages WHERE id=$1)":
            "SELECT body FROM desktop_records WHERE key=$1",conn);
        find.Parameters.AddWithValue(project==null?(object)id:"project:"+project);
        if(await find.ExecuteScalarAsync() is not string text || View("project:",JsonNode.Parse(text)!,a,people) is not {} p)
            return Results.NotFound();
        if(project==null)
        {
            if(!(p["Checkups"] is JsonArray checks && checks.Any(x=>x?["PackageId"]?.ToString()==id.ToString())) &&
                !(p["CreativeDirections"] is JsonArray files && files.Any(x=>x?["Id"]?.ToString()==id.ToString())))return Results.NotFound();
            await using var linked=new NpgsqlCommand("SELECT file_id FROM desktop_packages WHERE id=$1",conn);
            linked.Parameters.AddWithValue(id);
            if(await linked.ExecuteScalarAsync() is Guid fileId)
                return await Download(conn,fileId,root!,request,true);
            await using var get=new NpgsqlCommand("SELECT content FROM desktop_packages WHERE id=$1",conn);
            get.Parameters.AddWithValue(id);
            return Results.Bytes((byte[])(await get.ExecuteScalarAsync())!,"application/zip");
        }
        if(!(Can(a,P.SendCheckups) && (p["Lead"]?.ToString()==a.Name||Has(p["Contributors"],a.Name))) &&
            !(Can(a,P.SubmitCreative) && (p["Routing"]?["LeadId"]?.ToString()==a.Id||Has(p["Routing"]?["ContributorIds"],a.Id))))
            return Results.StatusCode(403);
        if(request.ContentLength is not (>0 and <=25165824))return Results.BadRequest();
        await using var save=new NpgsqlCommand("INSERT INTO desktop_packages(id,project,author,content) VALUES($1,$2,$3,$4) ON CONFLICT DO NOTHING",conn);
        save.Parameters.AddWithValue(id);
        save.Parameters.AddWithValue("project:"+project);
        save.Parameters.AddWithValue(member.Name);
        using var bytes=new MemoryStream();
        await request.Body.CopyToAsync(bytes,request.HttpContext.RequestAborted);
        save.Parameters.AddWithValue(bytes.ToArray());
        return await save.ExecuteNonQueryAsync()==1?Results.Ok():Results.Conflict();
    }
    static async Task<Staff[]> Directory(NpgsqlConnection conn)
    {
        await using var q=new NpgsqlCommand("""
            SELECT name,login_email,role,rights,suspended,leader,employee_number,desktop_profile
            FROM members WHERE role<>'Developer' ORDER BY employee_number
            """,conn);
        await using var r=await q.ExecuteReaderAsync();
        var result=new List<Staff>();
        while(await r.ReadAsync())
        {
            var login=r.GetString(0);
            var role=Enum.Parse<DemoRole>(r.GetString(2));
            var info=r.IsDBNull(7)?null:JsonNode.Parse(r.GetString(7));
            var permissions=info?["Permissions"] is {} bits?(P)bits.GetValue<long>():Permissions.Defaults(role);
            var rights=r.IsDBNull(3)?Access.Defaults[role.ToString()]:(Rights)r.GetInt32(3);
            if(rights==Rights.None)permissions=P.None;
            foreach(var (right,mask) in new[]{
                (Rights.AllProjects,P.Projects|P.Team|P.EditTeam|P.ApproveLeave|P.ReviewDepartures),
                (Rights.Intake,P.Intake),(Rights.Edit,P.Assign|P.ManageMeetings|P.ScheduleCheckups),
                (Rights.Revise,P.Brief|P.ConfirmBrief),(Rights.Submit,P.Deliver|P.SendCheckups),
                (Rights.Assigned,P.Work),(Rights.Files,P.Downloads),(Rights.Review,P.ReviewFinal|P.ReviewCreative|P.AssignedFinalReview),
                (Rights.Finance,P.Finance|P.FinanceReports|P.Fees|P.Quotes|P.Invoices|P.Payments|P.Void|P.FinanceExport),
                (Rights.Pay,P.Payments|P.Invoices|P.Void)})
                if(!rights.HasFlag(right))permissions&=~mask;
            if(role==DemoRole.Creative && !rights.HasFlag(Rights.ReviewQueue))
                permissions&=~(P.Creative|P.SubmitCreative|P.ReviewCreative|P.AssignedFinalReview);
            if(role==DemoRole.Accountant && !rights.HasFlag(Rights.BillingQueue))
                permissions&=~(P.Finance|P.FinanceReports|P.Fees|P.Quotes|P.Invoices|P.Payments|P.Void|P.FinanceExport);
            if(!permissions.HasFlag(P.Projects) && !permissions.HasFlag(P.Finance))
                permissions&=~(P.Reports|P.Reviews|P.Snapshots|P.ReportExport);
            int number=info?["EmployeeNumber"]?.GetValue<int>()??0;
            result.Add(new(login,r[1] as string??login+"@studiohub.example",info?["Name"]?.ToString()??login,
                info?["PersonId"]?.ToString()??"person-"+login,role.ToString(),(long)permissions,
                number>0?number:r.GetInt32(6),r[5] as string,r.GetBoolean(4)));
        }
        return result.ToArray();
    }
    internal static async Task<bool> HasPermission(NpgsqlDataSource db,Member member,P permission)
    {
        await using var conn=await db.OpenConnectionAsync();
        var actor=(await Directory(conn)).SingleOrDefault(x=>x.Login==member.Name);
        return actor is {Suspended:false} && Can(actor,permission);
    }
    static bool Can(Staff a,P p)=>((P)a.Permissions& p)==p;
    static bool Has(JsonNode? list,string name)=>list is JsonArray array && array.Any(v=>v?.ToString()==name);
    static bool Visible(Staff a,JsonNode p,Staff[] people)
    {
        if(Can(a,P.Projects)||Can(a,P.Finance))return true;
        if(p["DeletedAt"]!=null || p["ArchivedDemo"]?.GetValue<bool>()==true)return false;
        if(Can(a,P.Work) && people.Any(d=>(d.Login==a.Login||d.Leader==a.Login && Can(a,P.RequestCheckups)) &&
            (p["Lead"]?.ToString()==d.Name||Has(p["Contributors"],d.Name))))return true;
        var route=p["Routing"];
        return Can(a,P.Creative) && (route?["LeadId"]?.ToString()==a.Id||Has(route?["ContributorIds"],a.Id)||
            Has(route?["ReviewerIds"],a.Id)||p["FinalReviewerId"]?.ToString()==a.Id);
    }
    static readonly string[] Financial=["Fee","FeeCurrency","PaidAmount","Approval","Finance"];
    static readonly string[] Content=["Brief","Attachments","BriefVersions","BriefSummary","Analysis","ArabicBrief","ArabicHighlights",
        "CreativeDirections","Updates","FinalSubmissions","Checkups","MemoryItems","ClientFeedback","Meetings"];
    static IEnumerable<string> Hidden(Staff a)
    {
        if(!Can(a,P.Finance) && !Can(a,P.Assign))foreach(var k in Financial)yield return k;
        if(!Can(a,P.Projects) && !Can(a,P.Downloads) && !Can(a,P.Creative))
            foreach(var k in Content)yield return k;
    }
    static bool Invited(JsonNode? meeting,Staff a) =>
        Can(a,P.Meetings) && meeting?["Confirmed"]?.GetValue<bool>()==true &&
        (Has(meeting["Attendees"],a.Id) || meeting["Actions"] is JsonArray actions &&
            actions.Any(action=>action?["OwnerId"]?.ToString()==a.Id));

    // Invited staff can see a meeting without gaining project or file access.
    static JsonObject? Invitation(JsonNode data,Staff a)
    {
        if(data["DeletedAt"]!=null || data["ArchivedDemo"]?.GetValue<bool>()==true ||
            data["Meetings"] is not JsonArray meetings)return null;
        var invited=meetings.Where(m=>Invited(m,a)).ToArray();
        if(invited.Length==0)return null;
        return new JsonObject {
            ["Id"]=data["Id"]!.DeepClone(), ["Title"]=data["Title"]!.DeepClone(),
            ["Client"]="", ["Region"]="", ["Brief"]="", ["MissingDetails"]="",
            ["Received"]=data["Received"]?.DeepClone(), ["Attachments"]=new JsonArray(),
            ["Meetings"]=new JsonArray(invited.Select(m=>m!.DeepClone()).ToArray()),
            ["Notices"]=new JsonArray((data["Notices"] as JsonArray??new()).Where(n=>
                n?["RecipientPersonId"]?.ToString()==a.Id && n["Kind"]?.ToString()=="Meeting")
                .Select(n=>n!.DeepClone()).ToArray())
        };
    }

    static bool MergeMeetings(JsonNode original,JsonObject submitted,Staff a)
    {
        if(submitted["Meetings"] is not JsonArray meetings || original["Meetings"] is not JsonArray prior)
            return JsonNode.DeepEquals(original["Meetings"],submitted["Meetings"]);
        var expected=prior.Where(m=>Invited(m,a)).ToArray();
        if(meetings.Count!=expected.Length)return false;
        foreach(var meeting in expected)
        {
            var next=meetings.FirstOrDefault(m=>m?["Id"]?.ToString()==meeting!["Id"]?.ToString());
            if(next==null)return false;
            if(meeting!["Cancelled"]?.GetValue<bool>()!=true && meeting["Actions"] is JsonArray actions)
                foreach(var action in actions.Where(x=>x?["OwnerId"]?.ToString()==a.Id))
                    if(next["Actions"] is JsonArray changes && changes.Any(x=>x?["Id"]?.ToString()==action!["Id"]?.ToString()
                        && x?["Done"]?.GetValue<bool>()==true))action!["Done"]=true;
            if(!JsonNode.DeepEquals(meeting,next))return false;
        }
        submitted["Meetings"]=prior.DeepClone();
        return true;
    }
    static JsonNode? View(string key,JsonNode data,Staff a,Staff[] people)
    {
        if(key.StartsWith("day:"))
        {
            var person=data["Person"]?.ToString();
            if(!(a.Role=="Admin"&&Can(a,P.Team)) && a.Id!=person &&
                !(Can(a,P.RequestCheckups)&&people.Any(p=>p.Id==person&&p.Leader==a.Login)))return null;
        }
        else if(key.StartsWith("project:"))
        {
            if(!Visible(a,data,people))return Invitation(data,a);
            foreach(var k in Hidden(a))if(k!="Meetings")data[k]=k switch {"Attachments"=>new JsonArray(),"Brief"=>"",_=>null};
            if(!Can(a,P.ManageMeetings) && data["Meetings"] is JsonArray meetings)
                for(int i=meetings.Count-1;i>=0;i--)if(!Invited(meetings[i],a))meetings.RemoveAt(i);
            if(!Can(a,P.Finance) && !Can(a,P.Assign) && data["Notices"] is JsonArray notices)
                for(int i=notices.Count-1;i>=0;i--)if(notices[i]?["Kind"]?.ToString()=="FeesReady")notices.RemoveAt(i);
        }
        else if(key.StartsWith("person:"))
        {
            if(key!="person:"+a.Id && !Can(a,P.Team)&&!Can(a,P.ApproveLeave))data["LeaveRequests"]=null;
        }
        else if(key is "reviews" or "reports" && !Can(a,P.Reports))return null;
        else if(key=="rules" && !Can(a,P.Rules))return null;
        return data;
    }
    // Avoid loading every attachment and screenshot for each activity tick.
    // Unchanged rows use only access metadata and return an empty payload.
    static string Visibility(string key,JsonNode body)
    {
        var fields=new JsonObject();
        if(key.StartsWith("day:"))fields["Person"]=body["Person"]!.DeepClone();
        if(key.StartsWith("project:"))
        {
            foreach(var name in new[]{"Id","Title","Lead","Contributors","Routing","FinalReviewerId","DeletedAt","ArchivedDemo"})
                fields[name]=body[name]?.DeepClone();
            if(body["Meetings"] is JsonArray meetings)
            {
                var invites=new JsonArray();
                foreach(var m in meetings.Where(m=>m?["Confirmed"]?.GetValue<bool>()==true))
                {
                    var ids=new HashSet<string>();
                    if(m!["Attendees"] is JsonArray attendees)
                        foreach(var id in attendees)if(id!=null)ids.Add(id.ToString());
                    if(m["Actions"] is JsonArray actions)
                        foreach(var action in actions)if(action?["OwnerId"] is {} owner)ids.Add(owner.ToString());
                    invites.Add(new JsonObject { ["Confirmed"]=true, ["Attendees"]=JsonSerializer.SerializeToNode(ids) });
                }
                fields["Meetings"]=invites;
            }
        }
        return fields.ToJsonString();
    }
    static async Task<IResult> Read(NpgsqlDataSource db,Member member,long after)
    {
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        await using var clock=new NpgsqlCommand("SELECT revision FROM desktop_clock",conn);
        long revision=(long)(await clock.ExecuteScalarAsync())!;
        if(after==revision)return Results.Ok(new NativeState(revision,[],[]));
        var people=await Directory(conn);
        var a=people.Single(p=>p.Login==member.Name);
        List<NativeRow> rows=[];
        await using var q=new NpgsqlCommand("""
            SELECT key,version,CASE WHEN version<=$1 THEN coalesce(visibility,body) ELSE body END
            FROM desktop_records WHERE expiry IS NULL OR expiry>(now() AT TIME ZONE 'Africa/Cairo')::date ORDER BY key DESC
            """,conn);
        q.Parameters.AddWithValue(after);
        await using var r=await q.ExecuteReaderAsync();
        while(await r.ReadAsync())
        {
            var key=r.GetString(0);
            if(key.StartsWith("day:") && !member.Progress && a.Role!="Admin")continue;
            var data=View(key,JsonNode.Parse(r.GetString(2))!,a,people);
            if(data!=null)rows.Add(new(key,r.GetInt64(1),r.GetInt64(1)<=after?"":data.ToJsonString()));
        }
        return Results.Ok(new NativeState(revision,people,rows.ToArray()));
    }

    static bool Allowed(Staff a,string k)=>k switch
    {
        "Notices"=>Can(a,P.Notifications),
        "Finance"=>Can(a,P.Finance) || Can(a,P.Assign),
        "PaidAmount"=>Can(a,P.Payments),
        "Fee" or "FeeCurrency" or "Approval"=>Can(a,P.Assign)||Can(a,P.Fees),
        "FinalSubmissions"=>Can(a,P.Deliver)||Can(a,P.ReviewFinal)||Can(a,P.AssignedFinalReview),
        "ReviewFlaggedForScopeChange"=>Can(a,P.Deliver)||Can(a,P.Brief)||Can(a,P.Assign),
        "Checkups"=>Can(a,P.SendCheckups)||Can(a,P.ReviewCheckups),
        "Checkpoints"=>Can(a,P.ScheduleCheckups)||Can(a,P.RequestCheckups)||Can(a,P.SendCheckups)||Can(a,P.ReviewCheckups),
        "Meetings"=>Can(a,P.ManageMeetings)||Can(a,P.Meetings),
        "CreativeDirections"=>Can(a,P.SubmitCreative)||Can(a,P.ReviewCreative),
        "CreativeHandoffs"=>Can(a,P.Assign)||Can(a,P.ReviewCreative),
        "Routing" or "RoutingHistory"=>Can(a,P.Assign),
        "ArabicBrief" or "ArabicHighlights" or "BriefSummary" or "Analysis" or "BriefSummaryPending" or "BriefSummaryProvisional" or "SuggestedDeadline"=>Can(a,P.Brief)||Can(a,P.Work),
        "Updates"=>Can(a,P.Updates),
        "ClientFeedback"=>Can(a,P.ClientFeedback)||Can(a,P.SendCheckups),
        "ContractId"=>Can(a,P.Contracts),
        "MemoryItems"=>Can(a,P.Memory),
        "Holds"=>Can(a,P.Holds),
        "DeliveredOn" or "StageHistory"=>Can(a,P.ReviewFinal)||Can(a,P.AssignedFinalReview)||Can(a,P.Assign),
        "DeletedAt"=>a.Role=="Admin" && Can(a,P.Projects),
        "BriefVersions" or "Brief" or "Attachments" or "MissingDetails"=>Can(a,P.Brief)||Can(a,P.ConfirmBrief),
        _=>Can(a,P.Assign)
    };

    static bool Validate(NativeRow row,JsonNode body,JsonNode? before,Staff a,Staff[] people)
    {
        if(row.Key.StartsWith("project:"))
        {
            if(body is not JsonObject p || row.Key!="project:"+p["Id"] ||
               !Regex.IsMatch(row.Key,@"^project:SH-[0-9]{3,9}$") || p["Title"] is null || p["Attachments"] is not JsonArray)return false;
            if(before==null)return Can(a,P.Intake) && p["DeletedAt"]==null &&
                p["Finance"]==null && p["FinalSubmissions"]==null &&
                (Can(a,P.Assign) || (p["Lead"]==null && p["Approval"]==null && p["Fee"]==null && p["DeliveredOn"]==null));
            var filtered=View(row.Key,before.DeepClone(),a,people);
            if(filtered==null)return false;
            if(!Can(a,P.ManageMeetings) && !MergeMeetings(before.DeepClone(),p,a))return false;
            if(!Visible(a,before,people))
            {
                var inviteNotices=before["Notices"]?.DeepClone() as JsonArray;
                if(inviteNotices!=null && Can(a,P.Notifications) && p["Notices"] is JsonArray updates)
                    foreach(var n in inviteNotices.Where(n=>n?["RecipientPersonId"]?.ToString()==a.Id && n["Kind"]?.ToString()=="Meeting"))
                        if(updates.Any(u=>u?["Id"]?.ToString()==n!["Id"]?.ToString() && u?["IsRead"]?.GetValue<bool>()==true))
                            n!["IsRead"]=true;
                var merged=p["Meetings"]?.DeepClone();
                p.Clear();
                foreach(var pair in before.AsObject())p[pair.Key]=pair.Value?.DeepClone();
                p["Meetings"]=merged;
                p["Notices"]=inviteNotices;
                return true;
            }
            if(!Hidden(a).Contains("Finance") && !JsonNode.DeepEquals(before["Finance"],p["Finance"]))
            {
                if(p["Finance"] is not JsonObject next)return false;
                var ledger=before["Finance"] as JsonObject??new JsonObject {
                    ["Invoices"]=new JsonArray(),["Payments"]=new JsonArray(),["Quotations"]=new JsonArray()
                };
                if(!Can(a,P.Invoices)&&!JsonNode.DeepEquals(ledger["Invoices"],next["Invoices"]))return false;
                if(!Can(a,P.Payments)&&!JsonNode.DeepEquals(ledger["Payments"],next["Payments"]))return false;
                if(!Can(a,P.Quotes)&&!JsonNode.DeepEquals(ledger["Quotations"],next["Quotations"]))return false;
            }
            if(!Hidden(a).Contains("FinalSubmissions") && !Can(a,P.ReviewFinal) &&
                !(Can(a,P.AssignedFinalReview) && before["FinalReviewerId"]?.ToString()==a.Id) &&
                !JsonNode.DeepEquals(before["FinalSubmissions"],p["FinalSubmissions"]))
            {
                if(p["FinalSubmissions"] is not JsonArray submissions || !Can(a,P.Deliver) ||
                    (before["Lead"]?.ToString()!=a.Name && !Has(before["Contributors"],a.Name)))return false;
                var existing=before["FinalSubmissions"] as JsonArray??new JsonArray();
                if(submissions.Count<existing.Count || submissions.Count>existing.Count+1)return false;
                for(int i=0;i<submissions.Count;i++)
                {
                    if(i>=existing.Count)
                    {
                        if(submissions[i]?["Designer"]?.ToString()!=a.Name||submissions[i]?["Decision"]!=null)return false;
                    }
                    else
                    {
                        var prior=existing[i]!.DeepClone();
                        if(prior["Designer"]?.ToString()==a.Name && prior["DesignerNotice"] is JsonObject notice &&
                            submissions[i]?["DesignerNotice"]?["IsRead"]?.GetValue<bool>()==true)notice["IsRead"]=true;
                        if(!JsonNode.DeepEquals(submissions[i],prior))return false;
                    }
                }
            }
            foreach(var k in Hidden(a))if(k!="Meetings")p[k]=before[k]?.DeepClone();
            if(!Can(a,P.Finance) && !Can(a,P.Assign) && before["Notices"] is JsonArray notices)
            {
                var list=p["Notices"] as JsonArray;
                if(list!=null && list.Any(n=>n?["Kind"]?.ToString()=="FeesReady"))return false;
                foreach(var n in notices.Where(n=>n?["Kind"]?.ToString()=="FeesReady"))
                {
                    if(list==null)p["Notices"]=list=new JsonArray();
                    list.Add(n!.DeepClone());
                }
            }
            foreach(var key in before.AsObject().Select(x=>x.Key).Union(p.Select(x=>x.Key)))
                if(!JsonNode.DeepEquals(before[key],p[key]) && !Allowed(a,key))return false;
            return true;
        }
        if(row.Key.StartsWith("person:"))
        {
            if(body is not JsonObject profile || "person:"+profile["Id"]!=row.Key || !people.Any(s=>"person:"+s.Id==row.Key))return false;
            bool editor=Can(a,P.EditTeam),approver=Can(a,P.ApproveLeave);
            if(editor && approver)return true;
            if(editor && !JsonNode.DeepEquals(before?["LeaveRequests"],profile["LeaveRequests"]) &&
               row.Key!="person:"+a.Id)return false;
            if(editor && JsonNode.DeepEquals(before?["LeaveRequests"],profile["LeaveRequests"]))return true;
            if(approver && before is JsonObject prior)
            {
                // Leave decisions grant no permission to edit a colleague's profile.
                return prior.Select(x=>x.Key).Union(profile.Select(x=>x.Key))
                    .All(key=>key is "Leave" or "LeaveRequests" || JsonNode.DeepEquals(prior[key],profile[key]));
            }
            if(row.Key!="person:"+a.Id || !Can(a,P.Leave))return false;
            if(before!=null && before.AsObject().Select(x=>x.Key).Union(profile.Select(x=>x.Key))
                .Any(k=>k!="LeaveRequests" && !JsonNode.DeepEquals(before[k],profile[k])))return false;
            if(before==null && (profile["Name"]?.ToString()!=a.Name || profile["Contact"]?.ToString()!=a.Email ||
                profile["Active"]?.GetValue<bool>()!=true || profile["DesignKey"]?.ToString()!=(Can(a,P.Work)||a.Role=="Designer"?a.Name:null)))
                return false;
            var old=before?["LeaveRequests"] as JsonArray??new();
            if(before==null && profile["Leave"]!=null)return false;
            if(profile["LeaveRequests"] is not JsonArray requests)return false;
            if(requests.Count==old.Count)
                return requests.Zip(old).All(pair=>{
                    if(pair.First?["MemberRead"]?.ToString()=="true" && pair.Second?["Approved"]!=null)
                        pair.Second["MemberRead"]=true;
                    return JsonNode.DeepEquals(pair.First,pair.Second);
                });
            return requests.Count==old.Count+1 && old.All(x=>requests.Any(y=>JsonNode.DeepEquals(x,y))) &&
                requests.Where(x=>!old.Any(y=>JsonNode.DeepEquals(x,y))).All(x=>x?["Approved"]==null && x?["DecidedAt"]==null);
        }
        return row.Key switch {
            "agencies"=>Can(a,P.Agencies),"contracts"=>Can(a,P.Contracts),"reviews"=>Can(a,P.Reviews),
            "reports"=>Can(a,P.Snapshots)&&Can(a,P.Reports),"rules"=>Can(a,P.Rules),_=>false};
    }
    static async Task<bool> ValidPackages(NpgsqlConnection conn,string key,JsonNode? prior,JsonNode next,Staff actor)
    {
        foreach(var (field,idField,authorField,submit,review) in new[]{
            ("Checkups","PackageId","Designer",P.SendCheckups,P.ReviewCheckups),
            ("CreativeDirections","Id","AuthorId",P.SubmitCreative,P.ReviewCreative)})
        {
            if(JsonNode.DeepEquals(prior?[field],next[field]))continue;
            var old=prior?[field] as JsonArray??new();
            if(next[field] is not JsonArray list || list.Count<old.Count || list.Count>old.Count+1)return false;
            for(int i=0;i<old.Count;i++)
            {
                if(JsonNode.DeepEquals(old[i],list[i]))continue;
                if(!Can(actor,review) || old[i]?["Decision"]!=null || list[i]?["Decision"]==null)return false;
                var expected=old[i]!.DeepClone();
                foreach(var k in field=="Checkups"?new[]{"ReviewedOn","ReviewComment","Decision"}:
                    new[]{"ReviewedOn","ReviewerId","Comments","Decision"})expected[k]=list[i]![k]?.DeepClone();
                if(!JsonNode.DeepEquals(expected,list[i]))return false;
            }
            if(list.Count==old.Count)continue;
            var item=list[^1];
            if(!Can(actor,submit) || item?["Decision"]!=null ||
                item?[authorField]?.ToString()!=(field=="Checkups"?actor.Name:actor.Id) ||
                !Guid.TryParse(item?[idField]?.ToString(),out var id) ||
                old.Any(x=>x?[idField]?.ToString()==id.ToString()))return false;
            await using var lookup=new NpgsqlCommand(
                "SELECT 1 FROM desktop_packages WHERE id=$1 AND project=$2 AND author=$3",conn);
            lookup.Parameters.AddWithValue(id);
            lookup.Parameters.AddWithValue(key);
            lookup.Parameters.AddWithValue(actor.Login);
            if(await lookup.ExecuteScalarAsync()==null)return false;
        }
        return true;
    }
    static bool ValidReview(JsonArray shots,JsonArray prior,JsonNode review)
    {
        var end=shots.LastOrDefault(s=>s?["Image"]?.ToString()==review["End"]?.ToString());
        if(end?["End"]?.GetValue<bool>()!=true || prior.Any(r=>r?["End"]?.ToString()==review["End"]?.ToString()))return false;
        var project=end["Project"]?.ToString();
        var pair=shots.Where(s=>s?["Project"]?.ToString()==project).ToList();
        var start=pair.LastOrDefault(s=>s?["End"]?.GetValue<bool>()==false);
        return !string.IsNullOrWhiteSpace(project) && pair.Last()==end && start!=null &&
            start["Image"]?.ToString()==review["Start"]?.ToString();
    }
    static async Task<IResult> Write(NpgsqlDataSource db,Member member,NativeRow[] changes)
    {
        if(changes.Length is 0 or >1000 || changes.Any(x=>x==null||string.IsNullOrEmpty(x.Key)||x.Key.Length>160||
            x.Key.Contains('\0')||string.IsNullOrWhiteSpace(x.Data))||changes.DistinctBy(x=>x.Key).Count()!=changes.Length)return Results.BadRequest();
        await using var conn=await db.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var people=await Directory(conn);
        var a=people.Single(p=>p.Login==member.Name);
        await using var clock=new NpgsqlCommand("UPDATE desktop_clock SET revision=revision+1 RETURNING revision",conn);
        var revision=(long)(await clock.ExecuteScalarAsync())!;
        var details=new List<string[]>();
        foreach(var row in changes)
        {
            bool progress=row.Key.StartsWith("day:");
            await using var lookup=new NpgsqlCommand("SELECT version,body FROM desktop_records WHERE key=$1",conn);
            lookup.Parameters.AddWithValue(row.Key);
            JsonNode? before=null;
            await using(var r=await lookup.ExecuteReaderAsync())
            {
                if(await r.ReadAsync())
                {
                    if(r.GetInt64(0)!=row.Version)return Results.Conflict();
                    before=JsonNode.Parse(r.GetString(1));
                }
                else if(row.Version!=0)return Results.Conflict();
            }
            try
            {
                var body=JsonNode.Parse(row.Data);
                if(body==null)return Results.BadRequest();
                DateOnly? expiry=null;
                if(progress)
                {
                    if(!DateOnly.TryParseExact(body["Day"]?.ToString(),"yyyy-MM-dd",out var date) ||
                        row.Key!=$"day:{date:yyyyMMdd}:{body["Person"]}" || body["Reviews"] is not JsonArray reviews)return Results.BadRequest();
                    if(body["Record"] is not JsonObject record || body["Images"] is not JsonObject images ||
                        !JsonNode.DeepEquals(record["Person"],body["Person"]) || !JsonNode.DeepEquals(record["Day"],body["Day"]))
                        return Results.BadRequest();
                    // Clients send a screenshot only once. Do not let a subsequent activity sample replace it.
                    if(before?["Images"] is JsonObject stored)
                        foreach(var (id,bytes) in stored)
                        {
                            if(images.ContainsKey(id) && !JsonNode.DeepEquals(images[id],bytes))return Results.Conflict();
                            if(!images.ContainsKey(id))images[id]=bytes?.DeepClone();
                        }
                    var shots=record["Shots"] as JsonArray??new();
                    if(shots.Count!=images.Count || shots.Any(s=>!Guid.TryParse(s?["Image"]?.ToString(),out var id) ||
                        images[id.ToString()]==null))return Results.BadRequest();
                    if(before?["Record"]?["Shots"] is JsonArray priorShots &&
                        (shots.Count<priorShots.Count || !priorShots.Zip(shots).All(pair=>JsonNode.DeepEquals(pair.First,pair.Second))))
                        return Results.Conflict();
                    expiry=date.AddDays(30);
                    if(a.Role=="Designer" && member.Progress && a.Id==body["Person"]?.ToString() && Can(a,P.Work|P.Attendance))
                    {
                        await using var shift=new NpgsqlCommand("SELECT 1 FROM shifts WHERE member=$1 AND day=$2 AND departure IS NULL AND day+1+time '07:00'>(now() AT TIME ZONE 'Africa/Cairo')",conn);
                        shift.Parameters.AddWithValue(member.Name);shift.Parameters.AddWithValue(date);
                        if(await shift.ExecuteScalarAsync()==null || !JsonNode.DeepEquals(before?["Reviews"]??new JsonArray(),reviews))return Results.StatusCode(403);
                    }
                    else if(before is not JsonObject previous || a.Id is not ("person-ziad" or "person-rashidi") ||
                        a.Role!="Admin" || !Can(a,P.Team) || previous["Reviews"] is not JsonArray prior ||
                        reviews.Count!=prior.Count+1 || reviews[^1]?["Reviewer"]?.ToString()!=a.Id ||
                        !ValidReview(shots,prior,reviews[^1]!) ||
                        !prior.Zip(reviews).All(x=>JsonNode.DeepEquals(x.First,x.Second)) ||
                        previous.Any(k=>k.Key!="Reviews"&&!JsonNode.DeepEquals(k.Value,body[k.Key])))return Results.StatusCode(403);
                }
                else if(!Validate(row,body,before,a,people))return Results.StatusCode(403);
                if(row.Key.StartsWith("project:") && (!await ValidPackages(conn,row.Key,before,body,a) ||
                    !await ValidFiles(conn,row.Key,before,body,a)))
                    return Results.StatusCode(403);
                if(before==null && row.Key.StartsWith("project:"))
                {
                    await using var bump=new NpgsqlCommand("UPDATE desktop_project_counter SET last_id=greatest(last_id,$1)",conn);
                    bump.Parameters.AddWithValue(int.Parse(row.Key[11..]));
                    await bump.ExecuteNonQueryAsync();
                }
                if(!progress && body is JsonObject obj)
                {
                    foreach(var field in obj)
                    {
                        var old=before?[field.Key];
                        if(JsonNode.DeepEquals(old,field.Value))continue;
                        static string Describe(string key,JsonNode? value) => value switch
                        {
                            null=>"—",
                            JsonArray list=>$"{list.Count} entries",
                            JsonValue when key is "Title" or "Client" or "Lead" or "Due" or "InitialDeadline" or
                                "Received" or "DeliveredOn" or "Region" or "Name" or "Active" or "Department" or "DeletedAt" => value.ToString(),
                            _=>"Updated"
                        };
                        details.Add([row.Key+" · "+field.Key,Describe(field.Key,old),Describe(field.Key,field.Value)]);
                    }
                }
                if(row.Key.StartsWith("project:") && body["Finance"]?["Invoices"] is JsonArray invoices)
                {
                    foreach(var invoice in invoices)
                    {
                        if(invoice?["Number"] is not {} number || invoice["Id"] is not {} id)return Results.BadRequest();
                        await using var reserve=new NpgsqlCommand("""
                            INSERT INTO desktop_invoice_numbers(number,id) VALUES(upper($1),$2)
                            ON CONFLICT(number) DO UPDATE SET id=excluded.id WHERE desktop_invoice_numbers.id=excluded.id
                            """,conn);
                        reserve.Parameters.AddWithValue(number.ToString());
                        reserve.Parameters.AddWithValue(id.ToString());
                        if(await reserve.ExecuteNonQueryAsync()!=1)return Results.Conflict();
                    }
                }
                await using var save=new NpgsqlCommand("""
                    INSERT INTO desktop_records(key,version,body,expiry,visibility) VALUES($1,$2,$3,$4,$5) ON CONFLICT(key)
                    DO UPDATE SET version=excluded.version,body=excluded.body,expiry=excluded.expiry,visibility=excluded.visibility
                    """,conn);
                save.Parameters.AddWithValue(row.Key);
                save.Parameters.AddWithValue(revision);
                save.Parameters.AddWithValue(body.ToJsonString());
                save.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Date,(object?)expiry??DBNull.Value);
                save.Parameters.AddWithValue(Visibility(row.Key,body));
                await save.ExecuteNonQueryAsync();
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or FormatException){return Results.BadRequest();}
        }
        await using var audit=new NpgsqlCommand("INSERT INTO desktop_changes(revision,actor,device,changed,details) VALUES($1,$2,$3,$4,$5::jsonb)",conn);
        audit.Parameters.AddWithValue(revision);
        audit.Parameters.AddWithValue(a.Login);
        audit.Parameters.AddWithValue(member.Device);
        audit.Parameters.AddWithValue(changes.Select(x=>x.Key).ToArray());
        audit.Parameters.AddWithValue(JsonSerializer.Serialize(details));
        await audit.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return Results.Ok(revision);
    }
}
