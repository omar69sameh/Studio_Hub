using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

public class StudioHubDesktopUiTests
{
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
        Retry.WhileFalse(() => statusText.Name.Contains("sample email", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(5));
        Assert.Contains("sample email", statusText.Name, StringComparison.OrdinalIgnoreCase);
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
    public void AdminIntake_CreatesNewProject()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");

        var main = session.WaitForWindow("Studio Hub");
        main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNew"))!.AsButton().Invoke();

        var pageTitle = main.FindFirstDescendant(cf => cf.ByAutomationId("PageTitle"))!;
        Retry.WhileFalse(() => pageTitle.Name == "Intake & Assignment", TimeSpan.FromSeconds(5));

        var titleBox = main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectTitle"))!.AsTextBox();
        var clientBox = main.FindFirstDescendant(cf => cf.ByAutomationId("ClientName"))!.AsTextBox();
        var regionBox = main.FindFirstDescendant(cf => cf.ByAutomationId("RegionBox"))!.AsComboBox();
        var freelanceBox = main.FindFirstDescendant(cf => cf.ByAutomationId("FreelanceBox"))!.AsComboBox();
        var notesExpander = main.FindFirstDescendant(cf => cf.ByAutomationId("IntakeNotesPanel"))!;

        titleBox.Text = "FlaUI Automated Booth";
        clientBox.Text = "Delta Agency";
        regionBox.Select(0);
        freelanceBox.Select(1);

        notesExpander.Patterns.ExpandCollapse.Pattern.Expand();
        var briefBox = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefText"))!.AsTextBox();
        briefBox.Text = "Automated UI test brief for booth design.";

        main.FindFirstDescendant(cf => cf.ByAutomationId("CreateProjectButton"))!.AsButton().Invoke();

        // After saving a project, the form clears ProjectTitle
        Retry.WhileFalse(() => string.IsNullOrEmpty(titleBox.Text), TimeSpan.FromSeconds(5));
        Assert.Equal(string.Empty, titleBox.Text);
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
