using System.IO;
using System.Text.Json;
using Xunit;

namespace StudioHub.Tests;

public class ProgressTests : TemporaryStoreTest
{
    [Theory]
    [InlineData("final submission/renders(images)/test.exr",true)]
    [InlineData("final submission/videos/clip.mp4",true)]
    [InlineData("References/test.exr",false)]
    [InlineData("final submission/data/input.png",false)]
    public void OnlyDesignatedRenderAndVideoFoldersCount(string path, bool expected) =>
        Assert.Equal(expected,ProgressSession.IsRenderOutput(path));

    [Fact]
    public void OnlyEnrolledAndClockedInDesignerCanWriteAndManagerCanRead()
    {
        var dev = new DemoAccount("dev@example.com","Dev",DemoRole.Developer,DemoAccount.DeveloperId);
        var designer=TestAccounts.Find("designer@studiohub.example");
        var manager=TestAccounts.Find("admin@studiohub.example");
        var rashidi = manager with { PersonId="person-rashidi", Name="Rashidi", Email="rashidi@example.com" };
        var peer=TestAccounts.Find("nour@studiohub.example");
        File.WriteAllText(storePath+".accounts.json",JsonSerializer.Serialize(new TeamAccess(
            new[]{dev,designer,manager,peer,rashidi}.Select(a=>DemoStore.CreateCredential(a,"sample123456")).ToArray(),[])));
        using var store=new DemoStore(storePath);
        var date=DateOnly.FromDateTime(DateTime.Today);
        var id=store.Create("Studio demo","Agency","Egypt",false,"Brief","",[],null,null).Id;
        store.Assign(id,designer.Name,[],date.AddDays(1));
        store.BeginSession(designer);
        store.AutoArrive(designer);
        Assert.False(store.CanTrack(designer,date));
        Assert.Throws<ArgumentException>(()=>store.ConfigureProgress(designer,true,5,30,StudioPolicy.Defaults,false));
        store.EndSession();
        store.BeginSession(dev);
        store.ConfigureProgress(dev,true,5,30,StudioPolicy.Defaults,false);
        Assert.Empty(store.ProgressPeople(dev));
        var second=Path.Combine(tempDir,"different.json");
        File.Copy(storePath+".progress.device",second+".progress.device");
        using(var other=TestAccounts.Open(second)) Assert.Null(other.LocalPolicy());
        store.EndSession();
        store.BeginSession(designer);
        Assert.True(store.CanTrack(designer,date));
        var work=store.ReadProgress(designer,designer.PersonId,date);
        work.Activity.Add(new(DateTimeOffset.Now,15,"Photoshop","Design interaction",null));
        store.SaveProgress(designer,work);
        Assert.DoesNotContain("Photoshop",File.ReadAllText(Directory.GetFiles(storePath+".progress").Single()));
        Assert.Throws<ArgumentException>(()=>store.ReadProgress(designer,peer.PersonId,date));
        var imageId=Guid.NewGuid();
        work.Shots.Add(new(DateTimeOffset.Now,id,false,"Fictional",imageId));
        store.SaveProgress(designer,work,[1,2,3]);
        Assert.Equal(new byte[]{1,2,3},store.ReadProgressImage(designer,designer.PersonId,date,imageId));
        Assert.Throws<ArgumentException>(()=>store.ReadProgressImage(designer,peer.PersonId,date,imageId));
        var old=Path.Combine(storePath+".progress","20000101-30-old.work");
        File.WriteAllText(old,"expired");
        store.PruneProgress();
        Assert.False(File.Exists(old));
        Assert.True(store.NeedsDailyPair(designer,work));
        Assert.Throws<ArgumentException>(() => store.RecordDeparture(designer));
        Assert.Null(store.TodayAttendanceFor(designer)!.DepartureAt);
        var endId = Guid.NewGuid();
        work.Shots.Add(new(DateTimeOffset.Now,id,true,"End",endId));
        store.SaveProgress(designer,work,[4,5,6]);
        Assert.False(store.NeedsDailyPair(designer,work));
        Assert.Throws<ArgumentException>(() => store.ReviewProgress(designer,designer.PersonId,date,id,imageId,endId));
        store.RecordDeparture(designer,DateTimeOffset.Now.AddMinutes(1));
        Assert.False(store.CanTrack(designer,date));
        Assert.Throws<ArgumentException>(()=>store.SaveProgress(designer,work));
        store.EndSession();
        store.BeginSession(manager);
        Assert.Single(store.ReadProgress(manager,designer.PersonId,date).Activity);
        store.EndSession();
        store.BeginSession(dev);
        store.ConfigureProgress(dev,false,0,0,[],false);
        Assert.Null(store.LocalPolicy());
        store.EndSession();
        store.BeginSession(manager);
        Assert.True(store.CanViewProgress(manager));
        Assert.Single(store.ReadProgress(manager,designer.PersonId,date).Activity);
        Assert.Equal(new byte[]{1,2,3},store.ReadProgressImage(manager,designer.PersonId,date,imageId));
        Assert.Empty(store.ReadProgress(manager,designer.PersonId,date.AddDays(-1)).Activity);
        Assert.True(store.CanReviewProgress(manager));
        Assert.Throws<ArgumentException>(() => store.ReviewProgress(manager,designer.PersonId,date,id,imageId,Guid.NewGuid()));
        store.EndSession();
        store.BeginSession(rashidi);
        store.ReviewProgress(rashidi,designer.PersonId,date,id,imageId,endId);
        store.EndSession();
        store.BeginSession(manager);
        var reviewed = store.ReadProgress(manager,designer.PersonId,date);
        Assert.Equal(rashidi.PersonId, reviewed.Pair(id).Review?.Reviewer);
        Assert.Throws<ArgumentException>(() => store.ReviewProgress(manager,designer.PersonId,date,id,imageId,endId));
        reviewed.Shots.Add(new(DateTimeOffset.Now,id,true,"Replacement",Guid.NewGuid()));
        Assert.Null(reviewed.Pair(id).Review);
        reviewed.Shots.Add(new(DateTimeOffset.Now,id,false,"New start",Guid.NewGuid()));
        Assert.Null(reviewed.Pair(id).End);
        store.EndSession();
        store.BeginSession(designer);
        Assert.False(store.CanViewProgress(designer));
        Assert.False(store.CanViewProgress(manager));
        Assert.Throws<ArgumentException>(()=>store.SaveProgress(designer,work));
    }

