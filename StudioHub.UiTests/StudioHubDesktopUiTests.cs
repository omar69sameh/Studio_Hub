using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace StudioHub.UiTests;

public class StudioHubDesktopUiTests
{
    private static void OpenWorkspaceOverview(Window window)
    {
        foreach(var name in new[]{"Studio tools","Workspace overview"})
            Retry.WhileNull(()=>window.FindFirstDescendant(c=>c.ByName(name)
                .And(c.ByControlType(FlaUI.Core.Definitions.ControlType.Button))),TimeSpan.FromSeconds(12)).Result!.AsButton().Invoke();
        Assert.NotNull(Retry.WhileNull(()=>window.FindFirstDescendant(c=>c.ByName("Around the studio")),TimeSpan.FromSeconds(5)).Result);
    }

    [Fact]
    public void WeekOldDeliveryCanBeOpenedFromBothSearches()
    {
        const string title = "Archived pavilion";
        using var session = new StudioHubAppSession(false, path =>
        {
            var today = DemoStore.CairoToday();
            var sample = new Project("SH-222", title, "Agency", "Egypt", "Brief", "", today.AddDays(-20), [],
                Lead: "Mariam", DeliveredOn: today.AddDays(-7));
            System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new[] { sample },
                new System.Text.Json.JsonSerializerOptions { IgnoreReadOnlyProperties = true }));
        });
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        var timeout = TimeSpan.FromSeconds(6);
        AutomationElement Find(string id) => Retry.WhileNull(() =>
            main.FindFirstDescendant(cf => cf.ByAutomationId(id)), timeout).Result!;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        var query = Find("ProjectSearch").AsTextBox();
        void Hidden() => Assert.True(Retry.WhileFalse(() =>
            main.FindFirstDescendant(cf => cf.ByAutomationId("Gallery-SH-222")) == null, timeout).Success);
        Hidden();
        query.Text = title;
        Find("Gallery-SH-222").AsButton().Invoke();
        Assert.Contains("SH-222", Find("ProjectMeta").Name);
        Find("BackToProjects").AsButton().Invoke();
        Find("ProjectSearch").AsTextBox().Text = "";
        Hidden();
        Find("SearchButton").AsButton().Invoke();
        var dialog = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Search projects"), timeout).Result!;
        dialog.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))!.AsTextBox().Text = "SH-222";
        Assert.True(Retry.WhileFalse(() => dialog.FindFirstDescendant(cf => cf.ByAutomationId("ProjectSearchResults"))!
            .AsListBox().Items.Length == 1, timeout).Success);
        dialog.FindFirstDescendant(cf => cf.ByName("Open project"))!.AsButton().Invoke();
        Assert.Contains("SH-222", Find("ProjectMeta").Name);
        Find("BackToProjects").AsButton().Invoke();
        Hidden();
    }

    [Fact]
    public void AdminCanCancelDeleteAndRestoreProject()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var timeout = TimeSpan.FromSeconds(10);
        var main = Retry.WhileNull(() => session.App.GetAllTopLevelWindows(session.Automation)
            .FirstOrDefault(w => w.Title == "Briefcase"), timeout).Result!;
        AutomationElement Find(string id) => Retry.WhileNull(() =>
            main.FindFirstDescendant(cf => cf.ByAutomationId(id)), timeout).Result!;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        Find("Gallery-SH-003").AsButton().Invoke();
        void Delete(bool confirm)
        {
            Find("DeleteProjectButton").AsButton().Invoke();
            var prompt = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Delete project"), timeout).Result!;
            Assert.Contains(prompt.FindAllDescendants(), a => a.Name.Contains("SH-003"));
            prompt.FindFirstDescendant(cf => cf.ByAutomationId(confirm ? "6" : "7"))!.AsButton().Invoke();
            Assert.True(Retry.WhileFalse(() => main.ModalWindows.Length == 0, timeout).Success);
        }
        Delete(false);
        Delete(true);
        Find("DeletedProjectsButton").AsButton().Invoke();
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("Gallery-SH-003")));
        var restore = Retry.WhileNull(() => session.Automation.GetDesktop().FindFirstDescendant(cf =>
            cf.ByProcessId(session.App.ProcessId).And(cf.ByAutomationId("Restore-SH-003"))), timeout).Result!;
        restore.AsMenuItem().Invoke();
        Assert.NotNull(Find("Gallery-SH-003"));
    }

    [Theory]
    [InlineData(true, true, true, "TeamNav", "GateExportAttendanceWorkbook13")]
    [InlineData(false, true, true, "AccountingNav", "GateExportAttendanceWorkbook16")]
    [InlineData(false, false, true, "HomeNav", "AttendanceExportNav")]
    [InlineData(true, true, false, "TeamNav", null)]
    public void AttendanceExportHasOneDestination(bool team, bool finance, bool export, string page, string? expected)
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            var permissions = (team ? Permission.Team : Permission.None)
                | (finance ? Permission.Finance : Permission.None)
                | (export ? Permission.AttendanceExport : Permission.None);
            var member = TestAccounts.Find("admin@studiohub.example") with { CustomPermissions = permissions };
            var access = new TeamAccess([DemoStore.CreateCredential(member, TestAccounts.Password)], []);
            System.IO.File.WriteAllText(path+".accounts.json",System.Text.Json.JsonSerializer.Serialize(access));
        });
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        void Check(string nav, string? id)
        {
            var destination=Retry.WhileNull(()=>main.FindFirstDescendant(cf=>cf.ByAutomationId(nav)),TimeSpan.FromSeconds(8)).Result;
            Assert.NotNull(destination);
            destination.AsRadioButton().IsChecked=true;
            foreach (var button in new[]{"GateExportAttendanceWorkbook13","GateExportAttendanceWorkbook16","AttendanceExportNav"})
                Assert.Equal(id == button,main.FindFirstDescendant(cf=>cf.ByAutomationId(button)) is {IsOffscreen:false});
        }
        Check(page,expected);
        if (team && finance) Check("AccountingNav",null);
    }

    [Fact]
    public void PracticeSessionOffersTemporaryDesignerAndAdminSignIns()
    {
        using var session = new StudioHubAppSession(practice:true);
        var login = session.WaitForWindow("Briefcase — Sign in");
        Assert.Contains("TEST SESSION",login.Title);
        login.FindFirstDescendant(cf=>cf.ByAutomationId("SignInButton"))!.AsButton().Invoke();
        var main = session.WaitForWindow("Briefcase  |");
        var missing = Retry.WhileNull(()=>main.ModalWindows.FirstOrDefault(w=>w.Title=="Missing departure"),TimeSpan.FromSeconds(8)).Result!;
        Assert.NotNull(missing);
        missing.FindFirstDescendant(cf=>cf.ByAutomationId("DepartureHour"))!.AsComboBox().Select("6 PM");
        missing.FindFirstDescendant(cf=>cf.ByAutomationId("DepartureMinute"))!.AsComboBox().Select("35");
        missing.FindFirstDescendant(cf=>cf.ByName("Submit"))!.AsButton().Invoke();
        var panel = Retry.WhileNull(()=>main.ModalWindows.FirstOrDefault(w=>w.Title=="Daily progress"),TimeSpan.FromSeconds(6)).Result!;
        Assert.NotNull(panel.FindFirstDescendant(cf=>cf.ByName("Share start")));
        Assert.Contains("Practice pavilion",panel.FindFirstDescendant(cf=>cf.ByControlType(FlaUI.Core.Definitions.ControlType.ComboBox))!.AsComboBox().SelectedItem!.Name);
        panel.Close();
        OpenProfile(main);
        main.FindFirstDescendant(cf=>cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        login = session.WaitForWindow("Briefcase — Sign in");
        login.FindFirstDescendant(cf=>cf.ByAutomationId("TestRole"))!.AsComboBox().Select(1);
        login.FindFirstDescendant(cf=>cf.ByAutomationId("SignInButton"))!.AsButton().Invoke();
        main = session.WaitForWindow("Briefcase  |");
        OpenProfile(main);
        var pending = Retry.WhileNull(()=>main.FindFirstDescendant(cf=>cf.ByName("Review departures (1)")),TimeSpan.FromSeconds(5)).Result!;
        pending.AsButton().Invoke();
        var review = Retry.WhileNull(()=>main.ModalWindows.FirstOrDefault(w=>w.Title=="Review departure"),TimeSpan.FromSeconds(5)).Result!;
        Assert.Equal("6 PM",review.FindFirstDescendant(cf=>cf.ByAutomationId("DepartureHour"))!.AsComboBox().SelectedItem!.Name);
        Assert.Equal("35",review.FindFirstDescendant(cf=>cf.ByAutomationId("DepartureMinute"))!.AsComboBox().SelectedItem!.Name);
        review.FindFirstDescendant(cf=>cf.ByName("Approve"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>pending.Properties.IsOffscreen.ValueOrDefault,TimeSpan.FromSeconds(5)).Result);
        if (main.FindFirstDescendant(cf=>cf.ByAutomationId("SignOutButton"))?.IsOffscreen==false)
            main.FindFirstDescendant(cf=>cf.ByAutomationId("ProfileButton"))!.AsButton().Invoke();
        main.FindFirstDescendant(cf=>cf.ByAutomationId("TeamNav"))!.AsRadioButton().IsChecked=true;
        main.FindFirstDescendant(cf=>cf.ByAutomationId("TeamProgress"))!.AsButton().Invoke();
        var report = main;
        Assert.True(Retry.WhileFalse(()=>report.FindFirstDescendant(cf=>cf.ByName("Sample day"))!=null,TimeSpan.FromSeconds(5)).Success);
        Assert.NotNull(report.FindFirstDescendant(cf=>cf.ByName("No screenshots shared for this day.")));
        Assert.NotNull(report.FindFirstDescendant(cf=>cf.ByName("Worked so far")));
        report.FindFirstDescendant(cf=>cf.ByName("Sample day"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>report.FindFirstDescendant(cf=>cf.ByName("8h 45m")) != null,TimeSpan.FromSeconds(5)).Success);
        foreach (var label in new[]{"Hours worked","Overtime","Lateness","45m","15m"})
            Assert.NotNull(report.FindFirstDescendant(cf=>cf.ByName(label)));
        if (Environment.GetEnvironmentVariable("BRIEFCASE_DAILY_PREVIEW") is { } output)
        {
            Thread.Sleep(600);
            main.CaptureToFile(output);
        }
        report.FindFirstDescendant(cf=>cf.ByName("Idle"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>report.FindAllDescendants().Any(c=>c.Name?.Contains("12:30 PM – 12:45 PM")==true),TimeSpan.FromSeconds(5)).Success);
        report.FindFirstDescendant(cf=>cf.ByName("List"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>report.FindAllDescendants().Any(c=>c.Name?.Contains("render output signal")==true),TimeSpan.FromSeconds(5)).Success);
        var labels = report.FindAllDescendants().Select(c => c.Name ?? "").ToArray();
        foreach (var name in new[]{"3ds Max","Photoshop","D5 Render","render output signal"})
            Assert.Contains(labels,s=>s.Contains(name));
        report.FindFirstDescendant(cf=>cf.ByName("Timeline"))!.AsButton().Invoke();
        report.FindFirstDescendant(cf=>cf.ByName("Compare"))!.AsButton().Invoke();
        var compare=Retry.WhileNull(()=>main.ModalWindows.FirstOrDefault(w=>w.Title=="Practice pavilion"),TimeSpan.FromSeconds(5)).Result!;
        Assert.NotNull(compare);
        compare.Close();
        report.FindFirstDescendant(cf=>cf.ByName("Mark reviewed"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>report.FindAllDescendants().Any(c=>c.Name?.StartsWith("Reviewed by Ziad")==true),TimeSpan.FromSeconds(5)).Success);
        report.FindFirstDescendant(cf=>cf.ByName("Today"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>report.FindFirstDescendant(cf=>cf.ByName("Worked so far")) != null,TimeSpan.FromSeconds(5)).Success);
        main.Close();
    }

    [Fact]
    public void AdminProgressOpensOnlyFromTeamWithoutEnrollment()
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            var admin = TestAccounts.Find("admin@studiohub.example") with { FinanceViewer = true };
            var designer = TestAccounts.Find("designer@studiohub.example");
            var access = new TeamAccess([DemoStore.CreateCredential(admin, TestAccounts.Password),
                DemoStore.CreateCredential(designer, TestAccounts.Password)], []);
            System.IO.File.WriteAllText(path+".accounts.json",System.Text.Json.JsonSerializer.Serialize(access));
        });
        session.SignIn("admin@studiohub.example");
        var main = Retry.WhileNull(() => session.App.GetAllTopLevelWindows(session.Automation)
            .FirstOrDefault(w => w.Title == "Briefcase"), TimeSpan.FromSeconds(15)).Result!;
        foreach (var page in new[] { "Home", "Projects", "MyDay", "Accounting", "Reports", "Team" })
        {
            var nav = Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByAutomationId(page + "Nav")),
                TimeSpan.FromSeconds(4)).Result;
            Assert.True(nav != null, $"Missing {page} navigation");
            nav.AsRadioButton().IsChecked = true;
            var buttons = main.FindAllDescendants(cf => cf.ByName("Daily progress"))
                .Where(b => b.ControlType == FlaUI.Core.Definitions.ControlType.Button && !b.IsOffscreen);
            Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("ProgressButton")));
            if (page != "Team")
            {
                Assert.Empty(buttons);
                continue;
            }
            var button = Assert.Single(buttons);
            Assert.Equal("TeamProgress", button.AutomationId);
            button.AsButton().Invoke();
            var report = main;
            Assert.True(Retry.WhileFalse(()=>report.FindFirstDescendant(cf=>cf.ByName("Month"))!=null,TimeSpan.FromSeconds(5)).Success);
            Assert.NotNull(report.FindFirstDescendant(cf => cf.ByName("No screenshots shared for this day.")));
            report.FindFirstDescendant(cf => cf.ByName("Month"))!.AsButton().Invoke();
            Assert.NotNull(report.FindFirstDescendant(cf => cf.ByName("Daily breakdown")));
            report.FindFirstDescendant(cf=>cf.ByName("‹ Team"))!.AsButton().Invoke();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProgressTracksOnlyOnEnrolledWorkspaceAndOpensHistory(bool complete)
    {
        using var session = new StudioHubAppSession(true, path =>
        {
            var dev = new DemoAccount("dev@example.com", "Developer", DemoRole.Developer, DemoAccount.DeveloperId);
            var user = TestAccounts.Find("designer@studiohub.example");
            var access = new TeamAccess([DemoStore.CreateCredential(dev,"test pass"),DemoStore.CreateCredential(user, TestAccounts.Password),
                DemoStore.CreateCredential(TestAccounts.Find("admin@studiohub.example"), TestAccounts.Password)],[]);
            System.IO.File.WriteAllText(path+".accounts.json", System.Text.Json.JsonSerializer.Serialize(access));
            using var store = new DemoStore(path);
            var project=store.Create("Study", "Agency", "Egypt", false, "Design", "", [], null, null);
            store.Assign(project.Id,user.Name,[],DemoStore.CairoToday().AddDays(1));
            store.BeginSession(dev);
            store.ConfigureProgress(dev,true,5,30,StudioPolicy.Defaults,false);
            store.EndSession();
            store.BeginSession(user);
            store.AutoArrive(user);
            var day=store.ReadProgress(user,user.PersonId,DateOnly.FromDateTime(DateTime.Today));
            foreach (bool end in complete ? new[]{false,true} : new[]{false})
            {
                day.Shots.Add(new(DateTimeOffset.Now,project.Id,end,"Fictional",Guid.NewGuid()));
                store.SaveProgress(user,day,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
            }
            store.EndSession();
        });
        session.SignIn("designer@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        var dialog = Retry.WhileNull(()=>main.ModalWindows.FirstOrDefault(w=>w.Title=="Daily progress"), TimeSpan.FromSeconds(6)).Result!;
        Assert.NotNull(dialog);
        Assert.NotNull(dialog.FindFirstDescendant(cf=>cf.ByName("Pause tracking")));
        dialog.FindFirstDescendant(cf=>cf.ByName("My day & month"))!.AsButton().Invoke();
        var history=Retry.WhileNull(()=>dialog.ModalWindows.FirstOrDefault(w=>w.Title=="Daily progress"),TimeSpan.FromSeconds(6)).Result!;
        Assert.NotNull(history);
        Assert.NotNull(history.FindFirstDescendant(cf=>cf.ByName(complete ? "Compare" : "End · Missing")));
        Assert.Null(history.FindFirstDescendant(cf=>cf.ByName("Mark reviewed")));
        history.FindFirstDescendant(cf=>cf.ByName("Month"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>history.FindFirstDescendant(cf=>cf.ByName("Daily breakdown"))!=null,TimeSpan.FromSeconds(5)).Success);
        history.Close();
        dialog.Close();
        var indicator = main.FindFirstDescendant(cf=>cf.ByAutomationId("ProgressButton"))!;
        Assert.Contains("Progress on", indicator.Name);
        OpenProfile(main);
        main.FindFirstDescendant(cf=>cf.ByAutomationId("DepartureButton"))!.AsButton().Invoke();
        var wrap = Retry.WhileNull(()=>main.ModalWindows.FirstOrDefault(w=>w.Title=="Daily progress"),TimeSpan.FromSeconds(5)).Result!;
        Assert.Equal("Progress off", indicator.Name);
        Assert.Null(wrap.FindFirstDescendant(cf=>cf.ByName("Resume tracking")));
        if (!complete)
        {
            Assert.Null(wrap.FindFirstDescendant(cf=>cf.ByName("Continue to departure")));
            Assert.NotNull(wrap.FindFirstDescendant(cf=>cf.ByName("Share end & depart")));
            wrap.FindFirstDescendant(cf=>cf.ByName("Cancel departure"))!.AsButton().Invoke();
            Assert.True(Retry.WhileFalse(()=>main.ModalWindows.Length==0,TimeSpan.FromSeconds(5)).Success);
            Assert.True(main.FindFirstDescendant(cf=>cf.ByAutomationId("DepartureButton"))!.IsEnabled);
            return;
        }
        wrap.FindFirstDescendant(cf=>cf.ByName("Continue to departure"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>main.ModalWindows.Length==0,TimeSpan.FromSeconds(5)).Success);
        main.FindFirstDescendant(cf=>cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("designer@studiohub.example");
        var reopened = session.WaitForWindow("Briefcase");
        Assert.Equal("Progress off", reopened.FindFirstDescendant(cf=>cf.ByAutomationId("ProgressButton"))!.Name);
        Assert.Empty(reopened.ModalWindows);
        OpenProfile(reopened);
        reopened.FindFirstDescendant(cf=>cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("admin@studiohub.example");
        var manager = session.WaitForWindow("Briefcase");
        manager.FindFirstDescendant(cf=>cf.ByAutomationId("TeamNav"))!.AsRadioButton().IsChecked=true;
        manager.FindFirstDescendant(cf=>cf.ByAutomationId("TeamProgress"))!.AsButton().Invoke();
        var report = manager;
        Assert.True(Retry.WhileFalse(()=>report.FindFirstDescendant(cf=>cf.ByName("Compare"))!=null,TimeSpan.FromSeconds(5)).Success);
        Assert.NotNull(report.FindFirstDescendant(cf=>cf.ByName("Compare")));
        report.FindFirstDescendant(cf=>cf.ByName("Mark reviewed"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>report.FindAllDescendants().Any(c=>c.Name?.StartsWith("Reviewed by Ziad")==true),TimeSpan.FromSeconds(5)).Success);
        report.Close();
    }

    [Fact]
    public void BoardDragChangesLaneWithoutChangingDeadline()
    {
        var now = DemoStore.CairoToday();
        var next = now.AddDays(7-(int)now.DayOfWeek);
        using var session = new StudioHubAppSession(false, path =>
        {
            using var store = TestAccounts.Open(path);
            var id = store.Create("Board test", "BigBuzz", "Egypt", false, "Stand", "", [], "Brief", null).Id;
            store.Assign(id, "Mariam", [], next.AddDays(1));
            // An unapproved fee opens a separate confirmation dialog on a production move.
            store.ConfirmFee(id, TestAccounts.Find("admin@studiohub.example"), new(300, "EGP"));
        });
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string id) => Retry.WhileNull(() => main.FindFirstDescendant(cf=>cf.ByAutomationId(id)),
            TimeSpan.FromSeconds(4)).Result!;
        AutomationElement Card(DateOnly date, string label = "Final deadline") => Retry.WhileNull(() => main.FindAllDescendants(cf=>cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button))
            .FirstOrDefault(b=>b.Name.StartsWith($"Board test, {label},") && b.Name.Contains(Project.FormatDate(date))),TimeSpan.FromSeconds(4)).Result!;
        Find("MyDayNav").AsRadioButton().IsChecked = true;
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("AgendaWeekMode")));
        var source = Card(next.AddDays(1));
        Thread.Sleep(800);
        var target = main.FindFirstDescendant(cf => cf.ByName("In progress variations"));
        FlaUI.Core.Input.Mouse.Drag(source.GetClickablePoint(), target.GetClickablePoint());
        Assert.True(Retry.WhileFalse(() => Card(next.AddDays(1)).AutomationId.StartsWith("In progress variations"), TimeSpan.FromSeconds(4)).Success);
        Assert.Empty(main.ModalWindows);
        Find("BoardUndo").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Card(next.AddDays(1)).AutomationId.StartsWith("In progress projects"), TimeSpan.FromSeconds(4)).Success);
        void Complete(bool confirm)
        {
            var completed = main.FindFirstDescendant(cf => cf.ByName("Completed"));
            FlaUI.Core.Input.Mouse.Drag(Card(next.AddDays(1)).GetClickablePoint(), completed.GetClickablePoint());
            var prompt = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Complete project"),
                TimeSpan.FromSeconds(5)).Result!;
            Assert.NotNull(prompt);
            prompt.FindFirstDescendant(cf => cf.ByAutomationId(confirm ? "6" : "7"))!.AsButton().Invoke();
            Assert.True(Retry.WhileFalse(() => main.ModalWindows.Length == 0, TimeSpan.FromSeconds(5)).Success);
        }
        Complete(false);
        Assert.StartsWith("In progress projects", Card(next.AddDays(1)).AutomationId);
        Complete(true);
        Assert.True(Retry.WhileFalse(() => Card(next.AddDays(1), "Completed").AutomationId.StartsWith("Completed"), TimeSpan.FromSeconds(4)).Success);
        Find("BoardUndo").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Card(next.AddDays(1)).AutomationId.StartsWith("In progress projects"), TimeSpan.FromSeconds(4)).Success);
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
        var originalLane = deadline.AutomationId;
        Window OpenReschedule()
        {
            deadline.RightClick();
            Thread.Sleep(300);
            FlaUI.Core.Input.Keyboard.Press(FlaUI.Core.WindowsAPI.VirtualKeyShort.DOWN);
            FlaUI.Core.Input.Keyboard.Press(FlaUI.Core.WindowsAPI.VirtualKeyShort.RETURN);
            return Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Reschedule"),
                TimeSpan.FromSeconds(4)).Result!;
        }
        var move = OpenReschedule();
        move.FindFirstDescendant(cf => cf.ByName("Today")).AsButton().Invoke();
        move.FindFirstDescendant(cf => cf.ByName("Save date")).AsButton().Invoke();
        deadline = Retry.WhileNull(() => main.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button))
            .FirstOrDefault(b => b.Name.StartsWith("Fern Hall, Final deadline,") && b.Name.Contains(Project.FormatDate(DemoStore.CairoToday()))),
            TimeSpan.FromSeconds(5)).Result!;
        Assert.Equal(originalLane, deadline.AutomationId);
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
        Assert.Equal("Intake", Find("IntakeNav").Name);
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("NewProjectButton")));
        Assert.InRange(profile.BoundingRectangle.Top, top - 2, top + 2);
        Find("IntakeNav").AsRadioButton().IsChecked = true;
        Assert.True(Find("IntakeStep").AsRadioButton().IsChecked);
        Find("AssignmentStep").AsRadioButton().IsChecked = true;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        Find("IntakeNav").AsRadioButton().IsChecked = true;
        Assert.True(Find("IntakeStep").AsRadioButton().IsChecked);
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
    public void BriefPreviewOpensSavedSummaryWithOneSourceLink()
    {
        var analysis = new BriefAnalysis([new("A", "floor.txt", new(0), "Text", "Analyzed")], [], [], [], [], null);
        string id = "";
        using var session = new StudioHubAppSession(false, path =>
        {
            using var store = TestAccounts.Open(path);
            id = store.Create("Fern", "BigBuzz", "Egypt", false, "Entrance", "",
                [new("floor.txt", "6 m"u8.ToArray())], "Entrance width 6 m", null, analysis: analysis).Id;
        });
        session.SignIn("admin@studiohub.example");
        var timeout = TimeSpan.FromSeconds(8);
        var main = Retry.WhileNull(() => session.App.GetAllTopLevelWindows(session.Automation)
            .FirstOrDefault(w => w.Title == "Briefcase"), timeout).Result!;
        AutomationElement Find(string key) => Retry.WhileNull(() =>
            main.FindFirstDescendant(cf => cf.ByAutomationId(key)), timeout).Result!;
        Find("ProjectsNav").AsRadioButton().IsChecked = true;
        Find("Gallery-" + id).AsButton().Invoke();
        Find("OpenOverviewBrief").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("BriefGroup").Patterns.SelectionItem.Pattern.IsSelected.Value, timeout).Success);
        var files = Find("OriginalBriefTab").Patterns.ExpandCollapse.Pattern;
        Assert.Equal(FlaUI.Core.Definitions.ExpandCollapseState.Expanded, files.ExpandCollapseState.Value);
        Find("ProjectSummaryPanel").Patterns.ExpandCollapse.Pattern.Expand();
        Assert.Equal(FlaUI.Core.Definitions.ExpandCollapseState.Collapsed, files.ExpandCollapseState.Value);
        Assert.DoesNotContain(analysis.CoverageLabel, Find("ProjectSummaryStatus").Name);
        var sources = Find("ProjectAnalysisButton").AsButton();
        Assert.Contains("Open sources", sources.Name);
        sources.Invoke();
        var dialog = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Brief analysis"), timeout).Result!;
        Assert.Equal(analysis.CoverageLabel, dialog.FindFirstDescendant(cf => cf.ByAutomationId("CoverageTitle"))!.Name);
        dialog.Close();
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
        Assert.NotNull(Find("OverviewStatus"));
        Assert.Equal("View brief", Find("OpenOverviewBrief").Name);
        Assert.Null(main.FindFirstDescendant(cf => cf.ByName("See activity ↗")));
        Find("ActivityGroup").Patterns.SelectionItem.Pattern.Select();
        Assert.NotNull(Find("AdminUpdatesPanel"));
        Find("ProjectDetailsSection").Patterns.SelectionItem.Pattern.Select();
        if (Environment.GetEnvironmentVariable("BRIEFCASE_DETAILS_CAPTURE") is string output)
            main.CaptureToFile(output);
        Find("ProjectCheckpoints").Patterns.SelectionItem.Pattern.Select();
        Assert.NotNull(Find("AdminCheckupSection"));
        Find("ProjectDetailsSection").Patterns.SelectionItem.Pattern.Select();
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
        Assert.True(Retry.WhileFalse(() => main.FindFirstDescendant(cf => cf.ByAutomationId("FinalUpload"))
            is { } add && !add.Properties.IsOffscreen.Value, TimeSpan.FromSeconds(5)).Success);
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByAutomationId("DesignTask")));
        Assert.Equal("6.5 m", main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerExcerpt"))!.Name);
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByAutomationId("GateUseDesktopFinal6")));
        main.FindFirstDescendant(cf => cf.ByAutomationId("FinalUpload"))!.AsButton().Invoke();
        var menuItems = Retry.WhileNull(() =>
        {
            var items = session.Automation.GetDesktop().FindAllDescendants(cf => cf.ByProcessId(session.App.ProcessId)
                .And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.MenuItem)));
            return items.Length >= 2 ? items : null;
        }, TimeSpan.FromSeconds(5)).Result!;
        Assert.Contains(menuItems, item => item.Name == "Choose files…");
        Assert.Contains(menuItems, item => item.Name == "Choose folder…");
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
    public void DeveloperReviewsLocalProblemAndPreviewsAccess()
    {
        using var session=new StudioHubAppSession(true,path=>{
            var dev=new DemoAccount("dev@example.com","Developer",DemoRole.Developer,DemoAccount.DeveloperId);
            var member=TestAccounts.Find("admin@studiohub.example");
            var access=new TeamAccess([DemoStore.CreateCredential(dev,"private1234"),
                DemoStore.CreateCredential(member,TestAccounts.Password)],[]);
            System.IO.File.WriteAllText(path+".accounts.json",System.Text.Json.JsonSerializer.Serialize(access));
        });
        session.SignIn("admin@studiohub.example");
        var staff=session.WaitForWindow("Briefcase");
        Window Dialog(Window parent,string title)=>Retry.WhileNull(()=>parent.ModalWindows.FirstOrDefault(w=>w.Title==title),TimeSpan.FromSeconds(5)).Result!;
        AutomationElement Named(Window parent,string name)=>Retry.WhileNull(()=>parent.FindFirstDescendant(cf=>cf.ByName(name)),TimeSpan.FromSeconds(5)).Result!;
        OpenProfile(staff);
        Named(staff,"Report a problem").AsButton().Invoke();
        var form=Dialog(staff,"Report a problem");
        form.FindFirstDescendant(cf=>cf.ByAutomationId("IssueDescription"))!.AsTextBox().Text="Fictional problem";
        Named(form,"Submit report").AsButton().Invoke();
        Named(form,"Done").AsButton().Invoke();
        OpenProfile(staff);
        staff.FindFirstDescendant(cf=>cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("dev@example.com","private1234");
        var main=session.WaitForWindow("Briefcase — Developer");
        OpenWorkspaceOverview(main);
        void Page(string id)=>main.FindFirstDescendant(cf=>cf.ByAutomationId(id))!.AsRadioButton().Click();
        Assert.Null(main.FindFirstDescendant(cf => cf.ByName("Manage accounts")));
        var support = main.FindFirstDescendant(cf => cf.ByAutomationId("OverviewDiagnosticsNav"))!;
        Assert.NotNull(support.FindFirstDescendant(cf => cf.ByName("Needs attention")));
        support.AsButton().Invoke();
        Named(main,"View report").AsButton().Invoke();
        var details=Dialog(main,"Problem details");
        Assert.NotNull(Named(details,"Fictional problem"));
        details.Close();
        Named(main,"Investigating").AsButton().Invoke();
        Named(main,"Resolved").AsButton().Invoke();
        Assert.NotNull(Named(main,"Show resolved items"));
        Page("BackupsNav");
        Assert.NotNull(Named(main,"Verification history"));
        Page("AccountsButton");
        main.FindFirstDescendant(cf=>cf.ByAutomationId("AccountsGrid"))!.AsGrid().Rows[0].Select();
        Named(main,"Preview access").AsButton().Invoke();
        var preview=Dialog(main,"Preview access");
        Assert.NotNull(Named(preview,"✓   View all studio projects"));
        preview.Close();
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
        OpenWorkspaceOverview(main);
        Assert.Null(main.FindFirstDescendant(cf => cf.ByName("Roles and permissions")));
        main.FindFirstDescendant(cf => cf.ByAutomationId("AccountsButton"))!.AsRadioButton().Click();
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
        OpenWorkspaceOverview(main);
        Assert.Equal(FlaUI.Core.Definitions.WindowVisualState.Maximized, main.Patterns.Window.Pattern.WindowVisualState.Value);
        Assert.NotNull(main.FindFirstDescendant(cf=>cf.ByName("Around the studio")));
        if (Environment.GetEnvironmentVariable("BRIEFCASE_OVERVIEW_CAPTURE") is string path)
        {
            Thread.Sleep(650);
            main.CaptureToFile(path);
        }
        void Page(string id) => main.FindFirstDescendant(cf=>cf.ByAutomationId(id)).AsRadioButton().Click();
        Page("ActivityNav");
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
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("ArrivalButton")));
        var departure = main.FindFirstDescendant(cf => cf.ByAutomationId("DepartureButton"))!.AsButton();
        Assert.True(Retry.WhileTrue(() => !departure.IsEnabled, TimeSpan.FromSeconds(4)).Success);
        departure.Invoke();
        Assert.True(Retry.WhileTrue(() => departure.IsEnabled, TimeSpan.FromSeconds(4)).Success);
        foreach (var id in new[] { "AccountingNav", "HomeNew", "TeamNav", "IntakeNav", "ProjectsNav" })
            Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId(id)));
        main.FindFirstDescendant(cf => cf.ByAutomationId("ProfileButton")).AsButton().Invoke();
        Page("SystemNav");
        Assert.NotNull(main.FindFirstDescendant(cf=>cf.ByName("Sample projects")));
        var settings = main.FindFirstDescendant(cf=>cf.ByName("Studio preferences"))!;
        var start = settings.BoundingRectangle.Top;
        var bounds = main.FindFirstDescendant(cf=>cf.ByAutomationId("ToolsScroll"))!.BoundingRectangle;
        FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(bounds.Left+25,bounds.Top+100));
        FlaUI.Core.Input.Mouse.Scroll(-1);
        Assert.True(Retry.WhileFalse(()=>settings.BoundingRectangle.Top < start,TimeSpan.FromSeconds(3)).Success);
        Assert.InRange(start-settings.BoundingRectangle.Top, 1, 72);
        FlaUI.Core.Input.Mouse.Scroll(1);
        Assert.True(Retry.WhileFalse(()=>settings.BoundingRectangle.Top == start,TimeSpan.FromSeconds(3)).Success);
        Page("DiagnosticsNav");
        Assert.NotNull(main.FindFirstDescendant(cf=>cf.ByName("Recent errors")));
        Page("UpdatesNav");
        Assert.NotNull(main.FindFirstDescendant(cf=>cf.ByName("Release history")));
        Page("BackupsNav");
        Assert.NotNull(main.FindFirstDescendant(cf=>cf.ByName("Create backup")));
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
        session.SignIn("bassem@studiohub.example", DemoStore.LocalSeed.Password);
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
        session.SignIn("aliaa@studiohub.example", DemoStore.LocalSeed.Password);
        main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("MyCheckupsNav"))!.AsRadioButton().IsChecked = true;
        Assert.NotNull(Retry.WhileNull(() => main.FindFirstDescendant(cf => cf.ByName("1 to send")),
            TimeSpan.FromSeconds(5)).Result);
        Assert.False(main.FindFirstDescendant(cf => cf.ByAutomationId("SendCheckupButton"))!.Properties.IsOffscreen.Value);
        main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerNav"))!.AsRadioButton().IsChecked = true;
        Assert.True(main.FindFirstDescendant(cf => cf.ByAutomationId("DesignerCheckupPanel"))?.Properties.IsOffscreen.ValueOrDefault ?? true);
    }

    [Fact]
    public void DesignerCanChooseArabicWithoutChangingOriginal()
    {
        const string summary="Design a 6 x 4 m exhibition stand.\nArea: 24 m². Include a reception desk and a storage room.";
        using var session=new StudioHubAppSession(false,path=>
        {
            System.IO.File.WriteAllText(path,"[]");
            using var store=TestAccounts.Open(path);
            var p=store.Create("Translation sample","Agency","Egypt",false,"Brief","",[],summary,null);
            store.Assign(p.Id,"Mariam",[],DemoStore.CairoToday().AddDays(2));
        });
        session.SignIn("designer@studiohub.example");
        var main=session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf=>cf.ByAutomationId("DesignerNav"))!.AsRadioButton().IsChecked=true;
        var arabic=Retry.WhileNull(()=>main.FindFirstDescendant(cf=>cf.ByAutomationId("DesignerSummaryArabic")),TimeSpan.FromSeconds(5)).Result!;
        Assert.NotNull(arabic);
        var original=main.FindFirstDescendant(cf=>cf.ByAutomationId("DesignerSummary"))!.AsTextBox().Text;
        Assert.Equal(summary,original.ReplaceLineEndings("\n"));
        if(Environment.GetEnvironmentVariable("BRIEFCASE_LOCAL_TRANSLATION_TEST")!="1") return;
        arabic.AsButton().Invoke();
        var translation=Retry.WhileNull(()=>main.FindFirstDescendant(cf=>cf.ByAutomationId("DesignerSummaryTranslation")),TimeSpan.FromMinutes(3),TimeSpan.FromMilliseconds(500)).Result!;
        Assert.NotNull(translation);
        string result=translation.AsTextBox().Text;
        Assert.Matches("[ء-ي]",result);
        Assert.Contains("24",result);
        main.FindFirstDescendant(cf=>cf.ByAutomationId("DesignerSummaryOriginal"))!.AsButton().Invoke();
        Assert.True(Retry.WhileFalse(()=>main.FindFirstDescendant(cf=>cf.ByAutomationId("DesignerSummary"))?.AsTextBox().Text==original,TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void StudioAccountsCanSignInAndOpenTheirRoleTools()
    {
        using var session = new StudioHubAppSession(true, path => { using var seed = new DemoStore(path); });
        session.SignIn("rashidi@studiohub.example", DemoStore.LocalSeed.Password);
        var main = session.WaitForWindow("Briefcase");
        main.FindFirstDescendant(cf => cf.ByAutomationId("TeamNav"))!.AsRadioButton().IsChecked = true;
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByName("Save changes")));
        foreach (string label in new[] { "Add member", "Edit account", "Delete member", "Accounts & leaders", "Reset password" })
            Assert.Null(main.FindFirstDescendant(cf => cf.ByName(label)));
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("AccountsButton")));
        OpenProfile(main);
        main.FindFirstDescendant(cf => cf.ByAutomationId("SignOutButton"))!.AsButton().Invoke();
        session.SignIn("bassem@studiohub.example", DemoStore.LocalSeed.Password);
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
        session.SignIn("ziad@studiohub.example", DemoStore.LocalSeed.Password);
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
        var picker = report.FindFirstDescendant(cf => cf.ByAutomationId("ReportKind"))!.AsComboBox();
        Assert.Equal(new[] { "Agencies & clients", "Team performance" }, picker.Items.Select(item => item.Name).ToArray());
        AutomationElement? Person() => report.FindFirstDescendant(cf => cf.ByAutomationId("ReportPerson"));
        Assert.Null(Person());
        picker.Select(1);
        Assert.NotNull(Find("Lead deliveries"));
        Person()!.AsComboBox().Select(1);
        picker.Select(0);
        Assert.NotNull(Find("New projects"));
        Assert.Null(Person());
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
    public void AccountantCanSwitchReportsAndSelectPendingOrReadyInvoices()
    {
        using var session = new StudioHubAppSession(false, path =>
        {
            using var store = TestAccounts.Open(path);
            var admin = TestAccounts.Find("admin@studiohub.example")!;
            foreach (string client in new[] { "BigBuzz", "Target" })
            {
                var p = store.Create("Stand", client, "Egypt", false, "Brief", "", [], null, null,
                    assignment: new("Mariam", null, null), stage: new(DemoStore.CompletedLane, null, null));
                if (client == "Target") store.ConfirmFee(p.Id, admin, new(1000, "EGP"));
            }
        });
        session.SignIn("accountant@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        var timeout = TimeSpan.FromSeconds(6);
        AutomationElement Find(string id) => Retry.WhileNull(() =>
            main.FindFirstDescendant(cf => cf.ByAutomationId(id)), timeout).Result!;
        Find("ReportsNav").AsRadioButton().IsChecked = true;
        var picker = Find("ReportKind").AsComboBox();
        Assert.Equal(new[] { "Agencies & clients", "Team performance" }, picker.Items.Select(i => i.Name).ToArray());
        picker.Select(1);
        Assert.NotNull(Find("ReportPerson"));
        Assert.Null(main.FindFirstDescendant(cf => cf.ByName("Feedback & notes")));
        Find("AccountingNav").AsRadioButton().IsChecked = true;
        Find("MonthlyInvoiceButton").AsButton().Invoke();
        var dialog = Retry.WhileNull(() => main.ModalWindows.FirstOrDefault(w => w.Title == "Monthly agency invoice"), timeout).Result!;
        var choices = dialog.FindFirstDescendant(cf => cf.ByAutomationId("MonthlyInvoiceChoices"))!.AsComboBox();
        var issue = dialog.FindFirstDescendant(cf => cf.ByName("Issue invoice & save PDF"))!;
        var names = choices.Items.Select(i => i.Name).ToList();
        choices.Select(names.FindIndex(n => n.Contains("BigBuzz") && n.Contains("Awaiting fee approval")));
        Assert.False(issue.IsEnabled);
        choices.Select(names.FindIndex(n => n.Contains("Target") && n.Contains("EGP")));
        Assert.True(issue.IsEnabled);
        dialog.Close();
    }

    [Fact]
    public void Accountant_CanOpenFinanceRecords()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("accountant@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByAutomationId("ReportsNav")));
        Window WaitForDialog(string title) => Retry.WhileNull(() =>
            main.ModalWindows.FirstOrDefault(dialog => dialog.Title.StartsWith(title, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(8)).Result ?? throw new InvalidOperationException(
                $"Dialog {title} did not open. {main.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"))?.Name}");
        main.FindFirstDescendant(cf => cf.ByAutomationId("PrioritiesRow0"))!.AsButton().Invoke();
        var shortcut = WaitForDialog("Finance records");
        Assert.Contains("SH-002", shortcut.Title);
        shortcut.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("AccountingNav"))!.AsRadioButton().IsChecked = true;
        main.FindFirstDescendant(cf => cf.ByAutomationId("MonthlyInvoiceButton"))!.AsButton().Invoke();
        var monthly = WaitForDialog("Monthly agency invoice");
        Assert.NotNull(monthly.FindFirstDescendant(cf => cf.ByName("Issue invoice & save PDF")));
        monthly.Close();
        main.FindFirstDescendant(cf => cf.ByAutomationId("FinanceRecordsButton"))!.AsButton().Invoke();
        var records = WaitForDialog("Finance records");
        Assert.NotNull(records.FindFirstDescendant(cf => cf.ByName("Record transaction…")));
        records.Close();
        Assert.True(Retry.WhileFalse(() => main.ModalWindows.Length == 0, TimeSpan.FromSeconds(5)).Success);
        Assert.NotNull(main.FindFirstDescendant(cf => cf.ByAutomationId("BillingTask")));
        var payment = main.FindFirstDescendant(cf => cf.ByAutomationId("BillingPayment"))!;
        Assert.Equal("Record transaction…", payment.Name);
        payment.AsButton().Invoke();
        WaitForDialog("Record transaction").Close();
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
    public void AdminIntake_CanAssignAndJumpStraightToRevision()
    {
        using var session = new StudioHubAppSession();
        session.SignIn("admin@studiohub.example");
        var main = session.WaitForWindow("Briefcase");
        AutomationElement Find(string id) => main.FindFirstDescendant(cf => cf.ByAutomationId(id))!;
        Find("HomeNew").AsButton().Invoke();
        Find("IntakeNotesPanel").Patterns.ExpandCollapse.Pattern.Expand();
        Find("ProjectTitle").AsTextBox().Text = "Manual name";
        Find("BriefText").AsTextBox().Text = "Project: Automatic name\nAgency: BigBuzz\nRegion: Egypt\nDeadline: 2028-05-15";
        Assert.True(Retry.WhileFalse(() => Find("QuickSuggestion")?.IsOffscreen == false, TimeSpan.FromSeconds(6)).Success);
        Assert.Equal("Manual name", Find("ProjectTitle").AsTextBox().Text);
        Assert.Equal("BigBuzz", Find("ClientName").AsComboBox().SelectedItem!.Name);
        Assert.Equal("Egypt", Find("RegionBox").AsComboBox().SelectedItem!.Name);
        Assert.Null(Find("CreateProjectButton"));
        Assert.Null(Find("QuickReviewer"));
        Find("IntakeStatus").AsComboBox().Select("Completed");
        Assert.NotNull(Find("QuickLead"));
        Assert.Null(Find("CreateProjectButton"));
        Assert.Null(Find("QuickReviewer"));
        Find("IntakeStatus").AsComboBox().Select("In progress projects");
        Find("QuickLead").AsComboBox().Select(0);
        Find("QuickSuggestion").AsButton().Invoke();
        Find("IntakeFee").AsTextBox().Text = "2500";
        Find("CreateAssign").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("AssignmentBrief")?.IsOffscreen == false, TimeSpan.FromSeconds(6)).Success);
        Find("AssignmentBrief").AsButton().Invoke();
        Assert.True(Retry.WhileFalse(() => Find("ProposeBriefChangeExpander")?.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value.ToString() == "Expanded",
            TimeSpan.FromSeconds(6)).Success);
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

        main.FindFirstDescendant(cf => cf.ByAutomationId("IntakeStatus"))!.AsComboBox().Select("On hold");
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
        briefHistoryTab.Patterns.ExpandCollapse.Pattern.Expand();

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
        var hour = popup.FindFirstDescendant(cf => cf.ByAutomationId("DepartureHour"))!.AsComboBox();
        var minute = popup.FindFirstDescendant(cf => cf.ByAutomationId("DepartureMinute"))!.AsComboBox();
        Assert.False(popup.FindFirstDescendant(cf => cf.ByName("Submit"))!.IsEnabled);
        hour.Select("12 AM");
        Assert.True(Retry.WhileFalse(() => popup.FindAllDescendants().Any(c=>c.Name?.StartsWith("After midnight")==true), TimeSpan.FromSeconds(3)).Success);
        hour.Select("6 PM");
        minute.Select("30");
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
        hour = approval.FindFirstDescendant(cf => cf.ByAutomationId("DepartureHour"))!.AsComboBox();
        minute = approval.FindFirstDescendant(cf => cf.ByAutomationId("DepartureMinute"))!.AsComboBox();
        Assert.Equal("6 PM", hour.SelectedItem!.Name);
        Assert.Equal("30", minute.SelectedItem!.Name);
        hour.Select("7 PM");
        minute.Select("00");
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
        Assert.Null(main.FindFirstDescendant(cf => cf.ByAutomationId("ArrivalButton")));
        var departureBtn = main.FindFirstDescendant(cf => cf.ByAutomationId("DepartureButton"))!.AsButton();
        var statusText = main.FindFirstDescendant(cf => cf.ByAutomationId("AttendanceStatusText"))!;

        Assert.True(departureBtn.IsEnabled);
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



