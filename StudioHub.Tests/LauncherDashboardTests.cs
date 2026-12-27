using System.IO;
using System.Text.Json;
using Xunit;

namespace StudioHub.Tests;

public class LauncherDashboardTests : TemporaryStoreTest
{
    [Theory]
    [InlineData("http://192.168.0.4/")]
    [InlineData("https://user@studio.example/")]
    [InlineData("https://studio.example/?account=staff")]
    [InlineData("https://studio.example/other/")]
    public void RejectsUnsafeSharedEndpoints(string address)
    {
        Assert.Throws<ArgumentException>(()=>new Briefcase.Central.Workspace(new Uri(address),new string('A',64)));
    }

    [Fact]
    public void DeveloperReadsRealActivityAndMetricsWithoutModifyingAccounts()
    {
        var dev=new DemoAccount("dev@example.com","Dev",DemoRole.Developer,DemoAccount.DeveloperId);
        var staff=new DemoAccount("staff@example.com","Staff",DemoRole.Admin,"staff");
        string path=storePath+".accounts.json";
        File.WriteAllText(path,JsonSerializer.Serialize(new TeamAccess(
            [DemoStore.CreateCredential(dev,"private1234"),DemoStore.CreateCredential(staff,"test password")],[])));
        using var store=new DemoStore(storePath);
        var before=File.ReadAllBytes(path);
        store.BeginSession(staff);
        store.TrackAnalysis(false,true,300);
        store.TrackAnalysis(true,true,450);
        store.TrackAnalysis(true,false,230);
        Assert.Throws<ArgumentException>(()=>store.DashboardMetrics(staff,null,null,false));
        var today=DemoStore.CairoToday();
        Assert.Throws<ArgumentException>(()=>store.DashboardRows(staff,today,today));
        store.EndSession();
        store.BeginSession(dev);
        Assert.Contains(store.DashboardRows(dev,today,today),r=>r.Actor==staff.Name&&r.Device==Environment.MachineName);
        var metrics=store.DashboardMetrics(dev,10,20,true);
        var day=Assert.Single(metrics.Days);
        Assert.Equal(300,day.English);
        Assert.Equal(450,day.Arabic);
        Assert.Equal(1,day.Failed);
        var error=Assert.Single(metrics.Issues);
        Assert.Equal(staff.Name,error.Actor);
        store.ChangeIncident(dev,new(error.Id,"Resolved",error.Revision));
        Assert.Throws<ArgumentException>(()=>store.ChangeIncident(dev,new(error.Id,"Open",error.Revision)));
        Assert.Equal("Resolved",Assert.Single(store.DashboardMetrics(dev,null,null,false).Issues).State);
        Assert.Equal(before,File.ReadAllBytes(path));
    }
}
