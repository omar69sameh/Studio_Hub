using P = StudioHub.Permission;
using System.IO;
using Xunit;

namespace StudioHub.Tests;

public sealed class DemoAccountTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("studiohub-accounts-").FullName;
    private string DataPath => Path.Combine(directory, "projects.json");
    private static string Initial => DemoStore.LocalSeed.Password;

    [Fact]
    public void OldProfilesCannotCreateAttendanceOrAssignmentsAndEmployeeIdsSurvivePasswordChanges()
    {
        var stale = new TeamProfile("person-mariam", "Mariam", "Mariam", "", TeamRole.Design,
            Leave: [new(Guid.NewGuid(), new(2026, 12, 1), new(2026, 12, 3), "")]);
        File.WriteAllText(DataPath + ".team.json", System.Text.Json.JsonSerializer.Serialize(new[] { stale }));
        string identifier;
        using (var store = new DemoStore(DataPath))
        {
            var member = store.Accounts.First();
            identifier = store.EmployeeId(member.PersonId);
            store.ChangePassword(member, Initial, "changed password");
            Assert.DoesNotContain(store.Team, person => person.Id == stale.Id);
            Assert.DoesNotContain(store.Projects, item => item.Lead is "Mariam" or "Nour");
        }
        using var reopened = new DemoStore(DataPath);
        var report = reopened.BuildAttendanceReport(new(2026, 12, 1), new(10, 0), DemoStore.DefaultAttendanceDays);
        Assert.Equal(9, report.EmployeeIds.Values.Distinct().Count());
        Assert.Equal(identifier, reopened.EmployeeId(reopened.Accounts.First().PersonId));
        Assert.DoesNotContain(report.Summary, row => row.PersonId == stale.Id);
        Assert.Empty(report.Days);
    }

    [Fact]
    public void DeveloperOverridesPersistAndBlockDeniedWritesAcrossRoles()
    {
        var dev = new DemoAccount("dev@example.com", "Developer", DemoRole.Developer, DemoAccount.DeveloperId);
        var member = new DemoAccount("staff@example.com", "Staff", DemoRole.Designer, "staff");
        var access = new TeamAccess([DemoStore.CreateCredential(dev, "private password"),
            DemoStore.CreateCredential(member, "test password")], []);
        File.WriteAllText(DataPath + ".accounts.json", System.Text.Json.JsonSerializer.Serialize(access));
        using (var store = new DemoStore(DataPath))
            store.SetAccess(dev, member.PersonId, member.Role, false, P.Agencies | P.Reports | P.Payments);
        using var reopened = new DemoStore(DataPath);
        var staff = reopened.Authenticate(member.Email, "test password")!;
        reopened.BeginSession(staff);
        Assert.True(staff.Can(P.Reports));
        Assert.False(staff.Can(P.Work));
        Assert.False(staff.Can(P.Payments));
        reopened.AddAgency(staff, "New agency");
        Assert.Throws<ArgumentException>(() => reopened.RequireDeveloper(staff));
        Assert.Throws<ArgumentException>(() => reopened.RecordArrival(staff));
        Assert.Throws<ArgumentException>(() => reopened.Create("Example", "New agency", "Egypt", false, "", "", [], null, null));
        Assert.Throws<ArgumentException>(() => reopened.UpdateAccounting(reopened.Projects.First().Id, 500, "EGP", 0));
        Assert.DoesNotContain(MonthlyReportKind.Invoices, DemoStore.ReportKinds(staff));
    }

    [Fact]
    public void ActivityTracksEditsAfterReopeningWithoutRecordingCredentialsOrFileContents()
    {
        var developer = new DemoAccount("owner@example.com", "Owner", DemoRole.Developer, DemoAccount.DeveloperId);
        var admin = new DemoAccount("admin@example.com", "Admin", DemoRole.Admin, "admin") { CustomPermissions = Permissions.Defaults(DemoRole.Admin) | P.Finance | P.Fees };
        var access = new TeamAccess([DemoStore.CreateCredential(developer, "initial secret"),
            DemoStore.CreateCredential(admin, "test password")], []);
        File.WriteAllText(DataPath + ".accounts.json", System.Text.Json.JsonSerializer.Serialize(access));
        using (var store = new DemoStore(DataPath))
        {
            store.BeginSession(admin);
            var project = store.Create("Exhibition", "BigBuzz", "Egypt", false, "Brief", "",
                [new BriefAttachment("plan.pdf", [11, 12, 13, 14, 15])], null, null);
            store.UpdateAccounting(project.Id, 1000m, "EGP", 0m);
            store.UpdateAccounting(project.Id, 1500m, "EGP", 0m);
            store.AddAgency(admin, "Test Agency");
            store.SaveProfile(store.Team.Single() with { Name = "Manager" }, admin);
            store.EndSession();
        }
        using var reopened = new DemoStore(DataPath);
        var rows = reopened.ActivityFor(developer, DemoStore.CairoToday());
        var edit = Assert.Single(rows, row => row.Changes?.Contains(new FieldChange("Fee", "1000", "1500")) == true);
        Assert.Equal(admin.PersonId, edit.ActorId);
        Assert.Equal(admin.Email, edit.Email);
        Assert.Equal("Admin", edit.Actor);
        Assert.Contains("Exhibition", edit.Action);
        Assert.Contains(rows, row => row.Changes?.Contains(new FieldChange("Name", "Admin", "Manager")) == true);
        Assert.Contains(rows, row => row.Changes?.Contains(new FieldChange("Agency", null, "Test Agency")) == true);
        Assert.All(rows, row => Assert.Matches(@"^\d{1,2}:\d{2}:\d{2} (AM|PM)$", row.Time));
        var log = File.ReadAllText(Directory.GetFiles(directory, "*.jsonl").Single());
        Assert.DoesNotContain("test password", log);
        Assert.DoesNotContain(access.Members[1].PasswordHash, log);
        Assert.DoesNotContain(Convert.ToBase64String([11, 12, 13, 14, 15]), log);
    }

    [Fact]
    public void DeveloperCanManageSettingsPermissionsAndBackupsButIsProtectedFromAdmins()
    {
        var owner = new DemoAccount("developer@example.com", "Developer", DemoRole.Developer, DemoAccount.DeveloperId);
        var admin = new DemoAccount("admin@example.com", "Admin", DemoRole.Admin, "admin");
        var access = new TeamAccess([DemoStore.CreateCredential(owner, "initial secret") with { MustChangePassword = true },
            DemoStore.CreateCredential(admin, "test password")], []);
        File.WriteAllText(DataPath + ".accounts.json", System.Text.Json.JsonSerializer.Serialize(access));
        using (var store = new DemoStore(DataPath))
        {
            Assert.Throws<ArgumentException>(() => store.RequireDeveloper(owner));
            store.ChangePassword(owner, "initial secret", "replacement secret");
            Assert.Throws<ArgumentException>(() => store.RequireDeveloper(admin));
            Assert.Throws<ArgumentException>(() => store.RemoveAccount(admin, owner.PersonId));
            Assert.Throws<ArgumentException>(() => store.ResetPassword(admin, owner.PersonId, "another password"));
            Assert.Throws<ArgumentException>(() => store.SetAccess(admin, admin.PersonId, DemoRole.Admin, true));
            store.SetAccess(owner, admin.PersonId, DemoRole.Admin, true);
            Assert.True(store.Authenticate(admin.Email, "test password")!.CanViewFinance);
            store.SetAccess(owner, admin.PersonId, DemoRole.Creative, false);
            Assert.Equal(DemoRole.Creative, store.Authenticate(admin.Email, "test password")!.Role);
            store.SaveSettings(owner, new(25, false));
            var archive = Path.Combine(directory, "backup.zip");
            var copy = Directory.CreateDirectory(Path.Combine(directory, "copy")).FullName;
            store.CreateBackup(owner, archive);
            store.RecoverCopy(owner, archive, copy);
            using var recovered = new DemoStore(Path.Combine(copy, "projects.json"));
            Assert.Equal(new StudioSettings(25, false), recovered.Settings);
            Assert.Equal(owner, recovered.Authenticate(owner.Email, "replacement secret"));
            Assert.False(recovered.NeedsPasswordChange(owner));
            Assert.DoesNotContain(store.Team, member => member.Id == owner.PersonId);
            Assert.Empty(DemoStore.ReportKinds(owner));
            var id = store.EmployeeId(owner.PersonId);
            Assert.StartsWith("EMP-", id);
            var arrival = store.RecordArrival(owner);
            store.RecordDeparture(owner, arrival.ArrivalAt!.Value.AddSeconds(1));
            var attendance = store.BuildAttendanceReport(arrival.Date, new TimeOnly(10, 0), DemoStore.DefaultAttendanceDays);
            Assert.Equal(1, attendance.Summary.Single(row => row.PersonId == owner.PersonId).DaysPresent);
            Assert.Equal(id, attendance.EmployeeIds[owner.PersonId]);
            Assert.Throws<ArgumentException>(() => store.ActivityFor(admin, DemoStore.CairoToday()));
            Assert.Throws<ArgumentException>(() => store.SetAccess(owner, admin.PersonId, DemoRole.Developer, false));
            store.BeginSession(owner);
            store.EndSession();
            var events = store.ActivityFor(owner, DemoStore.CairoToday());
            Assert.Contains(events, row => row.ActorId == owner.PersonId && row.Action == "Signed in");
            Assert.DoesNotContain(events, row => row.Action.Contains("replacement secret"));
            Assert.Empty(store.ActivityFor(owner, DemoStore.CairoToday().AddDays(-1)));
        }
    }

    [Fact]
    public void AgencyDeletionPreservesHistoryAndMigratesLegacyAdditions()
    {
        File.WriteAllText(DataPath + ".agencies.json", "[\"Extra\"]");
        using (var store = new DemoStore(DataPath))
        {
            var admin = store.Accounts.First(item => item.Role == DemoRole.Admin);
            store.Create("Studio work", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
            Assert.Throws<ArgumentException>(() => store.DeleteAgency(store.Accounts.First(item => item.Role == DemoRole.Designer), "Extra"));
            store.DeleteAgency(admin, "Big Buzz");
            store.DeleteAgency(admin, "Extra");
        }
        using var reopened = new DemoStore(DataPath);
        Assert.DoesNotContain("BigBuzz", reopened.AgencyChoices());
        Assert.DoesNotContain("Extra", reopened.AgencyChoices());
        Assert.Contains(reopened.Projects, project => project.Client == "BigBuzz");
        reopened.AddAgency(reopened.Accounts.First(item => item.Role == DemoRole.Admin), "BigBuzz");
        Assert.Contains("BigBuzz", reopened.AgencyChoices());
    }

    [Fact]
    public void EditingDesignerPreservesPasswordAssignmentsAndLeader()
    {
        using (var store = new DemoStore(DataPath))
        {
            var admin = store.Accounts.First(item => item.Role == DemoRole.Admin);
            var designer = store.Accounts.Single(item => item.Name == "Aliaa");
            var project = store.Create("Work", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
            store.Assign(project.Id, designer.Name, [], DemoStore.CairoToday().AddDays(2));
            var profile = store.Team.Single(item => item.Id == designer.PersonId);
            store.SaveProfile(profile with { Name = "Changed" }, admin);
        }
        using var reopened = new DemoStore(DataPath);
        var member = reopened.Authenticate("aliaa@studiohub.example", Initial)!;
        Assert.Equal("Changed", reopened.PersonName(member.PersonId));
        Assert.NotNull(reopened.SupervisorOf(member.PersonId));
        Assert.Contains(reopened.Projects, project => project.IsDesignAvailableTo(member.Name));
    }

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
    public void DeveloperControlsAccountsAndLeadershipWhileManagersKeepStudioAccess()
    {
        using (var seed = new DemoStore(DataPath)) { }
        var path = DataPath + ".accounts.json";
        var data = System.Text.Json.JsonSerializer.Deserialize<TeamAccess>(File.ReadAllText(path))!;
        var old = new DemoAccount("dev@example.com", "Developer", DemoRole.Developer, DemoAccount.LegacyDeveloperId);
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(data with { Members = [.. data.Members, DemoStore.CreateCredential(old, "private password")] }));
        using (var store = new DemoStore(DataPath))
        {
            var admin = store.Authenticate("rashidi@studiohub.example", Initial)!;
            var ruba = store.Accounts.Single(member => member.Name == "Ruba");
            var bassem = store.Accounts.Single(member => member.Name == "Bassem");
            var developer = store.Authenticate(old.Email, "private password")!;
            Assert.Equal(DemoAccount.DeveloperId, developer.PersonId);
            Assert.Throws<ArgumentException>(() => store.AddAccount(admin, "X", "x@example.com", DemoRole.Admin, "test password"));
            Assert.Throws<ArgumentException>(() => store.RemoveAccount(admin, ruba.PersonId));
            Assert.Throws<ArgumentException>(() => store.ResetPassword(admin, ruba.PersonId, "test password"));
            Assert.Throws<ArgumentException>(() => store.EditMember(admin, ruba.PersonId, "X", "x@example.com"));
            Assert.Throws<ArgumentException>(() => store.SetTeamLeader(admin, ruba.PersonId, null));
            store.AddAccount(developer, "New Designer", "new@studiohub.example", DemoRole.Designer, "temporary pass");
            var member = store.Authenticate("new@studiohub.example", "temporary pass")!;
            store.SetTeamLeader(developer, ruba.PersonId, null);
            store.SetTeamLeader(developer, bassem.PersonId, [member.PersonId]);
            Assert.Equal(member, Assert.Single(store.DirectReports(bassem)));
            store.ChangePassword(member, "temporary pass", "new personal pass");
            Assert.Null(store.Authenticate(member.Email, "temporary pass"));
            Assert.NotNull(store.Authenticate(member.Email, "new personal pass"));
            store.EditMember(developer, member.PersonId, "Updated", "changed@example.com");
            Assert.Equal("Updated", store.PersonName(member.PersonId));
            Assert.Null(store.Authenticate(member.Email, "new personal pass"));
            Assert.Equal(member.PersonId, store.Authenticate("changed@example.com", "new personal pass")!.PersonId);
            store.ResetPassword(developer, member.PersonId, "another password");
            Assert.NotNull(store.Authenticate("changed@example.com", "another password"));
            store.RemoveAccount(developer, member.PersonId);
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