    [Fact]
    public void ProgressPeriodRespectsLeadershipAndExpiresWithSession()
    {
        var dev = new DemoAccount("dev@example.com","Dev",DemoRole.Developer,DemoAccount.DeveloperId);
        var leader = new DemoAccount("lead@example.com","Lead",DemoRole.Designer,"lead");
        var designer = new DemoAccount("member@example.com","Member",DemoRole.Designer,"member");
        var peer = new DemoAccount("other@example.com","Other",DemoRole.Designer,"other");
        File.WriteAllText(storePath+".accounts.json",JsonSerializer.Serialize(new TeamAccess(
            new[]{dev,leader,designer,peer}.Select(a=>DemoStore.CreateCredential(a,"sample123456")).ToArray(),[])));
        using var store = new DemoStore(storePath);
        var date = new DateOnly(2028,2,15);
        store.BeginSession(dev);
        store.SetTeamLeader(dev,leader.PersonId,[designer.PersonId]);
        store.ConfigureProgress(dev,true,5,30,StudioPolicy.Defaults,false);
        Assert.Empty(store.ReadProgressPeriod(dev,date,true));
        store.EndSession();
        store.BeginSession(leader);
        var month = store.ReadProgressPeriod(leader,date,true);
        Assert.Equal(2,month.Count);
        Assert.Equal(29,month[leader].Length);
        Assert.Equal(new DateOnly(2028,2,29),month[designer][^1].Day);
        Assert.DoesNotContain(peer,month.Keys);
        store.EndSession();
        Assert.Empty(store.ReadProgressPeriod(leader,date,true));
        store.BeginSession(designer);
        var day = store.ReadProgressPeriod(designer,date,false);
        Assert.Equal(designer,Assert.Single(day).Key);
        Assert.Equal(date,Assert.Single(day[designer]).Day);
    }

    [Fact]
    public void SamplesAreClassifiedWithoutSavingUnlistedApps()
    {
        var policy=new StudioPolicy("example",5,30,StudioPolicy.Defaults,false);
        Assert.Equal(("Photoshop","Design interaction"),ProgressSession.Classify(policy,"photoshop",123,false,null));
        Assert.Equal(("Other","Idle"),ProgressSession.Classify(policy,"unlisted",300000,false,null));
        Assert.Equal(("—","Away"),ProgressSession.Classify(policy,"photoshop",1,true,null));
        Assert.Equal(("—","Rendering (reported)"),ProgressSession.Classify(policy,"photoshop",1,false,"Rendering (reported)"));
        Assert.Equal(("—","Unclassified"),ProgressSession.Classify(policy,null,null,false,null));
    }
}
