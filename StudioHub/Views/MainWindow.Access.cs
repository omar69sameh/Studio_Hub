using static StudioHub.WorkspaceDialogs;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace StudioHub;

public partial class MainWindow
{
    private void ChangeOwnPassword(object sender, RoutedEventArgs e) =>
        ChangePasswordForm(this, store, account, () => StatusText.Text = "Password changed.");

    private void RefreshSessionName()
    {
        SessionName.Text = store.PersonName(account.PersonId);
        Initial.Text = SessionName.Text[..1];
    }

    private bool CanRequestFor(Project p) => p.DeliveredOn == null && p.Lead != null &&
        (account.Can(P.ScheduleCheckups) || store.DirectReports(account).Any(member => p.IsDesignAvailableTo(member.Name)));

    private static string[] ClockOptions() => Enumerable.Range(0, 48).Select(i =>
        new TimeOnly(i/2,i%2*30).ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    private static TimeOnly? ParseClock(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return TimeOnly.TryParseExact(text.Trim(), ["h:mm tt","hh:mm tt","HH:mm","H:mm"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var value)
            ? value : throw new ArgumentException("Enter a time like 4:30 PM.");
    }

    private void QuickCheckpoint(object sender, RoutedEventArgs e) =>
        RequestCheckpoint(sender == DetailCheckpoint ? ProjectsGrid.SelectedItem as Project : HomeCheckpoint.Tag as Project);

    private void OpenTeamCheckups(object sender, RoutedEventArgs e) => RequestCheckpoint(null, true);

    private void RequestCheckpoint(Project? initial, bool history = false) => TryAction(() =>
    {
        bool team = history || !account.Can(P.ScheduleCheckups);
        if (team && !store.IsTeamLeader(account)) throw new ArgumentException("Team leader access required.");
        var window = DialogWindow(this, history ? "Team checkpoints" : "Request checkpoint", history ? 800 : 560, history ? 690 : 565);
        var layout = new DockPanel { Margin = new Thickness(16) };
        window.Content = new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var reports = store.DirectReports(account);
        string[] Designers(Project p) => DemoStore.AssignedDesignNames(p).Distinct()
            .Where(name => !team || reports.Any(m => m.Name == name && store.CanSelectPerson(m.PersonId, TeamRole.Design)
                && p.IsDesignAvailableTo(name))).ToArray();
        var targets = store.Projects.Where(p => p.DeliveredOn == null && Designers(p).Length > 0)
            .OrderBy(p => p.Title).ToArray();

        var header = new StackPanel();
        var card = new Border { Style = (Style)FindResource("Card"), Child = header, Margin = new Thickness(0, 0, 0, 18) };
        DockPanel.SetDock(card, Dock.Top);
        layout.Children.Add(card);
        header.Children.Add(new TextBlock { Text = "Request a checkpoint", Style = (Style)FindResource("SectionTitle") });
        var target = FormSelect(header, "Project", targets);
        AutomationProperties.SetAutomationId(target, "RequestProject");
        target.IsTextSearchEnabled = true;
        TextSearch.SetTextPath(target, "Title");
        target.SelectedItem = initial == null ? (team || targets.Length == 1 ? targets.FirstOrDefault() : null)
            : targets.FirstOrDefault(p => p.Id == initial.Id);
        var designer = FormSelect(header, "Designer", Array.Empty<string>());
        var fields = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        header.Children.Add(fields);
        var dates = new StackPanel { Margin = new Thickness(0,0,8,0) };
        fields.Children.Add(dates);
        var clocks = new StackPanel();
        fields.Children.Add(clocks);
        var due = FormDate(dates, "Due", DemoStore.CairoToday());
        due.DisplayDateStart = DemoStore.CairoToday().ToDateTime(TimeOnly.MinValue);
        var clock = FormSelect(clocks, "Cairo time (optional)", ClockOptions());
        clock.IsEditable = true;
        clock.SelectedIndex = -1;
        var presets = new WrapPanel { Margin = new Thickness(0,8,0,0) };
        header.Children.Add(presets);
        foreach (var label in new[] { "In 1 hour", "Today", "Tomorrow" })
        {
            var preset = WorkspaceButton(label);
            preset.Click += (_,_) =>
            {
                var next = DemoStore.InCairo(DateTimeOffset.UtcNow.AddHours(1));
                due.Date = label == "In 1 hour" ? DateOnly.FromDateTime(next.DateTime) :
                    DemoStore.CairoToday().AddDays(label == "Tomorrow" ? 1 : 0);
                clock.Text = label == "In 1 hour" ? next.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) : "";
            };
            presets.Children.Add(preset);
        }
        var requestDetails = new StackPanel();
        header.Children.Add(requestDetails);
        var instructions = FormText(requestDetails, "What should they send? (optional)");
        var actions = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        header.Children.Add(actions);
        var request = WorkspaceButton("Send request");
        request.Style = (Style)FindResource("Primary");
        void SelectDesigner()
        {
            designer.ItemsSource = target.SelectedItem is Project project ? Designers(project) : Array.Empty<string>();
            designer.SelectedIndex = designer.Items.Count == 0 ? -1 : 0;
            request.IsEnabled = designer.SelectedItem != null;
        }
        target.SelectionChanged += (_,_) => SelectDesigner();
        SelectDesigner();
        var cancel = WorkspaceButton("Cancel");
        cancel.IsCancel = true;
        actions.Children.Add(cancel);
        actions.Children.Add(request);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(feedback);
        if (targets.Length == 0)
        {
            fields.Visibility = requestDetails.Visibility = Visibility.Collapsed;
            feedback.Text = "Your team has no open design assignments.";
        }

        var historyTitle = new TextBlock { Text = "Sent requests", Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(historyTitle, Dock.Top);
        if (history) layout.Children.Add(historyTitle);
        var list = new DataGrid();
        if (history) layout.Children.Add(list);
        void Column(string title, string path, double weight) => list.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(path), Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
            ElementStyle = (Style)FindResource("TableText")
        });
        Column("Designer", "Designer", 1);
        Column("Project", "Project", 2);
        Column("Requested work", "Work", 1.6);
        Column("Due", "DueLabel", 1);
        Column("Status", "Status", 1.3);
        void Refresh()
        {
            var names = reports.Select(member => member.Name).ToHashSet();
            var rows = store.Projects.SelectMany(project => DemoStore.CheckpointRows(project, DemoStore.CairoToday())
                    .Where(row => row.Checkpoint.RequestedById == account.PersonId && names.Contains(row.Designer))
                    .Select(row => new { row.Designer, Project = project.Title, row.DueLabel, row.Status, row.Checkpoint.Due,
                        Work = string.IsNullOrWhiteSpace(row.Checkpoint.Expected) ? row.Title : row.Checkpoint.Expected }))
                .OrderByDescending(row => row.Due).ToArray();
            list.ItemsSource = rows;
            historyTitle.Text = rows.Length == 0 ? "No requests sent yet" : "Sent requests";
            list.Visibility = VisibleWhen(rows.Length > 0);
        }
        request.Click += (_, _) =>
        {
            if (target.SelectedItem is not Project selected || designer.SelectedItem is not string name) return;
            try
            {
                var date = RequiredDate(due);
                var time = ParseClock(clock.Text);
                var now = DemoStore.InCairo(DateTimeOffset.UtcNow).DateTime;
                if (date < DateOnly.FromDateTime(now) || time.HasValue && date.ToDateTime(time.Value) <= now)
                    throw new ArgumentException("Choose a future deadline.");
                var saved = team
                    ? store.RequestTeamCheckup(account, reports.First(m => m.Name == name).PersonId, selected.Id,
                        "Progress checkpoint", date, instructions.Text, time)
                    : store.SaveCheckpoint(selected.Id, null, "Progress checkpoint", name, date, instructions.Text, time);
                instructions.Clear();
                feedback.Text = $"Sent to {name} · Due {saved.DueLabel}";
                if (!history) { window.DialogResult = true; return; }
                Refresh();
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            { feedback.Text = error.Message; }
        };
        Refresh();
        if (window.ShowDialog() == true)
        {
            if (HomeNav.IsChecked == true) LoadHome();
            else if (ProjectsNav.IsChecked == true) RefreshAssignmentProjects(initial?.Id);
            return feedback.Text;
        }
        return "";
    });
}
