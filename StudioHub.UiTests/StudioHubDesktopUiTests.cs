using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

public class StudioHubDesktopUiTests
{
    [Fact]
    public void WeeklyDragSavesAndUndoesWithoutDialog()
    {
        var now = DemoStore.CairoToday();
        var next = now.AddDays(7-(int)now.DayOfWeek);
        using var session = new StudioHubAppSession(false, path =>
        {
            using var store = TestAccounts.Open(path);
            var id = store.Create("Week test", "BigBuzz", "Egypt", false, "Stand", "", [], "Brief", null).Id;
            store.Assign(id, "Mariam", [], next.AddDays(1));
        });
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string id) => Retry.WhileNull(() => main.FindFirstDescendant(cf=>cf.ByAutomationId(id)),
            TimeSpan.FromSeconds(4)).Result!;
        AutomationElement Card(DateOnly date) => Retry.WhileNull(() => main.FindAllDescendants(cf=>cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button))
            .FirstOrDefault(b=>b.Name.StartsWith("Week test, Final deadline,") && b.Name.Contains(Project.FormatDate(date))),TimeSpan.FromSeconds(4)).Result!;
        Find("MyDayNav").AsRadioButton().IsChecked = true;
        Find("AgendaWeekMode").AsRadioButton().IsChecked = true;
        Find("WeekNext").AsButton().Invoke();
        var source = Card(next.AddDays(1));
        Thread.Sleep(800);
        var target = main.FindFirstDescendant(cf=>cf.ByName(next.AddDays(3).ToString("ddd d",System.Globalization.CultureInfo.InvariantCulture)));
        FlaUI.Core.Input.Mouse.Drag(source.GetClickablePoint(),target.GetClickablePoint());
        Assert.NotNull(Card(next.AddDays(3)));
        Assert.Empty(main.ModalWindows);
        Find("WeekUndo").AsButton().Invoke();
        Assert.NotNull(Card(next.AddDays(1)));
    }

    [Fact]
    public void QuickCheckpointAndAutomaticMeetingInvite()
    {
        string id = "";
        using var session = new StudioHubAppSession(false, path =>
        {
            using var store = TestAccounts.Open(path);
            id = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Check the entrance", "",
                [new("floor.txt", "6 m"u8.ToArray())], null, null).Id;
            store.Assign(id, "Mariam", [], DemoStore.CairoToday().AddDays(2));
            store.Create("Free Hall", "BigBuzz", "Egypt", false, "Unassigned", "",
                [new("floor.txt", "6 m"u8.ToArray())], null, null);
        });
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string key) => Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId(key)),
            TimeSpan.FromSeconds(5)).Result!;
        var rowShortcut = Find($"ActiveCheckpoint-{id}").AsButton();
        rowShortcut.Invoke();
        var request = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Request checkpoint"),
            TimeSpan.FromSeconds(5)).Result!;
        Assert.Contains("Fern Hall", request.FindFirstDescendant(cf => cf.ByAutomationId("RequestProject")).AsComboBox().SelectedItem.Name);
        request.Close();
        Assert.True(Find("HomeNav").AsRadioButton().IsChecked);
        Find("HomeCheckpoint").AsButton().Invoke();
        var dialog = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Request checkpoint"), TimeSpan.FromSeconds(5)).Result!;
        var requestProject = dialog.FindFirstDescendant(cf=>cf.ByAutomationId("RequestProject")).AsComboBox();
        requestProject.Expand();
        requestProject.Items.First(i=>i.Name.Contains("Fern Hall")).Select();
        dialog.FindFirstDescendant(cf => cf.ByName("In 1 hour")).AsButton().Invoke();
        dialog.FindFirstDescendant(cf => cf.ByName("Send request")).AsButton().Invoke();
        Assert.True(Retry.WhileTrue(() => main.ModalWindows.Length > 0, TimeSpan.FromSeconds(5)).Success);
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        void CheckShortcut(AutomationElement button)
        {
            button.AsButton().Invoke();
            var popup = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Request checkpoint"),
                TimeSpan.FromSeconds(5)).Result!;
            Assert.Contains("Fern Hall", popup.FindFirstDescendant(cf => cf.ByAutomationId("RequestProject")).AsComboBox().SelectedItem.Name);
            popup.Close();
        }
        CheckShortcut(main.FindFirstDescendant(cf=>cf.ByName("Request checkpoint for Fern Hall")));
        Find($"Gallery-{id}").AsButton().Invoke();
        CheckShortcut(Find("DetailCheckpoint"));
        Find("MyDayNav").AsRadioButton().IsChecked = true;
        Assert.True(Find("AgendaBoardMode").AsRadioButton().IsChecked);
        Find("AgendaListMode").AsRadioButton().IsChecked = true;
        Assert.Contains(Find("MyDayGrid").AsGrid().Rows, row => row.Cells.Any(cell => cell.Name == "Fern Hall"));
        Find("AgendaBoardMode").AsRadioButton().IsChecked = true;
        var deadline = main.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button)).First(control => control.Name.StartsWith("Fern Hall, Final deadline,"));
        Assert.True(deadline.BoundingRectangle.Width > 140);
        var todayLane = main.FindFirstDescendant(cf => cf.ByName("●  Today"));
        FlaUI.Core.AutomationElements.Window DragToToday()
        {
            FlaUI.Core.Input.Mouse.Drag(deadline.GetClickablePoint(), todayLane.GetClickablePoint());
            return Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Reschedule"),
                TimeSpan.FromSeconds(4)).Result!;
        }
        for (int attempt = 0; attempt < 4; attempt++) DragToToday().Close();
        var move = DragToToday();
        move.FindFirstDescendant(cf => cf.ByName("Save date")).AsButton().Invoke();
        deadline = Retry.WhileNull(() => main.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button))
            .FirstOrDefault(b => b.Name.StartsWith("Fern Hall, Final deadline,") && b.Name.Contains(Project.FormatDate(DemoStore.CairoToday()))),
            TimeSpan.FromSeconds(5)).Result!;
        deadline.Focus();
        Thread.Sleep(350);
        Assert.False(deadline.IsOffscreen);
        deadline.Click();
        Assert.True(Retry.WhileFalse(() => Find("ProjectsNav").AsRadioButton().IsChecked, TimeSpan.FromSeconds(4)).Success);
        Assert.Equal("Fern Hall", Find("SelectedProjectTitle").Name);
        Find("MyDayNav").AsRadioButton().IsChecked = true;
        Find("MeetingsNav").AsRadioButton().IsChecked = true;
        Find("NewMeetingButton").AsButton().Invoke();
        var projects = Find("MeetingProjectBox").AsComboBox();
        projects.Expand();
        projects.Items.First(i=>i.Name.Contains("Fern Hall")).Select();
        Assert.NotNull(Retry.WhileNull(()=>main.FindFirstDescendant(cf=>cf.ByName("Mariam  ×")),TimeSpan.FromSeconds(3)).Result);
        projects.Expand();
        projects.Items.First(i=>i.Name.Contains("Free Hall")).Select();
        Assert.Null(main.FindFirstDescendant(cf=>cf.ByName("Mariam  ×")));
        var people = Find("MeetingAttendeesBox").AsComboBox();
        people.Expand();
        Assert.Contains(people.Items,i=>i.Name.Contains("Mariam"));people.Items.First(i=>i.Name.Contains("Mariam")).Select();
        Assert.NotNull(Retry.WhileNull(()=>main.FindFirstDescendant(cf=>cf.ByName("Mariam  ×")),TimeSpan.FromSeconds(3)).Result);
    }

    [Fact]
    public void AdminHeadingBelongsToScrollerAndNavigationStaysCompact()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        main.Patterns.Window.Pattern.SetWindowVisualState(FlaUI.Core.Definitions.WindowVisualState.Normal);
        main.Patterns.Transform.Pattern.Resize(1020, 650);
        AutomationElement Find(string id) => Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId(id)),
            TimeSpan.FromSeconds(4)).Result!;
        Assert.NotNull(Find("PageScroll").FindFirstDescendant(cf => cf.ByAutomationId("PageTitle")));
        var profile = Find("ProfileButton");
        var top = profile.BoundingRectangle.Top;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        Assert.False(Find("IntakeNav").IsOffscreen);
        Assert.InRange(profile.BoundingRectangle.Top, top - 2, top + 2);
        Find("TeamNav").AsRadioButton().IsChecked = true;
        Assert.False(Find("GateExportAttendanceWorkbook13").IsOffscreen);
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("CapacityNav")));
    }

    [Fact]
    public void DoubleClickProjectOpensClickedRowAndReturnsToList()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string id) => Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId(id)),
            TimeSpan.FromSeconds(4)).Result!;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        Find("ListMode").AsRadioButton().IsChecked = true;
        var cell = Find("ProjectsGrid").AsGrid().Rows[1].Cells[0];
        var title = cell.Value;
        cell.DoubleClick();
        var back = Find("BackToProjects");
        Assert.NotNull(back);
        Assert.False(back.IsOffscreen);
        Assert.Equal(title, Find("SelectedProjectTitle").Name);
        back.AsButton().Invoke();
        var first = Find("ProjectsGrid").AsGrid().Rows[0];
        Assert.False(first.IsOffscreen);
        Assert.Null(first.FindFirstDescendant(cf => cf.ByName($"Open {first.Cells[0].Value}")));
    }

    [Fact]
    public void GalleryFiltersAndOpensLatestRender()
    {
        string id = "";
        using var session = new StudioHubAppSession(false, path =>
        {
            using var store = TestAccounts.Open(path);
            var project = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Check the entrance", "",
                [new("floor.txt", "6 m"u8.ToArray())], null, null);
            id = project.Id;
            store.Assign(id, "Mariam", [], DemoStore.CairoToday().AddDays(2));
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            store.SubmitFinal(id, "Mariam", [new("broken.png", [1]), new("hall.png", png)]);
        });
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string key) => Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId(key)),
            TimeSpan.FromSeconds(5)).Result!;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        Find("ProjectSearch").AsTextBox().Text = "Fern";
        Find("ListMode").AsRadioButton().IsChecked = true;
        Assert.Single(Find("ProjectsGrid").AsGrid().Rows);
        Find("GalleryMode").AsRadioButton().IsChecked = true;
        Find($"Gallery-{id}").AsButton().Invoke();
        Assert.Equal("Fern Hall", Find("SelectedProjectTitle").Name);
        Find("ViewRender").AsButton().Invoke();
        var preview = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "hall.png"),
            TimeSpan.FromSeconds(4)).Result;
        Assert.NotNull(preview);
        preview.Close();
        Find("BackToProjects").AsButton().Invoke();
        Assert.Equal("Fern", Find("ProjectSearch").AsTextBox().Text);
        Assert.False(Find($"Gallery-{id}").IsOffscreen);
    }

    private static void OpenProfile(Window main)
    {
        var profile = main.FindFirstDescendant(cf => cf.ByAutomationId("ProfileButton"))!.AsButton();
        Assert.True(main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))?.IsOffscreen ?? true);
        profile.Invoke();
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))?.IsOffscreen == false,
            TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void DesignerCanOpenRevisionFromFeedbackAndSeeCurrentSource()
    {
        using var session = new StudioHubAppSession(false, path =>
        {
            System.IO.File.WriteAllText(path, "[]");
            using var store = TestAccounts.Open(path);
            var admin = TestAccounts.Find("admin@studiohub.example");
            var p = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Brief", "", [new("A.txt", "6 m"u8.ToArray())], null, null);
            var draft = store.ProposeBriefChange(p.Id, "Wider", "Updated", null, [new("B.txt", "6.5 m"u8.ToArray())], admin);
            store.ConfirmBriefVersion(p.Id, draft.Id, admin);
            store.Assign(p.Id, "Mariam", [], DemoStore.CairoToday().AddDays(2));
            store.SubmitFinal(p.Id, "Mariam", [new("layout.txt", [65])]);
            store.DecideFinal(p.Id, 1, ReviewDecision.ChangesRequested, "Move desk right");
        });
        session.SignIn("designer@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByName("Move desk right")));
        main.FindFirstDescendant(cf => cf.ByName("Submit revision"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("GateAddFinalFiles5"))
            is { } add && !add.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
        Assert.Equal("6.5 m", main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerExcerpt"))!.Name);
    }

    [Fact]
    public void AssignedCreativeCanPreviewLatestLayoutAndApproveWithoutProjectAccess()
    {
        using var session = new StudioHubAppSession(false, path =>
        {
            System.IO.File.WriteAllText(path, "[]");
            using var store = TestAccounts.Open(path);
            var reviewer = TestAccounts.Find("creative@studiohub.example");
            var project = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
            store.Assign(project.Id, "Mariam", [], DemoStore.CairoToday().AddDays(2), reviewerId: reviewer.PersonId);
            store.SubmitFinal(project.Id, "Mariam", [new("first.txt", "desk left"u8.ToArray())]);
            store.DecideFinal(project.Id, 1, ReviewDecision.ChangesRequested, "Move right");
            store.SubmitFinal(project.Id, "Mariam", [new("next.txt", "desk right"u8.ToArray())]);
        });
        session.SignIn("creative@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        var button = main.FindFirstDescendant(cf => cf.ByAutomationId("PrioritiesRow0"))!.AsButton();
        Assert.Contains("Fern Hall", button.Name);
        button.Invoke();
        var review = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title.StartsWith("Final review")), TimeSpan.FromSeconds(5)).Result!;
        Assert.True(Retry.WhileFalse(() => review.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))
            .Any(t => t.AsTextBox().Text == "desk right"), TimeSpan.FromSeconds(5)).Result);
        Assert.Contains(review.FindAllDescendants(), item => item.Name?.Contains("Move right") == true);
        review.FindFirstDescendant(cf => cf.ByName("Approve"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => main.ModalWindows.Length == 0, TimeSpan.FromSeconds(5)).Result);
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("PrioritiesRow0")));
        Assert.True(main.FindFirstDescendant(cf => cf.ByAutomationId("UnreadPopup"))?.Properties.IsOffscreen.Value ?? true);
    }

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
        var main = session.WaitForWindow("Briefcase — Developer");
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
        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("staff@example.com", "temporary1234");
        var staffWindow = session.WaitForWindow("Briefcase");
        Assert.NotNull(staffWindow.FindFirstDescendant(cf => cf.ByAutomationId("AgenciesNav")));
        OpenProfile(staffWindow);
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
        var login = session.WaitForWindow("Briefcase — Sign in");
        session.SignIn("owner@example.com", "temporary1234");
        var prompt = Retry.WhileNull(() => login.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Secure your account"), TimeSpan.FromSeconds(8)).Result!;
        foreach (var id in new[] { "OwnerPassword", "OwnerConfirmation" })
        {
            prompt.FindFirstDescendant(cf => cf.ByAutomationId(id))!.Focus();
            FlaUI.Core.Input.Keyboard.Type("updatedpassword123");
        }
        prompt.FindFirstDescendant(cf => cf.ByName("Save and sign in"))!.AsButton().Invoke();
        var main = session.WaitForWindow("Briefcase — Developer");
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
        OpenProfile(main);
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
        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.WaitForWindow("Briefcase — Sign in");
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
        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("TeamCheckupsNav"))!.AsButton().Invoke();
        var requests = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Team checkpoints"), TimeSpan.FromSeconds(8)).Result!;
        requests.FindFirstDescendant(cf => cf.ByName("Send request"))!.AsButton().Invoke();
        Assert.NotNull(Retry.WhileNull(() => requests.FindFirstDescendant(cf => cf.ByName("Progress checkpoint")),
            TimeSpan.FromSeconds(5)).Result);
        requests.Close();
        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("aliaa@studiohub.example", "TDB_123@");
        main = session.WaitForWindow("Briefcase");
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
        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("TeamNav"))!.AsRadioButton().IsChecked = true;
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByName("Save changes")));
        foreach (string label in new[] { "Add member", "Edit account", "Delete member", "Accounts & leaders", "Reset password" })
            Assert.Null(main.FindFirstDescendant(cf => cf.ByName(label)));
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("AccountsButton")));
        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("bassem@studiohub.example", "TDB_123@");
        main = session.WaitForWindow("Briefcase");
        var teamCheckups = Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId("TeamCheckupsNav")),
            TimeSpan.FromSeconds(5)).Result!;
        teamCheckups.AsButton().Invoke();
        Assert.NotNull(Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(dialog =>
            dialog.Title == "Team checkpoints"), TimeSpan.FromSeconds(8)).Result);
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
        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav"))!.AsRadioButton().IsChecked = true;
        Window Dialog(Window owner, string title) => Retry.WhileNull(() =>
            owner.ModalWindows.FirstOrDefault(dialog => dialog.Title.StartsWith(title)), TimeSpan.FromSeconds(8)).Result!;
        var report = main;
        Assert.NotNull(Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind")), TimeSpan.FromSeconds(8)).Result);
        Assert.Empty(main.ModalWindows);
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
        main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNav"))!.AsRadioButton().IsChecked = true;
    }

    [Fact]
    public void AdminReports_OpensAgencyProjectsAndSwitchesToTeam()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav"))!.AsRadioButton().IsChecked = true;
        var report = main;
        Assert.NotNull(Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind")), TimeSpan.FromSeconds(8)).Result);
        Assert.Empty(main.ModalWindows);
        AutomationElement Find(string name) => Retry.WhileNull(() =>
            report.FindFirstDescendant(cf => cf.ByName(name)), TimeSpan.FromSeconds(4)).Result!;
        Assert.NotNull(Find("New projects"));
        Find("All projects").AsButton().Invoke();
        Assert.NotNull(Find("Project ID"));
        Find("Back to overview").AsButton().Invoke();
        report.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind"))!.AsComboBox().Select(1);
        Assert.NotNull(Find("Lead deliveries"));
        main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNav"))!.AsRadioButton().IsChecked = true;
    }

    [Fact]
    public void AdminCanAddAnAgencyUsingOnlyItsName()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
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
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string id) => main.FindFirstDescendant(cf => cf.ByAutomationId(id))!;
        Find("ActiveProjectsRow0").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("BackToProjects") is { } back &&
            !back.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
        Find("OpenOverviewBrief").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("BriefGroup").Patterns.SelectionItem.Pattern.IsSelected.Value,
            TimeSpan.FromSeconds(5)).Success);
        Find("BackToProjects").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("Gallery-SH-003") is { } grid &&
            !grid.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void DesignerHome_OpensAssistantForFeaturedAssignment()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("designer@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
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
        var main = session.WaitForWindow("Briefcase");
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
        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav"))!.AsRadioButton().IsChecked = true;
        Window WaitForDialog(string title) => Retry.WhileNull(() =>
            main.ModalWindows.FirstOrDefault(dialog => dialog.Title.StartsWith(title, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(8)).Result ?? throw new InvalidOperationException(
                $"Dialog {title} did not open. {main.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"))?.Name}");
        var report = main;
        Assert.NotNull(Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind")), TimeSpan.FromSeconds(8)).Result);
        Assert.Empty(main.ModalWindows);
        Assert.NotNull(report.FindFirstDescendant(cf => cf.ByName("Run report")));
        foreach (var id in new[] { "QuickCollections", "QuickOutstanding", "QuickFinancialSummary" })
            Assert.NotNull(report.FindFirstDescendant(cf => cf.ByAutomationId(id)));
        report.FindFirstDescendant(cf => cf.ByAutomationId("QuickCollections"))!.AsButton().Invoke();
        var save = Retry.WhileNull(() => report.ModalWindows.FirstOrDefault(w => w.Title.StartsWith("Export Collections")),
            TimeSpan.FromSeconds(6)).Result!;
        Assert.NotNull(save);
        save.Close();
        Assert.True(Retry.WhileFalse(() => report.ModalWindows.Length == 0, TimeSpan.FromSeconds(5)).Success);
        Assert.Equal("Collections", report.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind"))!.AsComboBox().SelectedItem!.Name);
        main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNav"))!.AsRadioButton().IsChecked = true;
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
        var login = session.WaitForWindow("Briefcase — Sign in");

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

        var main = session.WaitForWindow("Briefcase");
        OpenProfile(main);
        var sessionName = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionName"))!;
        var sessionRole = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionRole"))!;
        Assert.Equal("Ziad", sessionName.Name);
        Assert.Equal("Admin", sessionRole.Name);
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProfileButton"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("SessionName"))?.IsOffscreen ?? true, TimeSpan.FromSeconds(3)).Success);

        var pageTitle = main.FindFirstDescendant(cf => cf.ByAutomationId("PageTitle"))!;

        Assert.False(main.FindFirstDescendant(cf => cf.ByAutomationId("HomeNew"))!.Properties.IsOffscreen.Value);
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsNav"))!.AsRadioButton().IsChecked = true;
        main.FindFirstDescendant(cf => cf.ByAutomationId("UnassignedNav"))!.AsRadioButton().IsChecked = true;
        Retry.WhileFalse(() => pageTitle.Name == "Unassigned Projects", TimeSpan.FromSeconds(5));
        Assert.Equal("Unassigned Projects", pageTitle.Name);

        main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsNav"))!.AsRadioButton().IsChecked = true;
        Retry.WhileFalse(() => pageTitle.Name == "Projects", TimeSpan.FromSeconds(5));
        Assert.Equal("Projects", pageTitle.Name);

        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        var loginAgain = session.WaitForWindow("Briefcase — Sign in");
        Assert.NotNull(loginAgain);
    }

    [Fact]
    public void DesignerSignIn_ShowsDesignerWorkspaceAndHidesAdminViews()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("designer@studiohub.example");

        var main = session.WaitForWindow("Briefcase");
        OpenProfile(main);
        var sessionName = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionName"))!;
        var sessionRole = main.FindFirstDescendant(cf => cf.ByAutomationId("SessionRole"))!;
        Assert.Equal("Mariam", sessionName.Name);
        Assert.Equal("Designer", sessionRole.Name);
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProfileButton"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("SessionName"))?.IsOffscreen ?? true, TimeSpan.FromSeconds(3)).Success);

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

        var main = session.WaitForWindow("Briefcase");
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

        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsNav"))!.AsRadioButton().IsChecked = true;
        main.FindFirstDescendant(cf => cf.ByAutomationId("Gallery-SH-003"))!.AsButton().Invoke();
        main.FindFirstDescendant(cf => cf.ByAutomationId("BriefGroup"))!.Patterns.SelectionItem.Pattern.Select();
        var briefHistoryTab = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefHistoryPanel"))!;
        briefHistoryTab.Patterns.SelectionItem.Pattern.Select();

        var expander = main.FindFirstDescendant(cf => cf.ByAutomationId("ProposeBriefChangeExpander"))!;
        expander.Patterns.ExpandCollapse.Pattern.Expand();

        var changeSummary = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefChangeSummaryBox"))!.AsTextBox();
        var revisedSummary = main.FindFirstDescendant(cf => cf.ByAutomationId("BriefRevisedSummaryBox"))!.AsTextBox();
        changeSummary.Text = "Updated entrance width to 4.0m";
        Assert.Contains("Updated entrance width to 4.0m", revisedSummary.Text);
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
        var employeeWindow = session.WaitForWindow("Briefcase");
        var popup = Retry.WhileNull(() => employeeWindow.ModalWindows.FirstOrDefault(w => w.Title == "Missing departure"),
            TimeSpan.FromSeconds(8)).Result;
        Assert.NotNull(popup);
        popup.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))!.AsTextBox().Text = "6:30 PM";
        popup.FindFirstDescendant(cf => cf.ByName("Submit"))!.AsButton().Invoke();
        var main = session.WaitForWindow("Briefcase");
        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("admin@studiohub.example");
        main = session.WaitForWindow("Briefcase");
        OpenProfile(main);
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

        var main = session.WaitForWindow("Briefcase");
        var myDayNav = main.FindFirstDescendant(cf => cf.ByAutomationId("MyDayNav"))!;
        Assert.False(myDayNav.Properties.IsOffscreen.ValueOrDefault);

        OpenProfile(main);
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

        var adminMain = session.WaitForWindow("Briefcase");
        adminMain.FindFirstDescendant(cf => cf.ByAutomationId("MyDayNav"))!.AsRadioButton().IsChecked = true;

        var pageTitle = adminMain.FindFirstDescendant(cf => cf.ByAutomationId("PageTitle"))!;
        Retry.WhileFalse(() => pageTitle.Name == "Studio Agenda", TimeSpan.FromSeconds(5));
        Assert.Equal("Studio Agenda", pageTitle.Name);

        var personFilter = adminMain.FindFirstDescendant(cf => cf.ByAutomationId("AgendaPersonFilter"));
        Assert.NotNull(personFilter);
        Assert.False(personFilter!.Properties.IsOffscreen.ValueOrDefault);
    }
}



