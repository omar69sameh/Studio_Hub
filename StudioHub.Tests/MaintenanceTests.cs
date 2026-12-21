using System.IO;
using System.Text.Json;
using Xunit;

namespace StudioHub.Tests;

public class MaintenanceTests : TemporaryStoreTest
{
    [Fact]
    public void ProjectDeletionRequiresAdminAndPreservesAssignmentAndIdAcrossRestart()
    {
        var admin = TestAccounts.Find("admin@studiohub.example");
        var designer = TestAccounts.Find("designer@studiohub.example");
        string id;
        using (var store = TestAccounts.Open(storePath))
        {
            id = store.Create("Fern", "BigBuzz", "Egypt", false, "Stand", "", [], null, null,
                assignment: new("Mariam", DemoStore.CairoToday().AddDays(2), null)).Id;
            Assert.Throws<ArgumentException>(() => store.SetProjectDeleted(id, true));
            store.BeginSession(designer);
            Assert.Throws<ArgumentException>(() => store.SetProjectDeleted(id, true));
            store.EndSession();
            store.BeginSession(admin);
            store.SetProjectDeleted(id, true);
            Assert.DoesNotContain(store.Projects, p => p.Id == id);
            Assert.NotEqual(id, store.Create("Other", "BigBuzz", "Egypt", false, "New", "", [], null, null).Id);
        }
        using (var reopened = TestAccounts.Open(storePath))
        {
            reopened.BeginSession(designer);
            Assert.Empty(reopened.DeletedProjects());
            Assert.Throws<ArgumentException>(() => reopened.SetProjectDeleted(id, false));
            reopened.EndSession();
            reopened.BeginSession(admin);
            Assert.Equal(id, Assert.Single(reopened.DeletedProjects()).Id);
            reopened.SetProjectDeleted(id, false);
            Assert.Empty(reopened.DeletedProjects());
        }
        using var restored = TestAccounts.Open(storePath);
        var project = Assert.Single(restored.Projects, p => p.Id == id);
        Assert.Equal("Mariam", project.Lead);
        Assert.Single(project.DesignAssignmentHistory!);
        Assert.Null(project.DeletedAt);
    }

