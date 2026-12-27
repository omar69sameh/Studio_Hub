using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Briefcase.Central;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

[Collection("Header")]
public class CentralWindowTests
{
    static async Task NativeWalkthrough(Dictionary<string,string> keys,string key)
    {
        using var client=new Workspace(5187,key);
        var session=await client.SignIn(new("manager",keys["manager"]));
        using var store=DemoStore.EmptyNetworkStore();
        var manager=store.Attach(client,session,(await client.Pull(-1))!,await DemoStore.ReadShifts(client));
        store.BeginSession(manager);
        using var admin=new Workspace(5187,key);
        var adminSession=await admin.SignIn(new("admin",keys["admin"]));
        using var peer=DemoStore.EmptyNetworkStore();
        var actor=peer.Attach(admin,adminSession,(await admin.Pull(-1))!,await DemoStore.ReadShifts(admin));
        peer.BeginSession(actor);
        var item=store.Create("Shared gallery","BigBuzz","Egypt",false,"Project text","",
            [new BriefAttachment("test.txt",[1,2,3])],null,null,actorId:manager.PersonId);
        await peer.Poll(()=>true);
        Assert.Empty(peer.Projects);
        await peer.Poll();
        Assert.Equal(item.Title,peer.Projects.Single().Title);
        Assert.Equal(new byte[]{1,2,3},peer.Projects.Single().Attachments.Single().Content);
        store.Assign(item.Id,"designer",[],DemoStore.CairoToday().AddDays(5),actorId:manager.PersonId);
        Assert.Throws<System.IO.IOException>(()=>peer.Assign(item.Id,"designer",[],DemoStore.CairoToday().AddDays(6),actorId:actor.PersonId));
        await peer.Poll();
        Assert.Equal("designer",peer.Projects.Single().Lead);
        peer.ConfirmFee(item.Id,actor,new(780,"EGP"));
        var checkpoint=peer.SaveCheckpoint(item.Id,null,"First pass","designer",DemoStore.CairoToday().AddDays(1),"Image");
        using var dc=new Workspace(5187,key);
        var ds=await dc.SignIn(new("designer",keys["designer"]));
        using var design=DemoStore.EmptyNetworkStore();
        var designer=design.Attach(dc,ds,(await dc.Pull(-1))!,await DemoStore.ReadShifts(dc));
        design.BeginSession(designer);
        Assert.Null(design.Projects.Single().Fee);
        var leave=design.RequestLeave(designer,DemoStore.CairoToday().AddDays(7),DemoStore.CairoToday().AddDays(7),"",null);
        await peer.Poll();
        Assert.Contains(peer.LeaveRequestsFor(actor),l=>l.Request.Id==leave.Id);
        peer.DecideLeave(actor,leave.Id,true,"Approved");
        await design.Poll();
        Assert.Contains(design.NotificationsFor(designer),n=>n.LeaveRequestId==leave.Id);
        Assert.Contains(design.NotificationsFor(designer),n=>n.ProjectId==item.Id);
        var download=System.IO.Directory.CreateTempSubdirectory("Briefcase-assignment-");
        try
        {
            Assert.Equal(1,design.DownloadAssignments(designer,download.FullName));
            Assert.Equal(0,design.DownloadAssignments(designer,download.FullName));
            var folder=DemoStore.DesktopProjectPath(download.FullName,design.Projects.Single());
            Assert.Equal(7,System.IO.Directory.GetDirectories(System.IO.Path.Combine(folder,"final submission")).Length);
            Assert.Equal(new byte[]{1,2,3},System.IO.File.ReadAllBytes(System.IO.Path.Combine(folder,"Brief","test.txt")));
        }
        finally{download.Delete(true);}
        var path=System.IO.Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(path,"Fictional checkpoint");
            var submitted=design.SubmitCheckup(item.Id,"designer","Review",[new CheckupSource(path,false)],null,checkpoint.Id);
            await peer.Poll();
            Assert.Equal(System.IO.File.ReadAllBytes(design.PackagePath(submitted.PackageId)),System.IO.File.ReadAllBytes(peer.PackagePath(submitted.PackageId)));
            peer.DecideCheckup(item.Id,submitted.Version,ReviewDecision.Approved,"Looks good");
            await design.Poll();
            Assert.Equal(ReviewDecision.Approved,design.Projects.Single().Checkups!.Single().Decision);
        }
        finally{System.IO.File.Delete(path);}
        // Simulate a lost connection after one acknowledged chunk, then use the real final submission.
        var large=new byte[FileSpec.Chunk*7+33];
        new Random(20).NextBytes(large);
        string digest=Convert.ToHexString(SHA256.HashData(large));
        using var raw=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri("http://127.0.0.1:5187/")};
        raw.DefaultRequestHeaders.Add("X-Device-Key",key);
        raw.DefaultRequestHeaders.Authorization=new("Bearer",ds.Token);
        var spec=new FileSpec(item.Id,digest,large.Length);
        async Task<FileTicket> Begin(FileSpec input)
        {
            using var start=await raw.PostAsJsonAsync("desktop/files",input);
            start.EnsureSuccessStatusCode();
            return (await start.Content.ReadFromJsonAsync<FileTicket>())!;
        }
        var ticket=await Begin(spec);
        string uri="desktop/files/"+ticket.Id;
        var first=large[..FileSpec.Chunk];
        string hash=Convert.ToHexString(SHA256.HashData(first));
        async Task<System.Net.HttpStatusCode> Part(string path,string checksum)
        {
            using var sent=await raw.PutAsync($"{path}?offset=0&hash={checksum}",new ByteArrayContent(first));
            return sent.StatusCode;
        }
        Assert.Equal(System.Net.HttpStatusCode.BadRequest,await Part(uri,digest));
        Assert.Equal(0,(await Begin(spec)).Offset);
        Assert.Equal(System.Net.HttpStatusCode.OK,await Part(uri,hash));
        Assert.Equal(System.Net.HttpStatusCode.Conflict,await Part(uri,hash));
        Assert.Equal(first.Length,(await Begin(spec)).Offset);
        var bad=await Begin(spec with {Digest=new string('0',64),Size=first.Length});
        Assert.Equal(System.Net.HttpStatusCode.OK,await Part("desktop/files/"+bad.Id,hash));
        using var rejected=await raw.PostAsync("desktop/files/"+bad.Id+"/finish",null);
        Assert.Equal(System.Net.HttpStatusCode.UnprocessableEntity,rejected.StatusCode);
        using var hidden=await raw.GetAsync(uri);
        Assert.Equal(System.Net.HttpStatusCode.NotFound,hidden.StatusCode);
        var progress=new List<string>();
        dc.TransferProgress+=progress.Add;
        design.SubmitFinal(item.Id,"designer",[new("result.max",large)]);
        dc.TransferProgress-=progress.Add;
        Assert.Contains(progress,m=>m.StartsWith("Uploading · 14%"));
        Assert.True((await Begin(spec)).Ready);
        var copy=System.IO.Directory.CreateTempSubdirectory("Briefcase-transfer-");
        try
        {
            string dest=System.IO.Path.Combine(copy.FullName,"result.max");
            var stored=new StoredFile(ticket.Id,digest,large.Length);
            System.IO.File.WriteAllBytes(dest+".part",first);
            Assert.True(await admin.Download(ticket.Id,dest,stored));
            Assert.Equal(digest,Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(dest))));
            System.IO.File.WriteAllBytes(dest+".part",[1,2,3]);
            await Assert.ThrowsAsync<System.IO.IOException>(()=>admin.Download(ticket.Id,dest,stored));
            Assert.Equal(digest,Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(dest))));
        }
        finally{copy.Delete(true);}
        await peer.Poll();
        Assert.Equal(digest,peer.Projects.Single().FinalSubmissions!.Single().Files.Single().Reference!.Digest);
        Assert.True((await admin.Pull(-1))!.Rows.Single(r=>r.Key=="project:"+item.Id).Data.Length<100000);
        peer.DecideFinal(item.Id,1,ReviewDecision.ChangesRequested,"Adjust the entrance");
        await design.Poll();
        Assert.Equal(ReviewDecision.ChangesRequested,design.Projects.Single().FinalSubmissions!.Single().Decision);
        design.SubmitFinal(item.Id,"designer",[new("result-v2.txt",[9,10])]);
        await peer.Poll();
        peer.DecideFinal(item.Id,2,ReviewDecision.Approved,"OK");
        using var ac=new Workspace(5187,key);
        var acc=await ac.SignIn(new("accounts",keys["accounts"]));
        using var billing=DemoStore.EmptyNetworkStore();
        var accountant=billing.Attach(ac,acc,(await ac.Pull(-1))!,await DemoStore.ReadShifts(ac));
        billing.BeginSession(accountant);
        Assert.Single(billing.NotificationsFor(accountant),n=>n.Kind==ProjectNoticeKind.FeesReady);
        var denied=await Assert.ThrowsAsync<HttpRequestException>(()=>ac.Download(ticket.Id,copy.FullName,new(ticket.Id,digest,large.Length)));
        Assert.Equal(System.Net.HttpStatusCode.NotFound,denied.StatusCode);
        Assert.DoesNotContain(peer.NotificationsFor(actor),n=>n.Kind==ProjectNoticeKind.FeesReady);
        Assert.DoesNotContain(design.NotificationsFor(designer),n=>n.Kind==ProjectNoticeKind.FeesReady);
        var invoice=billing.IssueMonthlyInvoice(accountant,Assert.Single(billing.MonthlyInvoices(accountant,false)));
        Assert.Equal(780,invoice.Total);
        await peer.Poll();
        Assert.Equal(invoice.Number,peer.Projects.Single().ActiveBatch!.Number);
        var today=DemoStore.CairoToday();
        var invoiceId=billing.Projects.Single().Finance!.Invoices.Single().Id;
        billing.AddPayment(accountant,item.Id,"EGP",FinanceEntryKind.Payment,today,250,"PAY-1","",invoiceId,null);
        await peer.Poll();
        Assert.Single(peer.Projects.Single().Finance!.Payments);
        Assert.Empty(billing.MonthlyInvoices(accountant,false));
        var filter=new MonthlyReportFilter(MonthlyReportKind.Pipeline,new DateOnly(today.Year,today.Month,1),today);
        peer.SaveMonthlyReviews(actor,filter,[new(item.Id,"","Positive","Agency note")]);
        var team=filter with { Kind=MonthlyReportKind.Team };
        var group=peer.BuildMonthlyReport(actor,team).Rows.First(r=>r.ProjectId==item.Id).GroupKey;
        peer.SaveMonthlyReviews(actor,team,[new(item.Id,group,"Positive","Team note")]);
        await billing.Poll();
        Assert.Equal("Agency note",billing.BuildMonthlyReport(accountant,filter).Rows.Single().Values[^1]);
        var teamRow=billing.BuildMonthlyReport(accountant,team).Rows.First(r=>r.GroupKey==group);
        Assert.Equal("Team note",teamRow.Values[^1]);
        Assert.Equal("Positive",teamRow.Values[^2]);
        // Both managers create from the same starting snapshot without an intervening refresh.
        await store.Poll();
        // A file above the preview budget must survive without accessing the byte-array property.
        var sourceFolder=System.IO.Directory.CreateTempSubdirectory("Briefcase-large-intake-");
        Project extra,other;
        try
        {
            var original=System.IO.Path.Combine(sourceFolder.FullName,"scene.d5");
            const long sceneSize=128L*1024*1024+17;
            using(var scene=System.IO.File.Create(original))
            {
                scene.SetLength(sceneSize);
                scene.Position=sceneSize-1;
                scene.WriteByte(53);
            }
            var sceneFile=new BriefAttachment("scene.d5",sceneSize,()=>original);
            var archive=store.StageArchive(sourceFolder.FullName);
            store.PrepareFiles(null,[sceneFile,archive]);
            extra=store.Create("Second intake","Target","Egypt",false,"Confidential brief","",[sceneFile,archive],null,null,actorId:manager.PersonId);
            other=peer.Create("Creative review","Cubes","Egypt",false,"Private","",[],null,null,actorId:actor.PersonId);
            Assert.NotEqual(extra.Id,other.Id);
            await peer.Poll();
            var shared=peer.Projects.Single(p=>p.Id==extra.Id);
            var sceneCopy=shared.Attachments.First();
            Assert.False(sceneCopy.Previewable);
            Assert.Equal(sceneSize,sceneCopy.Length);
            using(var remoteFile=sceneCopy.Open())
            {
                Assert.Equal(sceneFile.Digest(),Convert.ToHexString(SHA256.HashData(remoteFile)));
            }
            using var zipped=new System.IO.Compression.ZipArchive(shared.Attachments.Last().Open());
            Assert.Equal(sceneSize,zipped.GetEntry("scene.d5")!.Length);
        }
        finally{sourceFolder.Delete(true);}

        var reservations=await Task.WhenAll(Enumerable.Range(0,16)
            .Select(n=>(n%2==0 ? client : admin).ReserveProjectNumber()));
        Assert.Equal(16,reservations.Distinct().Count());
        store.SaveBriefSummary(extra.Id,"New English brief",null);
        store.Assign(extra.Id,"designer",[],today.AddDays(8),actorId:manager.PersonId);
        await design.Poll();
        Assert.Equal("New English brief",design.Projects.Single(p=>p.Id==extra.Id).BriefSummary);
        store.SavePreparedArabic(extra.Id,"New English brief",new(ArabicPreparation.Key("New English brief"),"ملخص المشروع"),null);
        await design.Poll();
        Assert.Equal("ملخص المشروع",design.Projects.Single(p=>p.Id==extra.Id).ArabicBrief?.Text);
        var card=store.StudioAgenda(today,viewer:manager).Single(i=>i.ProjectId==extra.Id && i.Activity=="Deadline");
        store.SetBoardLane(manager,card,DemoStore.HoldLane);
        await design.Poll();
        Assert.Equal(DemoStore.HoldLane,design.Projects.Single(p=>p.Id==extra.Id).AgendaStage);
        store.SetBoardLane(manager,card,DemoStore.VariationsLane,terms:new(500,"EGP"));
        await design.Poll();
        Assert.Equal(DemoStore.VariationsLane,design.Projects.Single(p=>p.Id==extra.Id).AgendaStage);
        Assert.Null(design.Projects.Single(p=>p.Id==extra.Id).Approval);
        store.SetProjectDeleted(extra.Id,true);
        await design.Poll();
        Assert.DoesNotContain(design.Projects,p=>p.Id==extra.Id);
        store.SetProjectDeleted(extra.Id,false);
        await design.Poll();
        Assert.Contains(design.Projects,p=>p.Id==extra.Id);
        using var cc=new Workspace(5187,key);
        var cs=await cc.SignIn(new("creative",keys["creative"]));
        using var studio=DemoStore.EmptyNetworkStore();
        var creative=studio.Attach(cc,cs,(await cc.Pull(-1))!,await DemoStore.ReadShifts(cc));
        studio.BeginSession(creative);
        peer.SaveCreativeRouting(other.Id,ProductionRoute.CreativeFirst,creative.PersonId,[],today.AddDays(5),[],actor);
        await studio.Poll();
        Assert.True(DemoStore.CanOpenCreative(studio.Projects.Single(p=>p.Id==other.Id),creative));
        var file=System.IO.Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(file,"Fictional concept");
            var direction=studio.SubmitCreativeDirection(other.Id,creative,"Concept A","Start with the arch",[new(file,false)]);
            await peer.Poll();
            Assert.Equal(System.IO.File.ReadAllBytes(studio.PackagePath(direction.Id)),System.IO.File.ReadAllBytes(peer.PackagePath(direction.Id)));
            peer.DecideCreativeDirection(other.Id,1,actor,ReviewDecision.Approved,"Approved");
            await studio.Poll();
            Assert.Equal(ReviewDecision.Approved,studio.Projects.Single(p=>p.Id==other.Id).CreativeDirections!.Single().Decision);
        }
        finally{System.IO.File.Delete(file);}
        var invite=peer.SaveMeeting(actor,other.Id,new(Guid.NewGuid(),"Layout","Studio",actor.PersonId,
            [designer.PersonId],today.AddDays(2),new TimeOnly(11,0),30,"Studio","","Discuss"),true);
        peer.SaveMeetingMinutes(actor,other.Id,invite.Id,"","Sketch agreed",true);
        peer.AddMeetingAction(actor,other.Id,invite.Id,"Prepare sketch",designer.PersonId,today.AddDays(3));
        await design.Poll();
        var meeting=design.MeetingsFor(designer).Single().Meeting;
        var invitation=design.NotificationsFor(designer).First(n=>n.MeetingId==meeting.Id);
        design.MarkNotificationRead(designer,invitation);
        Assert.Empty(design.Projects.Single(p=>p.Id==other.Id).Brief);
        design.CompleteMeetingAction(designer,other.Id,invite.Id,meeting.Actions!.Single().Id);
        await peer.Poll();
        Assert.True(peer.MeetingsFor(actor).Single().Meeting.Actions!.Single().Done);
        Assert.Equal("Private",peer.Projects.Single(p=>p.Id==other.Id).Brief);
        peer.CancelMeeting(actor,other.Id,invite.Id);
        await design.Poll();
        Assert.True(design.MeetingsFor(designer).Single().Meeting.Cancelled);
        await dc.Clock("arrival");
        await design.Poll();
        design.RecordDeparture(designer);
        await peer.Poll();
        Assert.Contains(peer.Attendance,r=>r.PersonId==designer.PersonId && r.DepartureAt!=null);
        peer.Create("Active task","BigBuzz","Egypt",false,"Example","",[],null,null,actorId:actor.PersonId);
        using var dev=new Workspace(5187,key);
        await dev.SignIn(new("developer",keys["developer"]));
        var second=(await dev.Panel())!.Members.Single(m=>m.Name=="designer2");
        await dev.SaveMember(second with {Suspended=true});
        await peer.Poll();
        Assert.False(peer.IsActiveDesigner("designer2"));
        Environment.SetEnvironmentVariable("BRIEFCASE_NATIVE_TEST","1");
        using var native=new StudioHubAppSession();
        Environment.SetEnvironmentVariable("BRIEFCASE_NATIVE_TEST",null);
        native.SignIn("manager",keys["manager"]);
        var window=Retry.WhileNull(()=>native.App.GetAllTopLevelWindows(native.Automation).FirstOrDefault(w=>w.Title=="Briefcase"),TimeSpan.FromSeconds(16)).Result!;
        Assert.NotNull(window);
        Assert.NotNull(Retry.WhileNull(()=>window.FindFirstDescendant(c=>c.ByName("Active task")),TimeSpan.FromSeconds(10)).Result);
        peer.Create("Remote addition","BigBuzz","Egypt",false,"More work","",[],null,null,actorId:actor.PersonId);
        Assert.NotNull(Retry.WhileNull(()=>window.FindFirstDescendant(c=>c.ByName("Remote addition")),TimeSpan.FromSeconds(15)).Result);
    }
    class CentralFactAttribute : FactAttribute
    {
        public CentralFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("BRIEFCASE_SMOKE_SERVER") is null)
                Skip = "Run Start-Central.ps1 -UiTest for an isolated cluster.";
        }
    }

    [CentralFact]
    public async Task DeveloperManagesAccessWhileStaffShareProject()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        start.ArgumentList.Add(Environment.GetEnvironmentVariable("BRIEFCASE_SMOKE_SERVER")!);
        start.ArgumentList.Add("--ui-test");
        using var process = Process.Start(start)!;
        try
        {
            var keys = new Dictionary<string,string>();
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
                Assert.NotNull(line);
                if (line=="Ready") break;
                if (line.StartsWith("Local test login"))
                {
                    var parts = line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                    keys.Add(parts[3],parts[4]);
                }
            }
            Environment.SetEnvironmentVariable("BRIEFCASE_UI_PROFILE",Guid.NewGuid().ToString());
            var key=DeviceIdentity.Load();
            async Task Initialize(string name)
            {
                using var account=new Workspace(5187,key);
                Assert.True((await account.SignIn(new(name,keys[name]))).MustChange);
                var password=Guid.NewGuid().ToString("N");
                await account.ChangePassword(keys[name],password);
                keys[name]=password;
            }
            await Initialize("developer");
            using var owner=new Workspace(5187,key);
            await owner.SignIn(new("developer",keys["developer"]));
            var device=Assert.Single((await owner.Panel())!.Devices);
            await owner.SaveDevice(new(device.Id,"Studio",null,device.Revision));
            foreach (var name in new[]{"manager","admin","creative"}) await Initialize(name);
            using var manager = new Workspace(5187,key);
            await manager.SignIn(new("manager",keys["manager"]));
            var diagnostics=System.IO.Directory.CreateTempSubdirectory("Briefcase-diagnostics-");
            try
            {
                SharedDiagnostics.Record(diagnostics.FullName,new System.IO.IOException("Private client example"),true);
                await SharedDiagnostics.Flush(manager,diagnostics.FullName);
                Assert.False(System.IO.File.Exists(System.IO.Path.Combine(diagnostics.FullName,"pending")));
                using var service=new Workspace(5187,key);
                await service.SignIn(new("developer",keys["developer"]));
                Assert.Contains((await service.HealthReport())!.Issues,x=>x.Area=="Desktop" && x.Category=="Application");
            }
            finally{diagnostics.Delete(true);}
            await manager.Create(new("Demo pavilion","Test",Plan.Work,"designer",new DateOnly(2030,1,1),150,"EGP"),
                new("demo.txt",[65]));
            using var admin = new StudioHubAppSession(central:true);
            using var designer = new StudioHubAppSession(central:true);
            void Check(StudioHubAppSession app,string name,string action)
            {
                var window = app.WaitForWindow("Briefcase · Local shared");
                AutomationElement ByName(string label) => Retry.WhileNull(
                    ()=>window.FindFirstDescendant(c=>c.ByName(label)),TimeSpan.FromSeconds(10)).Result
                    ?? throw new TimeoutException(label);
                window.FindFirstDescendant(c=>c.ByAutomationId("Username")).AsTextBox().Text=name;
                window.FindFirstDescendant(c=>c.ByAutomationId("Secret")).AsTextBox().Text=keys[name];
                ByName("Sign in").AsButton().Invoke();
                if (name is "designer" or "accounts")
                {
                    var submit=ByName("Save and return to sign in").AsButton();
                    var replacement=Guid.NewGuid().ToString("N");
                    window.FindFirstDescendant(c=>c.ByAutomationId("CurrentPassword")).AsTextBox().Text=keys[name];
                    window.FindFirstDescendant(c=>c.ByAutomationId("Replacement")).AsTextBox().Text=replacement;
                    window.FindFirstDescendant(c=>c.ByAutomationId("Repeat")).AsTextBox().Text=replacement;
                    submit.Invoke();
                    keys[name]=replacement;
                    var signIn=ByName("Sign in").AsButton();
                    window.FindFirstDescendant(c=>c.ByAutomationId("Secret")).AsTextBox().Text=replacement;
                    signIn.Invoke();
                }
                ByName("Demo pavilion");
                ByName(action);
                Assert.Equal(name=="admin",window.FindFirstDescendant(c=>c.ByName("Intake"))!=null);
                ByName("Attendance").AsButton().Invoke();
                ByName("Departure");
                ByName("Agenda").AsButton().Invoke();
                ByName("Studio agenda");
                if(name is "admin" or "accounts")
                {
                    ByName("Reports").AsButton().Invoke();
                    ByName("Export Excel");
                }
                if(name=="accounts")
                {
                    ByName("Invoices").AsButton().Invoke();
                    ByName("Issued invoices");
                }
                ByName("Projects").AsButton().Invoke();
                ByName(action);
            }
            using var laptop=new Workspace(5187,new string('B',64),"Personal laptop");
            var pending=await Assert.ThrowsAsync<System.Net.Http.HttpRequestException>(()=>
                laptop.SignIn(new("accounts",keys["accounts"])));
            Assert.Equal(System.Net.HttpStatusCode.Forbidden,pending.StatusCode);
            Environment.SetEnvironmentVariable("BRIEFCASE_NATIVE_TEST","1");
            using var developer=new StudioHubAppSession(useStudioAccounts:true);
            Environment.SetEnvironmentVariable("BRIEFCASE_NATIVE_TEST",null);
            var launcher=developer.WaitForWindow("Briefcase — Sign in");
            Assert.Null(launcher.FindFirstDescendant(c=>c.ByAutomationId("SharedButton")));
            developer.SignIn("developer",keys["developer"]);
            var settings=Retry.WhileNull(()=>developer.App.GetAllTopLevelWindows(developer.Automation)
                .FirstOrDefault(x=>x.Title=="Briefcase"),TimeSpan.FromSeconds(10)).Result!;
            settings.Focus();
            AutomationElement Dashboard(string name) => Retry.WhileNull(
                ()=>settings.FindFirstDescendant(c=>c.ByName(name)),TimeSpan.FromSeconds(15)).Result
                ?? throw new TimeoutException(name+" missing. "+settings.FindFirstDescendant(c=>c.ByAutomationId("Message"))?.Name+" Visible controls: "+string.Join(", ",settings.FindAllDescendants(c=>c.ByControlType(FlaUI.Core.Definitions.ControlType.Button)).Select(x=>x.Name).TakeLast(10)));
            settings.Focus();
            Dashboard("Studio overview");
            var cards=settings.FindAllDescendants(c=>c.ByControlType(FlaUI.Core.Definitions.ControlType.Button));
            Assert.Contains(cards,c=>c.Name.StartsWith("Published release Not reported"));
            Assert.Contains(cards,c=>c.Name.StartsWith("Project storage ") && c.Name.Contains("free"));
            cards.Single(c=>c.Name.StartsWith("Open issues ") && c.Name.Contains("sync")).AsButton().Invoke();
            Dashboard("AI health");
            Dashboard("Overview").AsButton().Invoke();
            Dashboard("Studio overview");
            Dashboard("Review").AsButton().Invoke();
            Dashboard("Approve device").AsButton().Invoke();
            Dashboard("Confirm").AsButton().Invoke();
            Dashboard("Changes saved");
            Assert.True((await laptop.SignIn(new("accounts",keys["accounts"]))).MustChange);
            Dashboard("Activity").AsButton().Invoke();
            Dashboard("Export to Excel");
            Dashboard("Security").AsButton().Invoke();
            Dashboard("Search activity");
            settings.FindFirstDescendant(c=>c.ByControlType(FlaUI.Core.Definitions.ControlType.Button).And(c.ByName("System"))).AsButton().Invoke();
            Dashboard("Server performance");
            Retry.WhileFalse(() => {
                if(settings.FindFirstDescendant(c=>c.ByName("AI health"))!=null)return true;
                Dashboard("Error center & AI").Click();
                return false;
            },TimeSpan.FromSeconds(6),TimeSpan.FromMilliseconds(600));
            Dashboard("AI health");
            Dashboard("Download diagnostics").AsButton().Invoke();
            Dashboard("Save ZIP");
            Dashboard("Close dialog").AsButton().Invoke();
            Dashboard("People").AsButton().Invoke();
            Dashboard("Team leaders");
            Dashboard("Add account").Click();
            Dashboard("Preview permissions").Click();
            Dashboard("What this account can do");
            var nameField=settings.FindFirstDescendant(c=>c.ByName("Sign-in name")
                .And(c.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))).AsTextBox();
            nameField.Focus();
            nameField.Enter("newstaff");
            Assert.True(Retry.WhileFalse(()=>nameField.Text=="newstaff",TimeSpan.FromSeconds(4)).Result);
            Dashboard("Create account").AsButton().Invoke();
            Dashboard("Temporary password");
            Dashboard("Close dialog").Click();
            await owner.SignIn(new("developer",keys["developer"]));
            Assert.Contains((await owner.Panel())!.Members,m=>m.Name=="newstaff" && m.Role=="Designer");
            Dashboard("Devices").AsButton().Invoke();
            Dashboard("Access rules").AsButton().Invoke();
            Dashboard("Device access");
            Dashboard("Close dialog").AsButton().Invoke();
            Check(admin,"admin","Save changes");
            Check(designer,"designer","Submit file");
            using var accounting=new StudioHubAppSession(central:true);
            Check(accounting,"accounts","Invoices");
            await NativeWalkthrough(keys,key);
            var account=(await owner.Panel())!.Members.Single(m=>m.Name=="designer");
            await owner.SaveMember(account with { Suspended=true });
            var locked=designer.WaitForWindow("Briefcase · Local shared");
            Assert.NotNull(Retry.WhileNull(()=>locked.FindFirstDescendant(c=>c.ByName("Sign in")),TimeSpan.FromSeconds(24)).Result);
        }
        finally
        {
            Environment.SetEnvironmentVariable("BRIEFCASE_UI_PROFILE",null);
            Environment.SetEnvironmentVariable("BRIEFCASE_NATIVE_TEST",null);
            process.StandardInput.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }
    }
}
