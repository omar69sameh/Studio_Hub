using Briefcase.Central;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using Xunit;
using static System.Net.HttpStatusCode;

public class LocalFactAttribute : FactAttribute
{
    public LocalFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PASSWORD") is null)
            Skip = "Requires Start-Central.ps1 -Test with a fresh private cluster.";
    }
}

public class Workflow
{
    static async Task Reject(HttpStatusCode expected, Func<Task> action) =>
        Assert.Equal(expected,(await Assert.ThrowsAsync<HttpRequestException>(action)).StatusCode);

    [LocalFact]
    public async Task SharedProject()
    {
        int db = int.Parse(Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PORT")!);
        string pw = Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_PASSWORD")!;
        Dictionary<string,string> keys = [];
        await using var app = await Central.Start(db,pw,created:keys.Add);
        int port = new Uri(app.Urls.Single()).Port;
        string workstation=new string('A',64);
        async Task<Workspace> Open(string user,string? key=null)
        {
            var client = new Workspace(port,key??workstation);
            var login=await client.SignIn(new(user,keys[user]));
            if (login.MustChange)
            {
                await Reject(Forbidden,()=>client.List());
                var replacement=Guid.NewGuid().ToString("N");
                await client.ChangePassword(keys[user],replacement);
                keys[user]=replacement;
                await Reject(Unauthorized,()=>client.List());
                Assert.False((await client.SignIn(new(user,replacement))).MustChange);
            }
            return client;
        }
        using var guest = new Workspace(port,workstation);
        await Reject(Unauthorized,()=>guest.List());
        await Reject(Unauthorized,()=>guest.SignIn(new("admin","wrong")));
        await Reject(Forbidden,()=>guest.SignIn(new("designer",keys["designer"])));
        using var owner=await Open("developer");
        await Reject(Forbidden,()=>owner.List());
        var primary=Assert.Single((await owner.Panel())!.Devices);
        Assert.True(primary.Primary);
        await Reject(BadRequest,()=>owner.SaveDevice(new(primary.Id,"Blocked",null,primary.Revision)));
        await owner.SaveDevice(new(primary.Id,"Studio",null,primary.Revision));
        await Reject(Unauthorized,()=>owner.Panel());
        using var dev=await Open("developer");
        using var manager = await Open("manager");
        using var admin = await Open("admin");
        using var designer = await Open("designer");
        using var other = await Open("designer2");
        using var creative = await Open("creative");
        using var accounts = await Open("accounts");
        await Reject(Forbidden,()=>admin.Panel());
        await Reject(Forbidden,()=>manager.SaveMember(new("tester","Admin",Rights.None,false,0)));
        await Reject(BadRequest,()=>dev.SaveMember(new("tester","Developer",Rights.None,false,0)));
        await Reject(BadRequest,()=>dev.SaveMember(new("tester","Admin",Rights.Pay,false,0)));
        await Reject(BadRequest,()=>dev.SaveMember(new("tester","Admin",(Rights)8192,false,0)));
        async Task<Profile> Person(string name) => (await dev.Panel())!.Members.Single(m=>m.Name==name);
        await Reject(BadRequest,async ()=>await dev.SaveMember((await Person("admin")) with {Lead=true}));
        await Reject(BadRequest,async ()=>await dev.SaveMember((await Person("designer")) with {Leader="designer2"}));
        await dev.SaveMember(new("teamlead","Designer",Access.Defaults["Designer"],false,0,true));
        await dev.SaveMember(new("report","Designer",Access.Defaults["Designer"],false,0,false,"teamlead"));
        Assert.Equal("teamlead",(await Person("report")).Leader);
        await Reject(BadRequest,async ()=>await dev.SaveMember((await Person("teamlead")) with { Leader="report" }));
        await dev.SaveMember((await Person("teamlead")) with { Lead=false });
        Assert.Null((await Person("report")).Leader);
        var temp=await dev.SaveMember(new("tester","Designer",Access.Defaults["Designer"],false,0));
        keys["tester"]=temp.Temporary!;
        using var trainee=await Open("tester");
        async Task<Profile> Tester() => (await dev.Panel())!.Members.Single(x=>x.Name=="tester");
        Assert.Contains((await dev.Panel())!.Devices,d=>d.Online.Contains("tester"));
        await Reject(Forbidden,()=>admin.SignOutMember(new("tester","Designer",Rights.None,false,1)));
        await dev.SignOutMember(await Tester());
        await Reject(Unauthorized,()=>trainee.List());
        Assert.DoesNotContain((await dev.Panel())!.Devices,d=>d.Online.Contains("tester"));
        await trainee.SignIn(new("tester",keys["tester"]));
        var originalProfile=await Tester();
        await dev.SaveMember(originalProfile with { Suspended=true });
        await Reject(Conflict,()=>dev.SaveMember(originalProfile));
        await Reject(Unauthorized,()=>trainee.List());
        await Reject(Unauthorized,()=>guest.SignIn(new("tester",keys["tester"])));
        await dev.SaveMember((await Tester()) with { Suspended=false });
        for (int i=0;i<5;i++) await Reject(Unauthorized,()=>guest.SignIn(new("tester","incorrect")));
        await Reject((HttpStatusCode)429,()=>guest.SignIn(new("tester",keys["tester"])));
        var reset=await dev.Reset(await Tester());
        await Reject(Unauthorized,()=>guest.SignIn(new("tester",keys["tester"])));
        keys["tester"]=reset.Temporary!;
        using var restored=await Open("tester");
        var mobileKey=new string('B',64);
        using var laptop=new Workspace(port,mobileKey,"Home laptop");
        await Reject(Forbidden,()=>laptop.SignIn(new("accounts",keys["accounts"])));
        var pending=(await dev.Panel())!.Devices.Single(d=>d.Mode=="Pending");
        await Reject(BadRequest,()=>dev.SaveDevice(new(pending.Id,"Studio",null,pending.Revision,true)));
        await dev.SaveDevice(new(pending.Id,"Personal","accounts",pending.Revision,true));
        await Reject(BadRequest,()=>dev.SaveDevice(new(pending.Id,"Personal","accounts",pending.Revision+1,true,true)));
        Assert.Contains((await dev.Panel())!.Devices,d=>d.Remote && d.Owner=="accounts");
        await Reject(Forbidden,()=>laptop.SignIn(new("admin",keys["admin"])));
        await Reject(Forbidden,()=>laptop.SignIn(new("developer",keys["developer"])));
        var personal=await laptop.SignIn(new("accounts",keys["accounts"]));
        await Reject(Unauthorized,()=>accounts.List());
        Assert.Empty((await laptop.List())!);
        using var copied=new HttpClient(new HttpClientHandler {UseProxy=false});
        copied.DefaultRequestHeaders.Add("Authorization","Bearer "+personal.Token);
        copied.DefaultRequestHeaders.Add("X-Device-Key",workstation);
        Assert.Equal(Unauthorized,(await copied.GetAsync($"http://127.0.0.1:{port}/projects")).StatusCode);
        copied.DefaultRequestHeaders.Remove("X-Device-Key");
        copied.DefaultRequestHeaders.Add("X-Device-Key",mobileKey);
        copied.DefaultRequestHeaders.Add("X-Briefcase-Network","remote");
        var sessionUrl=$"http://127.0.0.1:{port}/session";
        Assert.Equal(NoContent,(await copied.GetAsync(sessionUrl)).StatusCode);
        await dev.SaveDevice(new(pending.Id,"Personal","accounts",pending.Revision+1,false));
        var localOnly=await laptop.SignIn(new("accounts",keys["accounts"]));
        copied.DefaultRequestHeaders.Remove("Authorization");
        copied.DefaultRequestHeaders.Add("Authorization","Bearer "+localOnly.Token);
        Assert.Equal(Unauthorized,(await copied.GetAsync(sessionUrl)).StatusCode);
        Assert.True(await laptop.Active());
        await dev.SaveDevice(new(pending.Id,"Blocked",null,pending.Revision+2));
        await Reject(Unauthorized,()=>laptop.List());
        await Reject(Forbidden,()=>laptop.SignIn(new("accounts",keys["accounts"])));
        await accounts.SignIn(new("accounts",keys["accounts"]));
        Plan plan = new("اختبار • Hall","Example",Plan.Hold,null,null,null,null);
        Document brief = new("brief.pdf",[1,2,3]);
        await Reject(Forbidden,()=>designer.Create(plan,brief));
        Item item = await manager.Create(plan,brief);
        var id = item.Id;
        Assert.Empty((await designer.List())!);
        Assert.Empty((await accounts.List())!);
        Assert.Equal(plan,Assert.Single((await admin.List())!).Plan);
        var revised = await manager.Update(id,new(1,"revise",File:new("revision.pdf",[4,5])));
        Assert.Equal(2,revised.Version);
        await Reject(Conflict,()=>admin.Update(id,new(1,"edit",plan)));
        plan = plan with { Status=Plan.Work, Deadline=new DateOnly(2030,1,1), Fee=125.50m,
            Currency="EGP", Designer="designer" };
        foreach(var bad in new[]{plan with { Designer="accounts" },plan with { Deadline=null },
            plan with { Fee=null },plan with { Status=Plan.Done,Designer=null },plan with { Currency="egp" }})
            await Reject(BadRequest,()=>admin.Update(id,new(2,"edit",bad)));
        await admin.Update(id,new(2,"edit",plan));
        Assert.Empty((await other.List())!);
        Assert.Null(Assert.Single((await designer.List())!).Plan.Fee);
        Assert.Equal(plan,Assert.Single((await accounts.List())!).Plan);
        await Reject(NotFound,()=>other.File(id,2));
        await Reject(NotFound,()=>accounts.File(id,2));
        await Reject(Forbidden,()=>designer.Update(id,new(3,"edit",plan)));
        Assert.Equal(new byte[]{4,5},await designer.File(id,2));
        Assert.Equal(brief.Content,await designer.File(id,1));
        await dev.SaveMember((await Tester()) with {Rights=Rights.AllProjects});
        await Reject(Unauthorized,()=>restored.List());
        using var limited=await Open("tester");
        Assert.Null(Assert.Single((await limited.List())!).Plan.Fee);
        await Reject(NotFound,()=>limited.File(id,1));
        await Reject(Forbidden,()=>limited.Update(id,new(3,"edit",plan)));
        await dev.SaveMember((await Tester()) with {Rights=Rights.AllProjects|Rights.Files|Rights.Finance});
        using var expanded=await Open("tester");
        Assert.Equal(plan,Assert.Single((await expanded.List())!).Plan);
        Assert.Equal(brief.Content,await expanded.File(id,1));
        await dev.SaveMember((await Tester()) with {Rights=Rights.None});
        await Reject(Unauthorized,()=>expanded.File(id,1));
        await designer.Update(id,new(3,"submit",File:new("sample.png",[6])));
        Assert.Equal("Submitted",Assert.Single((await creative.List())!).Review);
        await creative.Update(id,new(4,"changes",Note:"Move the door"));
        Assert.Equal("Move the door",Assert.Single((await designer.List())!).History.Last().Note);
        await designer.Update(id,new(5,"submit",File:new("new.png",[7])));
        await Reject(Conflict,()=>creative.Update(id,new(4,"approve")));
        Assert.Equal(new byte[]{7},await creative.File(id,6));
        await creative.Update(id,new(6,"approve"));
        async Task<bool> Race(Workspace client)
        {
            try { await client.Update(id,new(7,"edit",plan with { Status=Plan.Done })); return true; }
            catch(HttpRequestException e) when(e.StatusCode==Conflict) { return false; }
        }
        Assert.Single(await Task.WhenAll(Race(manager),Race(admin)), x=>x);
        await accounts.Update(id,new(8,"paid"));
        await Reject(Forbidden,()=>accounts.Update(id,new(9,"paid")));
        await Reject(Conflict,()=>admin.Update(id,new(9,"edit",plan with {Fee=200})));
        var today=DateOnly.FromDateTime(DateTime.Today);
        await Reject(Forbidden,()=>admin.HealthReport());
        await Reject(Forbidden,()=>accounts.Activity(today,today));
        await Reject(BadRequest,()=>manager.Report(new("Upload","secret file name")));
        await designer.Report(new("Upload","Projects"));
        await designer.Report(new("Upload","Projects"));
        await designer.Report(new("Sync","Projects"));
        await manager.Report(new("English success","Brief summary",4010));
        await manager.Report(new("Arabic","Brief summary",5200));
        var health=(await dev.HealthReport())!;
        Assert.Null(health.LastBackup);
        Assert.Contains(health.Issues,i=>i.Category=="Sync" && i.Actor=="designer");
        Assert.Equal(new AiSummary(2,1,4010,null),health.Ai);
        var upload=health.Issues.Single(i=>i.Category=="Upload");
        Assert.Equal(2,upload.Count);
        var resolve=new IssueChange(upload.Id,"Resolved",upload.Revision);
        await Reject(Forbidden,()=>manager.ChangeIssue(resolve));
        await dev.ChangeIssue(resolve);
        await Reject(Conflict,()=>dev.ChangeIssue(resolve));
        var records=(await dev.Activity(today.AddDays(-1),today))!;
        Assert.Contains(records,x=>x.Kind=="Security");
        Assert.Contains(records,x=>x.Actor=="admin" && x.Kind=="Projects" && x.Device!="Unknown" &&
            x.Changes.Any(c=>c[0]=="Designer" && c[1]=="—" && c[2]=="designer"));
        Assert.Contains(records,x=>x.Issue==upload.Id && x.Result=="Failed");
        Assert.NotNull(health.Latest);
        Assert.NotEmpty(health.History);
        await Reject(BadRequest,()=>dev.Activity(today.AddYears(-2),today));
        await manager.Logout();
        await Reject(Unauthorized,()=>manager.List());
        await app.StopAsync();
        await using var restarted = await Central.Start(db,pw,created:keys.Add);
        port = new Uri(restarted.Urls.Single()).Port;
        using var again=await Open("developer");
        Assert.Contains((await again.HealthReport())!.Issues,x=>x.Id==upload.Id && x.State=="Resolved");
        var panel=(await again.Panel())!;
        Assert.Contains(panel.Devices,d=>d.Mode=="Blocked");
        Assert.Equal(Rights.None,panel.Members.Single(m=>m.Name=="tester").Rights);
        Assert.Contains(panel.Events,e=>e.Contains("Password reset"));
        Assert.DoesNotContain(panel.Events,e=>e.Contains(keys["tester"]));
        using var fresh = await Open("admin");
        var saved = Assert.Single((await fresh.List())!);
        Assert.True(saved.Paid);
        Assert.Equal("Approved",saved.Review);
        Assert.Equal(Enumerable.Range(1,9),saved.History.Select(e=>e.Version));
        Assert.Equal("accounts",saved.History.Last().Actor);
        Assert.Equal(new byte[]{7},await fresh.File(id,6));
        using var original = await Open("designer");
        using var replacement = await Open("designer2");
        using var reviewer = await Open("creative");
        var second = await fresh.Create(plan, brief);
        await original.Update(second.Id,new(1,"submit",File:new("original.png",[9])));
        await fresh.Update(second.Id,new(2,"revise",File:new("changed.pdf",[10])));
        await Reject(NotFound,()=>reviewer.Update(second.Id,new(2,"approve")));
        await Reject(Forbidden,()=>fresh.Update(second.Id,new(3,"approve")));
        await fresh.Update(second.Id,new(3,"edit",plan with { Designer="designer2",Status=Plan.Variation }));
        await Reject(NotFound,()=>original.File(second.Id,3));
        await Reject(NotFound,()=>original.Update(second.Id,new(4,"submit",File:brief)));
        Assert.Equal(new byte[]{10},await replacement.File(second.Id,3));
        await Reject(BadRequest,()=>replacement.Update(second.Id,new(4,"submit",File:new("../x", [9]))));
        Assert.Equal(5,(await replacement.Update(second.Id,new(4,"submit",File:brief))).Version);
        await reviewer.Update(second.Id,new(5,"approve"));
        var blocked=(await again.Panel())!.Devices.Single(d=>d.Mode=="Blocked");
        await again.SaveDevice(new(blocked.Id,"Studio",null,blocked.Revision,false,true));
        using var secondPc=await Open("accounts",mobileKey);
        var shift=Assert.Single(await replacement.Clock("arrival"));
        Assert.Equal(shift,Assert.Single(await replacement.Clock("arrival")));
        var month=new DateOnly(shift.Day.Year,shift.Day.Month,1);
        Assert.Empty((await secondPc.Attendance(month))!);
        Assert.Contains((await secondPc.AttendanceAll())!,s=>s.Name==shift.Name && s.Day==shift.Day);
        await replacement.Clock("departure");
        Assert.NotNull(Assert.Single((await fresh.Attendance(month))!).Departure);
        var past=shift.Day.AddDays(-3);
        var arrival=past.ToDateTime(new TimeOnly(9,0),DateTimeKind.Utc);
        await using(var seed=restarted.Services.GetRequiredService<Npgsql.NpgsqlDataSource>().CreateCommand(
            "INSERT INTO shifts(member,day,arrival) VALUES('designer2',$1,$2)"))
        {
            seed.Parameters.AddWithValue(past);
            seed.Parameters.AddWithValue(arrival);
            await seed.ExecuteNonQueryAsync();
        }
        var request=new ExitEdit("designer2",past,arrival.AddHours(8),false);
        await replacement.Correct(request);
        await Reject(Forbidden,()=>replacement.Correct(request with {Approve=true}));
        await fresh.Correct(request with {Approve=true,Exit=arrival.AddHours(9)});
        Assert.Equal("admin",(await replacement.Attendance(new(past.Year,past.Month,1)))!.Single(s=>s.Day==past).ApprovedBy);
        await Reject(Conflict,()=>fresh.Publish(second.Id,new(1,"Outdated",null)));
        await fresh.Publish(second.Id,new(3,"New drawing",null));
        await fresh.Publish(second.Id,new(3,"New drawing","رسم جديد"));
        Assert.Equal("رسم جديد",Assert.Single((await replacement.List())!).Analysis!.Arabic);
        Assert.Null((await secondPc.List())!.Single(i=>i.Id==second.Id).Analysis);
        var meeting=new Appointment(Guid.NewGuid(),"Meeting","Review",DateTime.UtcNow.AddDays(1));
        await fresh.Update(second.Id,new(6,"schedule",Event:meeting));
        Assert.Equal(meeting.Id,Assert.Single(Assert.Single((await replacement.List())!).Schedule!).Id);
        await Reject(Forbidden,()=>replacement.Update(second.Id,new(7,"cancel",Event:meeting)));
        await fresh.Update(second.Id,new(7,"notes",Notes:new("Positive","Client note","Designer note")));
        Assert.Equal("Designer note",(await secondPc.ReportRows(month))!.Single(i=>i.Id==second.Id).Notes!.Team);
        await Reject(Forbidden,()=>replacement.ReportRows(month));
        var done=plan with {Status=Plan.Done};
        var a=await fresh.Update(second.Id,new(8,"edit",done));
        var b=await fresh.Create(done with {Title="Hall 2"},brief);
        Line[] group=[new(a.Id,a.Version,a.Plan.Title,a.Plan.Fee!.Value),new(b.Id,b.Version,b.Plan.Title,b.Plan.Fee!.Value)];
        await Reject(Forbidden,()=>fresh.Issue(group));
        await Reject(Conflict,()=>secondPc.Issue([group[0] with {Amount=0}]));
        async Task<bool> IssueOnce()
        {
            try {await secondPc.Issue(group);return true;}
            catch(HttpRequestException e) when(e.StatusCode==Conflict){return false;}
        }
        Assert.Single(await Task.WhenAll(IssueOnce(),IssueOnce()),ok=>ok);
        var invoice=Assert.Single((await secondPc.Bills())!);
        Assert.Equal(2,invoice.Lines.Length);
        Assert.Equal(2,(await fresh.List())!.Count(x=>x.Invoice==invoice.Number));
        await Reject(Conflict,()=>fresh.Update(a.Id,new(a.Version,"edit",done with {Fee=1})));
        await Reject(Conflict,()=>secondPc.Issue(group));
        using var studio=await Open("designer",mobileKey);
        var todayShift=Assert.Single(await studio.Clock("arrival"));
        var dayKey=$"day:{todayShift.Day:yyyyMMdd}:person-designer";
        var data=System.Text.Json.JsonSerializer.Serialize(new{Person="person-designer",Day=todayShift.Day,Reviews=Array.Empty<int>(),
            Record=new{Person="person-designer",Day=todayShift.Day},Images=new{}});
        await Reject(Forbidden,()=>replacement.Push([new(dayKey,0,data)]));
        await studio.Push([new(dayKey,0,data)]);
        Assert.Contains((await fresh.Pull(-1))!.Rows,r=>r.Key==dayKey);
        Assert.DoesNotContain((await secondPc.Pull(-1))!.Rows,r=>r.Key==dayKey);
        await restarted.StopAsync();
    }
}
