using System.IO;
using Xunit;

namespace StudioHub.Tests;

public sealed class DemoAccountTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("studiohub-accounts-").FullName;
    private string DataPath => Path.Combine(directory, "projects.json");
    private const string Initial = "TDB_123@";

    [Fact]
    public void OnlyStudioAccountsCanSignInWithTheInitialPassword()
    {
        using var store = new DemoStore(DataPath);
        Assert.Equal(9, store.Accounts.Count);
        foreach (var member in store.Accounts)
            Assert.Equal(member, store.Authenticate(member.Email.ToUpperInvariant(), Initial));
        Assert.Null(store.Authenticate("admin@studiohub.example", Initial));
        Assert.Null(store.Authenticate("designer@studiohub.example", Initial));
        Assert.Null(store.Authenticate("ziad@studiohub.example", "wrong password"));
        Assert.DoesNotContain(Initial, File.ReadAllText(DataPath + ".accounts.json"));
    }

    [Fact]
    public void LeadersCanRequestCheckupsOnlyFromTheirOwnAssignedDirectReports()
    {
        using var store = new DemoStore(DataPath);
        var admin = store.Authenticate("rashidi@studiohub.example", Initial)!;
        var bassem = store.Authenticate("bassem@studiohub.example", Initial)!;
        var ruba = store.Authenticate("ruba@studiohub.example", Initial)!;
        var aliaa = Assert.Single(store.DirectReports(bassem));
        var domdom = Assert.Single(store.DirectReports(ruba));
        Assert.Equal("Aliaa", aliaa.Name);
        Assert.Equal("Domdom", domdom.Name);
        var today = DemoStore.CairoToday();
        var project = store.Create("Studio work", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
        store.Assign(project.Id, "Aliaa", ["Domdom"], today.AddDays(4));
        var request = store.RequestTeamCheckup(bassem, aliaa.PersonId, project.Id, "Progress", today, "Send a screenshot");
        Assert.Equal(bassem.PersonId, request.RequestedById);
        Assert.Contains(store.NotificationsFor(aliaa), notice => notice.CheckpointId == request.Id);
        Assert.Throws<ArgumentException>(() => store.RequestTeamCheckup(bassem, domdom.PersonId, project.Id, "Progress", today, ""));
        Assert.Throws<ArgumentException>(() => store.RequestTeamCheckup(aliaa, aliaa.PersonId, project.Id, "Progress", today, ""));
        Assert.Throws<ArgumentException>(() => store.SetTeamLeader(bassem, bassem.PersonId, []));
        Assert.Throws<ArgumentException>(() => store.SetTeamLeader(admin, bassem.PersonId, [domdom.PersonId]));
        var creativeProject = store.Create("Creative work", "TEB", "Egypt", false, "Brief", "", [], null, null);
        Assert.True(DemoStore.CanReviewCreative(creativeProject, admin));
    }

    [Fact]
    public void AdminCanAddAndRemoveAccountsAndChangeTheLeadershipRoster()
    {
        using (var store = new DemoStore(DataPath))
        {
            var admin = store.Authenticate("rashidi@studiohub.example", Initial)!;
            var ruba = store.Accounts.Single(member => member.Name == "Ruba");
            var bassem = store.Accounts.Single(member => member.Name == "Bassem");
            store.AddAccount(admin, "New Designer", "new@studiohub.example", DemoRole.Designer, "temporary pass");
            var member = store.Authenticate("new@studiohub.example", "temporary pass")!;
            store.SetTeamLeader(admin, ruba.PersonId, null);
            store.SetTeamLeader(admin, bassem.PersonId, [member.PersonId]);
            Assert.Equal(member, Assert.Single(store.DirectReports(bassem)));
            store.ChangePassword(member, "temporary pass", "new personal pass");
            Assert.Null(store.Authenticate(member.Email, "temporary pass"));
            Assert.NotNull(store.Authenticate(member.Email, "new personal pass"));
            store.RemoveAccount(admin, member.PersonId);
            Assert.Empty(store.DirectReports(bassem));
            Assert.False(store.IsActiveDesigner(member.Name));
            Assert.Throws<ArgumentException>(() => store.RemoveAccount(admin, admin.PersonId));
        }

        using var reloaded = new DemoStore(DataPath);
        Assert.Null(reloaded.Authenticate("new@studiohub.example", "new personal pass"));
        Assert.Null(reloaded.LeadershipFor("person-ruba"));
        Assert.Empty(reloaded.LeadershipFor("person-bassem")!.MemberIds);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