    [Fact]
    public void SupportAndRecoveryAreLocalAndDeveloperOnly()
    {
        var dev = new DemoAccount("dev@example.com","Developer",DemoRole.Developer,DemoAccount.DeveloperId);
        var staff = new DemoAccount("staff@example.com","Staff",DemoRole.Admin,"staff");
        File.WriteAllText(storePath+".accounts.json",JsonSerializer.Serialize(new TeamAccess(
            [DemoStore.CreateCredential(dev,"private1234"),DemoStore.CreateCredential(staff,"test password")],[])));
        var id = Guid.NewGuid();
        using(var seed = new DemoStore(storePath))
        {
            var p = seed.Create("Study","Agency","Egypt",false,"Brief","",[],null,null);
            File.WriteAllText(storePath,JsonSerializer.Serialize(new[]{p with {Checkups=[
                new ProjectCheckup(1,"Tester",DemoStore.CairoToday(),"",id,"source.zip") ]}}));
        }
        using var store = new DemoStore(storePath);
        Assert.Throws<ArgumentException>(()=>store.SubmitProblem(staff,"Home","Example",null));
        store.BeginSession(staff);
        var report=store.SubmitProblem(staff,"Home","Example",[1,2]);
        Assert.Throws<ArgumentException>(()=>store.Tickets(staff));
        Assert.Throws<ArgumentException>(()=>store.TicketImage(staff,report.Id));
        Assert.Throws<ArgumentException>(()=>store.SetTicketStatus(staff,report.Id,"Resolved"));
        store.ReportError("Home",new IOException("private"));
        store.ReportError("Home",new IOException("private"));
        store.EndSession();
        store.BeginSession(dev);
        Assert.Equal(new byte[]{1,2},store.TicketImage(dev,report.Id));
        store.SetTicketStatus(dev,report.Id,"Investigating");
        Assert.Equal("Investigating",Assert.Single(store.Tickets(dev)).Status);
        store.SetTicketStatus(dev,report.Id,"Resolved");
        var group=Assert.Single(store.ErrorGroups(dev));
        Assert.Equal(2,group.Events.Length);
        store.ResolveError(dev,group);
        Assert.True(Assert.Single(store.ErrorGroups(dev)).Resolved);
        store.ReportError("Home",new IOException("private"));
        Assert.False(Assert.Single(store.ErrorGroups(dev)).Resolved);
        var path=store.PackagePath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,"sample");
        var archive=store.LocalBackup(dev,"Manual");
        Assert.True(Assert.Single(store.Checks(dev)).Passed);
        File.Delete(path);
        Assert.Throws<ArgumentException>(()=>store.RestorePackage(staff,archive,id));
        store.RestorePackage(dev,archive,id);
        Assert.Equal("sample",File.ReadAllText(path));
        Assert.Throws<ArgumentException>(()=>store.RestorePackage(dev,archive,id));
        File.WriteAllText(archive,"corrupt");
        Assert.Throws<InvalidDataException>(()=>store.VerifyBackup(dev,archive));
        Assert.False(store.Checks(dev)[0].Passed);
    }

    [Fact]
    public void DeveloperCanSuspendRecoverAndArchiveOnlySamples()
    {
        var dev = new DemoAccount("dev@example.com","Developer",DemoRole.Developer,DemoAccount.DeveloperId);
        var member = new DemoAccount("staff@example.com","Staff",DemoRole.Admin,"staff");
        File.WriteAllText(storePath+".accounts.json", JsonSerializer.Serialize(new TeamAccess(
            [DemoStore.CreateCredential(dev,"private1234"), DemoStore.CreateCredential(member,"test password")],[])));
        using (var store = new DemoStore(storePath))
        {
            Assert.Throws<ArgumentException>(()=>store.SetLoginState(member,"staff",true,false));
            Assert.Throws<ArgumentException>(()=>store.SetLoginState(dev,dev.PersonId,true,false));
            store.SetLoginState(dev,"staff",true,false);
            Assert.Null(store.Authenticate(member.Email,"test password"));
            Assert.Throws<ArgumentException>(()=>store.BeginSession(member));
            store.ResetPassword(dev,"staff","password two");
            Assert.Null(store.Authenticate(member.Email,"password two"));
            store.SetLoginState(dev,"staff",false,true);
            Assert.True(store.NeedsPasswordChange(member));
            store.ChangePassword(member,"password two","changed password");
            Assert.False(store.NeedsPasswordChange(member));
            store.SaveSettings(dev,new(15,true,true,0,"Test studio",5));
            var package=store.PackagePath(Guid.NewGuid());
            Directory.CreateDirectory(Path.GetDirectoryName(package)!);
            File.WriteAllText(package,"test source");
            store.DailyBackup();
            store.DailyBackup();
            var archive=Assert.Single(store.BackupHistory(dev));
            var folder=Directory.CreateDirectory(Path.Combine(tempDir,"copy")).FullName;
            store.RecoverCopy(dev,archive.FullName,folder);
            Assert.Equal("test source",File.ReadAllText(Path.Combine(folder,Path.GetRelativePath(tempDir,package))));
            store.TrackBuild();
            store.TrackBuild();
            Assert.Single(store.RecentBuilds(dev));
            var damaged = Path.Combine(tempDir, "damaged.zip");
            File.Copy(archive.FullName, damaged);
            using (var zip = System.IO.Compression.ZipFile.Open(damaged, System.IO.Compression.ZipArchiveMode.Update))
            {
                using var entry = zip.Entries.Single(x => x.Name == Path.GetFileName(package)).Open();
                entry.WriteByte(0);
            }
            var empty = Directory.CreateDirectory(Path.Combine(tempDir,"empty")).FullName;
            Assert.Throws<InvalidDataException>(() => store.RecoverCopy(dev, damaged, empty));
            Assert.Empty(Directory.GetFiles(empty));
            store.ArchiveDemo(dev,"SH-003",false);
            var real = store.Create("New work","Agency","Egypt",false,"Brief","",[],null,null);
            Assert.NotEqual("SH-003",real.Id);
            Assert.Throws<ArgumentException>(()=>store.ArchiveDemo(dev,real.Id,false));
            store.ReportError("Storage", new IOException("private message"));
            Assert.DoesNotContain("private message", Assert.Single(store.Diagnostics(dev)));
        }
        using var reopened = new DemoStore(storePath);
        Assert.Single(reopened.DemoRecords(dev,true));
        reopened.ArchiveDemo(dev,"SH-003",true);
        Assert.Empty(reopened.DemoRecords(dev,true));
        Assert.Equal(4,reopened.Projects.Count);
    }
}
