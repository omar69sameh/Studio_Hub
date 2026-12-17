using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

public class StudioHubDesktopUiTests
{
    [Fact]
    public void DeveloperCanGrantAndRevokeIndividualPermissions()
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            var dev = new DemoAccount("dev@example.com", "Developer", DemoRole.Developer, DemoAccount.DeveloperId);
            var staff = new DemoAccount("staff@example.com", "Member", DemoRole.Designer, "staff");
            var access = new TeamAccess([DemoStore.CreateCredential(dev, "private1234"),
                DemoStore.CreateCredential(staff, "temporary1234")], []);
            System.IO.File.WriteAllText(path + ".accounts.json", System.Text.Json.JsonSerializer.Serialize(access));
        });
        session.SignIn("dev@example.com", "private1234");
        var main = session.WaitForWindow("Studio Hub — Developer");
        main.FindFirstDescendant(cf => cf.ByName("Roles and permissions"))!.AsButton().Invoke();
        var window = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Roles and permissions"), TimeSpan.FromSeconds(8)).Result!;
        void Set(string group, string key, bool allow)
        {
            var header = window.FindFirstDescendant(cf => cf.ByAutomationId("Permissions" + group))!;
            header.Patterns.ExpandCollapse.Pattern.Expand();
            var box = Retry.WhileNull(() => window.FindFirstDescendant(cf => cf.ByAutomationId("Permission" + key)),
                TimeSpan.FromSeconds(3)).Result!.AsCheckBox();
            box.IsChecked = allow;
            header.Patterns.ExpandCollapse.Pattern.Collapse();
        }
        Set("Projects", "Agencies", true);
        Set("People", "Attendance", false);
        window.FindFirstDescendant(cf => cf.ByName("Save"))!.AsButton().Invoke();
        Assert.True(Retry.WhileTrue(() => main.ModalWindows.Length > 0, TimeSpan.FromSeconds(5)).Success);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("staff@example.com", "temporary1234");
        var staffWindow = session.WaitForWindow("Studio Hub");
        Assert.NotNull(staffWindow.FindFirstDescendant(cf => cf.ByAutomationId("AgenciesNav")));
        Assert.True(staffWindow.FindFirstDescendant(cf => cf.ByAutomationId("ArrivalButton"))?.Properties.IsOffscreen.ValueOrDefault ?? true);
        Assert.Null(staffWindow.FindFirstDescendant(cf => cf.ByAutomationId("SystemNav")));
    }

    [Fact]
    public void DeveloperSetsPrivatePasswordAndOpensOnlyDeveloperDashboard()
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            var owner = new DemoAccount("owner@example.com", "Owner", DemoRole.Admin, DemoAccount.DeveloperId);
            var admin = new DemoAccount("admin@example.com", "Manager", DemoRole.Admin, "admin");
            var access = new TeamAccess([DemoStore.CreateCredential(owner, "temporary1234") with { MustChangePassword = true },
                DemoStore.CreateCredential(admin, "test pass")], []);
            System.IO.File.WriteAllText(path + ".accounts.json", System.Text.Json.JsonSerializer.Serialize(access));
            using var store = new DemoStore(path);
            store.BeginSession(admin);
            store.SaveProfile(store.Team.Single() with { Name = "New manager" }, admin);
            store.EndSession();
        });
        var login = session.WaitForWindow("Studio Hub — Sign in");
        session.SignIn("owner@example.com", "temporary1234");
        var prompt = Retry.WhileNull(() => login.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Secure your account"), TimeSpan.FromSeconds(8)).Result!;
        foreach (var id in new[] { "OwnerPassword", "OwnerConfirmation" })
        {
            prompt.FindFirstDescendant(cf => cf.ByAutomationId(id))!.Focus();
            FlaUI.Core.Input.Keyboard.Type("updatedpassword123");
        }
        prompt.FindFirstDescendant(cf => cf.ByName("Save and sign in"))!.AsButton().Invoke();
        var main = session.WaitForWindow("Studio Hub — Developer");
        var activity = main.FindFirstDescendant(cf => cf.ByAutomationId("ActivityGrid"))!;
        var edited = activity.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
            .Single(row => row.FindFirstDescendant(cf => cf.ByName("Profile updated · New manager")) != null);
        edited.Patterns.SelectionItem.Pattern.Select();
        main.FindFirstDescendant(cf => cf.ByAutomationId("DetailsButton"))!.AsButton().Invoke();
        var details = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Activity details"), TimeSpan.FromSeconds(8)).Result!;
        Assert.NotNull(details.FindFirstDescendant(cf => cf.ByName("Manager")));
        Assert.NotNull(details.FindFirstDescendant(cf => cf.ByName("New manager")));
        details.Close();
        var arrival = main.FindFirstDescendant(cf => cf.ByAutomationId("ArrivalButton"))!.AsButton();
        var departure = main.FindFirstDescendant(cf => cf.ByAutomationId("DepartureButton"))!.AsButton();
        arrival.Invoke();
        Assert.True(Retry.WhileTrue(() => !departure.IsEnabled, TimeSpan.FromSeconds(4)).Success);
        departure.Invoke();
        Assert.True(Retry.WhileTrue(() => departure.IsEnabled, TimeSpan.FromSeconds(4)).Success);
        foreach (var id in new[] { "AccountingNav", "HomeNew", "TeamNav", "IntakeNav", "ProjectsNav" })
            Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId(id)));
        main.FindFirstDescendant(cf => cf.ByAutomationId("SystemNav"))!.AsButton().Invoke();
        var tools = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Developer tools"), TimeSpan.FromSeconds(8)).Result!;
        Assert.NotNull(tools.FindFirstDescendant(cf => cf.ByName("Create backup")));
        tools.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("AccountsButton"))!.AsRadioButton().Click();
        Assert.NotNull(Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByName("Add member")), TimeSpan.FromSeconds(4)).Result);
        foreach (string label in new[] { "Edit account", "Set leader & direct reports", "Reset password", "Delete member" })
            Assert.NotNull(main.FindFirstDescendant(cf => cf.ByName(label)));
        main.FindFirstDescendant(cf => cf.ByName("Add member"))!.AsButton().Invoke();
        var add = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog => dialog.Title == "Add team member"), TimeSpan.FromSeconds(6)).Result!;
        Assert.NotNull(add.FindFirstDescendant(cf => cf.ByAutomationId("NewMemberEmail")));
        add.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.WaitForWindow("Studio Hub — Sign in");
    }

    [Fact]
    public void LeaderSendsDefaultRequestAndDesignerCanOpenSubmissionFromCheckups()
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            using var store = new DemoStore(path);
            var project = store.Create("Gallery", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
            store.Assign(project.Id, "Aliaa", [], DemoStore.CairoToday().AddDays(2));
        });
        session.SignIn("bassem@studiohub.example", "TDB_123@");
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("TeamCheckupsNav"))!.AsButton().Invoke();
        var requests = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Team check-ups"), TimeSpan.FromSeconds(8)).Result!;
        requests.FindFirstDescendant(cf => cf.ByName("Send request"))!.AsButton().Invoke();
        Assert.NotNull(Retry.WhileNull(() => requests.FindFirstDescendant(cf => cf.ByName("Progress check-up")),
            TimeSpan.FromSeconds(5)).Result);
        requests.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("aliaa@studiohub.example", "TDB_123@");
        main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("MyCheckupsNav"))!.AsRadioButton().IsChecked = true;
        Assert.NotNull(Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByName("1 to send")),
            TimeSpan.FromSeconds(5)).Result);
        Assert.False(main.FindFirstDescendant(cf => cf.ByAutomationId("SendCheckupButton"))!.Properties.IsOffscreen.Value);
        main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerNav"))!.AsRadioButton().IsChecked = true;
        Assert.True(main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerCheckupPanel"))?.Properties.IsOffscreen.ValueOrDefault ?? true);
    }

    [Fact]
    public void StudioAccountsCanSignInAndOpenTheirRoleTools()
    {
        using var session = new StudioHubAppSession(useStudioAccounts: true);
        session.SignIn("rashidi@studiohub.example", "TDB_123@");
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("TeamNav"))!.AsRadioButton().IsChecked = true;
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByName("Save changes")));
        foreach (string label in new[] { "Add member", "Edit account", "Delete member", "Accounts & leaders", "Reset password" })
            Assert.Null(main.FindFirstDescendant(cf => cf.ByName(label)));
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("AccountsButton")));
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("bassem@studiohub.example", "TDB_123@");
        main = session.WaitForWindow("Studio Hub");
        var teamCheckups = Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId("TeamCheckupsNav")),
            TimeSpan.FromSeconds(5)).Result!;
        teamCheckups.AsButton().Invoke();
        Assert.NotNull(Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Team check-ups"), TimeSpan.FromSeconds(8)).Result);
    }

    [Fact]
    public void MonthlyReviewsCanBeEditedFromBothReports()
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            System.IO.File.WriteAllText(path, "[]");
            using var store = new DemoStore(path);
            var project = store.Create("Exhibit", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
            store.Assign(project.Id, "Bassel", [], DemoStore.CairoToday().AddDays(2));
        });
        session.SignIn("ziad@studiohub.example", "TDB_123@");
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav"))!.AsButton().Invoke();
        Window Dialog(Window owner, string title) => Retry.WhileNull(() =>
            owner.ModalWindows.FirstOrDefault(dialog => dialog.Title.StartsWith(title)), TimeSpan.FromSeconds(8)).Result!;
        var report = Dialog(main, "Monthly reports");
        Window OpenReview()
        {
            report.FindFirstDescendant(cf => cf.ByName("Feedback & notes"))!.AsButton().Invoke();
            return Dialog(report, "Feedback and notes");
        }
        ComboBox Rating(Window window) => window.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ComboBox))!.AsComboBox();
        TextBox Notes(Window window) => window.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))!.AsTextBox();
        void SaveAndSwitch(Window window, int index)
        {
            window.FindFirstDescendant(cf => cf.ByName("Save changes"))!.AsButton().Invoke();
            Assert.True(Retry.WhileTrue(() => report.ModalWindows.Length > 0, TimeSpan.FromSeconds(6)).Success);
            var kind = Retry.WhileNull(() => report.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind")),
                TimeSpan.FromSeconds(4)).Result!.AsComboBox();
            kind.Select(index);
        }
        var first = OpenReview();
        Rating(first).Select("Positive");
        Notes(first).Text = "Agency notes";
        SaveAndSwitch(first, 1);
        var second = OpenReview();
        Assert.Equal("Positive", Rating(second).SelectedItem!.Name);
        Assert.Equal("", Notes(second).Text);
        Rating(second).Select("Negative");
        Notes(second).Text = "Designer notes";
        SaveAndSwitch(second, 0);
        var third = OpenReview();
        Assert.Equal("Negative", Rating(third).SelectedItem!.Name);
        Assert.Equal("Agency notes", Notes(third).Text);
        third.Close();
        report.Close();
    }

    [Fact]
    public void AdminReports_OpensAgencyProjectsAndSwitchesToTeam()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav"))!.AsButton().Invoke();
        var report = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title.StartsWith("Monthly reports", StringComparison.Ordinal)), TimeSpan.FromSeconds(8)).Result!;
        AutomationElement Find(string name) => Retry.WhileNull(() =>
            report.FindFirstDescendant(cf => cf.ByName(name)), TimeSpan.FromSeconds(4)).Result!;
        Assert.NotNull(Find("New projects"));
        Find("All projects").AsButton().Invoke();
        Assert.NotNull(Find("Project ID"));
        Find("Back to overview").AsButton().Invoke();
        report.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind"))!.AsComboBox().Select(1);
        Assert.NotNull(Find("Lead deliveries"));
        report.Close();
    }

    [Fact]
    public void AdminCanAddAnAgencyUsingOnlyItsName()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Studio Hub");
        Window Dialog(Window owner, string title) => Retry.WhileNull(() =>
            owner.ModalWindows.FirstOrDefault(dialog => dialog.Title == title), TimeSpan.FromSeconds(8)).Result!;
        main.FindFirstDescendant(cf => cf.ByAutomationId("AgenciesNav"))!.AsButton().Invoke();
        var agencies = Dialog(main, "Agencies");
        agencies.FindFirstDescendant(cf => cf.ByName("Add agency"))!.AsButton().Invoke();
        var form = Dialog(agencies, "Add agency");
        form.FindFirstDescendant(cf => cf.ByAutomationId("AgencyName"))!.AsTextBox().Text = "New agency";
        form.FindFirstDescendant(cf => cf.ByName("Save"))!.AsButton().Invoke();
        Assert.NotNull(Retry.WhileNull(() => agencies.FindFirstDescendant(cf => cf.ByName("New agency")),
            TimeSpan.FromSeconds(5)).Result);
        agencies.FindFirstDescendant(cf => cf.ByName("Deal"))!.Patterns.SelectionItem.Pattern.Select();
        var delete = agencies.FindFirstDescendant(cf => cf.ByName("Delete agency"))!.AsButton();
        Assert.True(delete.IsEnabled);
        delete.Invoke();
        var confirmation = Dialog(agencies, "Delete agency");
        confirmation.FindFirstDescendant(cf => cf.ByAutomationId("6"))!.AsButton().Invoke();
        Assert.True(Retry.WhileTrue(() => agencies.FindFirstDescendant(cf => cf.ByName("Deal")) != null,
            TimeSpan.FromSeconds(5)).Success);
        agencies.Close();

        main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNew"))!.AsButton().Invoke();
        var clients = main.FindFirstDescendant(cf => cf.ByAutomationId("ClientName"))!.AsComboBox();
        var names = clients.Items.Select(item => item.Name).ToArray();
        Assert.DoesNotContain("Deal", names);
        foreach (string expected in new[] { "BigBuzz", "Target", "Cubes", "TEB", "New agency" })
            Assert.Contains(expected, names);
    }

    [Fact]
    public void AdminHome_OpensProjectAndNestedBriefThenReturnsToList()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Studio Hub");
        AutomationElement Find(string id) => main.FindFirstDescendant(cf => cf.ByAutomationId(id))!;
        Find("ActiveProjectsRow0").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("BackToProjects") is { } back &&
            !back.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
        Find("OpenOverviewBrief").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("BriefGroup").Patterns.SelectionItem.Pattern.IsSelected.Value,
            TimeSpan.FromSeconds(5)).Success);
        Find("BackToProjects").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("ProjectsGrid") is { } grid &&
            !grid.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void DesignerHome_OpensAssistantForFeaturedAssignment()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("designer@studiohub.example");
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByName("Ask AI"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("BriefChatQuestion"))
            is { } question && !question.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
    }

    [Theory]
    [InlineData("creative@studiohub.example", "Needs your direction")]
    [InlineData("creative.mariam@studiohub.example", "Needs your direction")]
    [InlineData("reviewer@studiohub.example", "Ready for review")]
    public void HandoffAccounts_HomeAndSearchExcludeUnroutedProjects(string email, string heading)
    {
        using var session = new StudioHubAppSession();
        session.SignIn(email);
        var main = session.WaitForWindow("Studio Hub");
        Assert.Equal(heading, main.FindFirstDescendant(cf => cf.ByAutomationId("PriorityTitle"))!.Name);
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("ActiveProjectsRow0")));
        main.FindFirstDescendant(cf => cf.ByAutomationId("SearchButton"))!.AsButton().Invoke();
        var search = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Search projects"),
            TimeSpan.FromSeconds(5)).Result!;
        Assert.Empty(search.FindFirstDescendant(cf => cf.ByAutomationId("ProjectSearchResults"))!.AsListBox().Items);
        search.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("CreativeNav"))!.AsRadioButton().IsChecked = true;
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("CreativeEmpty"))
            is { } empty && !empty.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void Accountant_CanOpenMonthlyReportsAndFinanceRecords()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("accountant@studiohub.example");
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav"))!.AsButton().Invoke();
        Window WaitForDialog(string title) => Retry.WhileNull(() =>
            main.ModalWindows.FirstOrDefault(dialog => dialog.Title.StartsWith(title, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(8)).Result ?? throw new InvalidOperationException(
                $"Dialog {title} did not open. {main.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"))?.Name}");
        var report = WaitForDialog("Monthly reports");
        Assert.NotNull(report.FindFirstDescendant(cf => cf.ByName("Run report")));
        report.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("PrioritiesRow0"))!.AsButton().Invoke();
        var shortcut = WaitForDialog("Finance records");
        Assert.Contains("SH-002", shortcut.Title);
        shortcut.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("AccountingNav"))!.AsRadioButton().IsChecked = true;
        main.FindFirstDescendant(cf => cf.ByAutomationId("FinanceRecordsButton"))!.AsButton().Invoke();
        var records = WaitForDialog("Finance records");
        Assert.NotNull(records.FindFirstDescendant(cf => cf.ByName("Record transaction…")));
        records.Close();
    }

    [Fact]
    public void LoginWindow_InvalidAndUnknownEmails_ShowValidationErrors()
    {
        using var session = new StudioHubAppSession();
        var login = session.WaitForWindow("Studio Hub — Sign in");

        var emailBox = login.FindFirstDescendant(cf => cf.ByAutomationId("EmailBox"))!.AsTextBox();
        var signInButton = login.FindFirstDescendant(cf => cf.ByAutomationId("SignInButton"))!.AsButton();
        var statusText = login.FindFirstDescendant(cf => cf.ByAutomationId("LoginStatus"))!;

        emailBox.Text = "not-an-email";
        signInButton.Invoke();
        Retry.WhileFalse(() => statusText.Name.Contains("valid email", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(5));
        Assert.Contains("valid email", statusText.Name, StringComparison.OrdinalIgnoreCase);

        emailBox.Text = "nobody@studiohub.example";
        signInButton.Invoke();
        Retry.WhileFalse(() => statusText.Name.Contains("email or password is incorrect", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(5));
        Assert.Contains("email or password is incorrect", statusText.Name, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdminSignIn_NavigatesWorkspacesAndSignsOut()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");

        var main = session.WaitForWindow("Studio Hub");
        var sessionName = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionName"))!;
        var sessionRole = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionRole"))!;
        Assert.Equal("Ziad", sessionName.Name);
        Assert.Equal("Admin", sessionRole.Name);

        var pageTitle = main.FindFirstDescendant(cf => cf.ByAutomationId("PageTitle"))!;

        Assert.False(main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNew"))!.Properties.IsOffscreen.Value);
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsNav"))!.AsRadioButton().IsChecked = true;
        main.FindFirstDescendant(cf => cf.ByAutomationId("UnassignedNav"))!.AsRadioButton().IsChecked = true;
        Retry.WhileFalse(() => pageTitle.Name == "Unassigned Projects", TimeSpan.FromSeconds(5));
        Assert.Equal("Unassigned Projects", pageTitle.Name);

        main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsNav"))!.AsRadioButton().IsChecked = true;
        Retry.WhileFalse(() => pageTitle.Name == "Projects", TimeSpan.FromSeconds(5));
        Assert.Equal("Projects", pageTitle.Name);

        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        var loginAgain = session.WaitForWindow("Studio Hub — Sign in");
        Assert.NotNull(loginAgain);
    }

    [Fact]
    public void DesignerSignIn_ShowsDesignerWorkspaceAndHidesAdminViews()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("designer@studiohub.example");

        var main = session.WaitForWindow("Studio Hub");
        var sessionName = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionName"))!;
        var sessionRole = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionRole"))!;
        Assert.Equal("Mariam", sessionName.Name);
        Assert.Equal("Designer", sessionRole.Name);

        var designerNav = main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerNav"));
        var intakeNav = main.FindFirstDescendant(cf => cf.ByAutomationId("IntakeNav"));

        Assert.NotNull(designerNav);
        Assert.False(designerNav!.Properties.IsOffscreen.ValueOrDefault);
        Assert.True(intakeNav is null || intakeNav.Properties.IsOffscreen.ValueOrDefault);
    }

    [Fact]
    public void AdminIntake_RoutesTebToCreative()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");

        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNew"))!.AsButton().Invoke();

        var pageTitle = main.FindFirstDescendant(cf => cf.ByAutomationId("PageTitle"))!;
        Retry.WhileFalse(() => pageTitle.Name == "Intake & Assignment", TimeSpan.FromSeconds(5));

        var titleBox = main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectTitle"))!.AsTextBox();
        var clientBox = main.FindFirstDescendant(cf => cf.ByAutomationId("ClientName"))!.AsComboBox();
        var regionBox = main.FindFirstDescendant(cf => cf.ByAutomationId("RegionBox"))!.AsComboBox();
        var notesExpander = main.FindFirstDescendant(cf => cf.ByAutomationId("IntakeNotesPanel"))!;

        titleBox.Text = "FlaUI Automated Booth";
        Assert.DoesNotContain(clientBox.Items, item => item.Name is "Northline" or "Fieldwork" or "Forma");
        clientBox.Select(clientBox.Items.Length - 1);
        AutomationElement ProjectType() => main.FindFirstDescendant(cf => cf.ByAutomationId("IntakeProjectType"))!;
        Assert.Equal("Freelance project", ProjectType().Name);
        clientBox.Select("TEB");
        Assert.Equal("Studio project", ProjectType().Name);
        regionBox.Select(0);

        notesExpander.Patterns.ExpandCollapse.Pattern.Expand();
        var briefBox = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefText"))!.AsTextBox();
        briefBox.Text = "Automated UI test brief for booth design.";

        main.FindFirstDescendant(cf => cf.ByAutomationId("CreateProjectButton"))!.AsButton().Invoke();

        // After saving a project, the form clears ProjectTitle
        Retry.WhileFalse(() => string.IsNullOrEmpty(titleBox.Text), TimeSpan.FromSeconds(5));
        Assert.Equal(string.Empty, titleBox.Text);

        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"))?.Name
            .Contains("Harhash", StringComparison.Ordinal) == true, TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void AdminProjects_BriefHistoryAndMemory_ProposesAndConfirmsVersion()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");

        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsNav"))!.AsRadioButton().IsChecked = true;
        main.FindFirstDescendant(cf => cf.ByAutomationId("BriefGroup"))!.Patterns.SelectionItem.Pattern.Select();
        var briefHistoryTab = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefHistoryPanel"))!;
        briefHistoryTab.Patterns.SelectionItem.Pattern.Select();

        var expander = main.FindFirstDescendant(cf => cf.ByAutomationId("ProposeBriefChangeExpander"))!;
        expander.Patterns.ExpandCollapse.Pattern.Expand();

        var changeSummary = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefChangeSummaryBox"))!.AsTextBox();
        var revisedSummary = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefRevisedSummaryBox"))!.AsTextBox();
        changeSummary.Text = "Updated entrance width to 4.0m";
        revisedSummary.Text = "Entrance width: 4.0m";

        main.FindFirstDescendant(cf => cf.ByAutomationId("ProposeBriefChangeButton"))!.AsButton().Invoke();

        var confirmBtn = main.FindFirstDescendant(cf => cf.ByAutomationId("ConfirmBriefVersionButton"))!.AsButton();
        Retry.WhileFalse(() => confirmBtn.IsEnabled, TimeSpan.FromSeconds(5));
        confirmBtn.Invoke();

        Retry.WhileTrue(() => confirmBtn.IsEnabled, TimeSpan.FromSeconds(5));
        var diffBox = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefDiffBox"))!.AsTextBox();
        Assert.Contains("Confirmed", diffBox.Text);
    }

    [Fact]
    public void EmployeeSubmitsDepartureAndManagerEditsAndApproves()
    {
        using var session = new StudioHubAppSession(false, path =>
        {
            var employee = TestAccounts.Find("designer@studiohub.example")!;
            var start = new DateTimeOffset(DateTime.Today.AddDays(-2).AddHours(10));
            var row = new AttendanceRecord(employee.PersonId, employee.Name, DateOnly.FromDateTime(start.DateTime), start, null);
            System.IO.File.WriteAllText(path + ".attendance.json", System.Text.Json.JsonSerializer.Serialize(new[] { row }));
        });
        session.SignIn("designer@studiohub.example");
        var employeeWindow = session.WaitForWindow("Studio Hub");
        var popup = Retry.WhileNull(() => employeeWindow.ModalWindows.FirstOrDefault(w => w.Title == "Missing departure"),
            TimeSpan.FromSeconds(8)).Result;
        Assert.NotNull(popup);
        popup.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))!.AsTextBox().Text = "6:30 PM";
        popup.FindFirstDescendant(cf => cf.ByName("Submit"))!.AsButton().Invoke();
        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("admin@studiohub.example");
        main = session.WaitForWindow("Studio Hub");
        var review = Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByName("Review departures (1)")),
            TimeSpan.FromSeconds(5)).Result!;
        review.AsButton().Invoke();
        var approval = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Review departure"),
            TimeSpan.FromSeconds(8)).Result;
        Assert.NotNull(approval);
        var input = approval.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))!.AsTextBox();
        Assert.Equal("6:30 PM", input.Text);
        input.Text = "7:00 PM";
        approval.FindFirstDescendant(cf => cf.ByName("Approve"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => review.Properties.IsOffscreen.ValueOrDefault, TimeSpan.FromSeconds(5)).Result);
    }

    [Fact]
    public void CreativeAndAdmin_AttendanceAndStudioAgenda_WorkEndToEnd()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("creative@studiohub.example");

        var main = session.WaitForWindow("Studio Hub");
        var myDayNav = main.FindFirstDescendant(cf => cf.ByAutomationId("MyDayNav"))!;
        Assert.False(myDayNav.Properties.IsOffscreen.ValueOrDefault);

        var arrivalBtn = main.FindFirstDescendant(cf => cf.ByAutomationId("ArrivalButton"))!.AsButton();
        var departureBtn = main.FindFirstDescendant(cf => cf.ByAutomationId("DepartureButton"))!.AsButton();
        var statusText = main.FindFirstDescendant(cf => cf.ByAutomationId("AttendanceStatusText"))!;

        Assert.True(arrivalBtn.IsEnabled);
        Assert.False(departureBtn.IsEnabled);

        arrivalBtn.Invoke();
        Retry.WhileFalse(() => departureBtn.IsEnabled, TimeSpan.FromSeconds(5));
        Assert.Contains("In:", statusText.Name);

        departureBtn.Invoke();
        Retry.WhileTrue(() => departureBtn.IsEnabled, TimeSpan.FromSeconds(5));
        Assert.Contains("Out:", statusText.Name);

        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("admin@studiohub.example");

        var adminMain = session.WaitForWindow("Studio Hub");
        adminMain.FindFirstDescendant(cf => cf.ByAutomationId("MyDayNav"))!.AsRadioButton().IsChecked = true;

        var pageTitle = adminMain.FindFirstDescendant(cf => cf.ByAutomationId("PageTitle"))!;
        Retry.WhileFalse(() => pageTitle.Name == "Studio Agenda", TimeSpan.FromSeconds(5));
        Assert.Equal("Studio Agenda", pageTitle.Name);

        var personFilter = adminMain.FindFirstDescendant(cf => cf.ByAutomationId("AgendaPersonFilter"));
        Assert.NotNull(personFilter);
        Assert.False(personFilter!.Properties.IsOffscreen.ValueOrDefault);
    }
}
