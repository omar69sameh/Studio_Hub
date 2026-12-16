using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace StudioHub;

public partial class MainWindow
{
    private sealed record AccountRow(DemoAccount Account, string Role, string Leader, string DirectReports)
    {
        public string Name => Account.Name;
        public string Email => Account.Email;
    }

    private PasswordBox PasswordField(Panel panel, string label) =>
        FormField(panel, label, new PasswordBox { MaxLength = 128, Padding = new Thickness(10, 8, 10, 8) });

    private void ChangeOwnPassword(object sender, RoutedEventArgs e) =>
        WorkspaceForm(this, "Change password", panel =>
        {
            var current = PasswordField(panel, "Current password");
            var replacement = PasswordField(panel, "New password");
            var confirmation = PasswordField(panel, "Repeat new password");
            return () =>
            {
                if (replacement.Password != confirmation.Password)
                    throw new ArgumentException("The new passwords must match.");
                store.ChangePassword(account, current.Password, replacement.Password);
                StatusText.Text = "Password changed.";
            };
        });

    private void OpenTeamAccounts(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (account.Role != DemoRole.Admin)
            throw new ArgumentException("Only Admin can manage team accounts.");

        var window = WorkspaceWindow("Accounts and leaders", 990, 620);
        var layout = new DockPanel { Margin = new Thickness(22) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Accounts and leaders", Style = (Style)FindResource("SectionTitle") });
        var actions = new WrapPanel();
        header.Children.Add(actions);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        header.Children.Add(feedback);
        var grid = new DataGrid();
        layout.Children.Add(grid);
        window.Content = layout;

        void Column(string title, string path, double weight) => grid.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(path), Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
            ElementStyle = (Style)FindResource("TableText")
        });
        Column("Name", nameof(AccountRow.Name), 1);
        Column("Sign-in email", nameof(AccountRow.Email), 2.3);
        Column("Role", nameof(AccountRow.Role), 1.4);
        Column("Reports to", nameof(AccountRow.Leader), 1);
        Column("Direct reports", nameof(AccountRow.DirectReports), 1.4);

        void Refresh()
        {
            string? selectedId = (grid.SelectedItem as AccountRow)?.Account.PersonId;
            var rows = store.Accounts.Select(member =>
            {
                var leader = store.LeadershipFor(member.PersonId);
                var supervisor = store.SupervisorOf(member.PersonId);
                return new AccountRow(member, leader is null ? member.RoleLabel : "Design team leader",
                    supervisor is null ? "" : store.PersonName(supervisor.PersonId),
                    leader is null ? "" : string.Join(", ", leader.MemberIds.Select(store.PersonName)));
            }).ToArray();
            grid.ItemsSource = rows;
            grid.SelectedItem = rows.FirstOrDefault(row => row.Account.PersonId == selectedId);
        }

        void ActionButton(string label, Action execute, Func<DemoAccount, bool>? available = null)
        {
            var button = WorkspaceButton(label);
            actions.Children.Add(button);
            if (available is not null)
            {
                button.IsEnabled = false;
                grid.SelectionChanged += (_, _) => button.IsEnabled = grid.SelectedItem is AccountRow row && available(row.Account);
            }
            button.Click += (_, _) =>
            {
                try { feedback.Text = ""; execute(); Refresh(); }
                catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
                { feedback.Text = error.Message; }
            };
        }

        DemoAccount Selected() => (grid.SelectedItem as AccountRow)?.Account ?? throw new ArgumentException("Select a member.");
        ActionButton("Add member", () => WorkspaceForm(window, "Add team member", panel =>
        {
            var name = FormText(panel, "Name");
            var email = FormText(panel, "Sign-in email");
            var role = FormSelect(panel, "Role", new[] { DemoRole.Designer, DemoRole.Creative, DemoRole.Accountant, DemoRole.Admin, DemoRole.Reviewer });
            var password = PasswordField(panel, "Initial password");
            AutomationProperties.SetAutomationId(name, "NewMemberName");
            AutomationProperties.SetAutomationId(email, "NewMemberEmail");
            AutomationProperties.SetAutomationId(password, "NewMemberPassword");
            return () => store.AddAccount(account, name.Text, email.Text, (DemoRole)role.SelectedItem, password.Password);
        }));
        ActionButton("Set leader & direct reports", () =>
        {
            var selected = Selected();
            WorkspaceForm(window, $"Team leader · {selected.Name}", panel =>
            {
                var current = store.LeadershipFor(selected.PersonId);
                var directReports = FormField(panel, "Direct reports", new ListBox
                {
                    SelectionMode = SelectionMode.Multiple, DisplayMemberPath = nameof(DemoAccount.Name), MaxHeight = 280,
                    ItemsSource = store.Accounts.Where(member => member.Role == DemoRole.Designer && member.PersonId != selected.PersonId).ToArray()
                });
                AutomationProperties.SetName(directReports, "Direct reports");
                foreach (DemoAccount member in directReports.Items)
                    if (current?.MemberIds.Contains(member.PersonId) == true)
                        directReports.SelectedItems.Add(member);
                return () => store.SetTeamLeader(account, selected.PersonId,
                    directReports.SelectedItems.Cast<DemoAccount>().Select(member => member.PersonId));
            });
        }, member => member.Role == DemoRole.Designer);
        ActionButton("Remove leader role", () =>
        {
            var selected = Selected();
            if (MessageBox.Show(window, $"Remove {selected.Name} as team leader and clear their direct reports?",
                "Remove leader role", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                store.SetTeamLeader(account, selected.PersonId, null);
        }, member => store.LeadershipFor(member.PersonId) is not null);
        ActionButton("Reset password", () =>
        {
            var selected = Selected();
            WorkspaceForm(window, $"Reset password · {selected.Name}", panel =>
            {
                var password = PasswordField(panel, "New password");
                return () => store.ResetPassword(account, selected.PersonId, password.Password);
            });
        }, _ => true);
        ActionButton("Delete member", () =>
        {
            var selected = Selected();
            if (MessageBox.Show(window, $"Delete {selected.Name}'s sign-in and team leadership links? Project history will be retained.",
                "Delete team member", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                store.RemoveAccount(account, selected.PersonId);
        }, member => member.PersonId != account.PersonId);
        Refresh();
        window.ShowDialog();
        LoadTeamProfiles();
        LoadAssignmentProject();
        return "";
    });

    private sealed record TeamCheckupTarget(string MemberId, string ProjectId, string Label)
    {
        public override string ToString() => Label;
    }

    private void OpenTeamCheckups(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (!store.IsTeamLeader(account))
            throw new ArgumentException("Only a team leader can request team check-ups.");
        var window = WorkspaceWindow("Team check-ups", 830, 600);
        var layout = new DockPanel { Margin = new Thickness(20) };
        window.Content = layout;
        var reports = store.DirectReports(account);
        var targets = reports.Where(member => store.CanSelectPerson(member.PersonId, TeamRole.Design))
            .SelectMany(member => store.Projects.Where(project => project.DeliveredOn is null && project.IsDesignAvailableTo(member.Name))
                .Select(project => new TeamCheckupTarget(member.PersonId, project.Id, $"{member.Name} · {project.Title} · {project.Id}")))
            .OrderBy(target => target.Label).ToArray();

        var header = new StackPanel();
        var card = new Border { Style = (Style)FindResource("Card"), Child = header, Margin = new Thickness(0, 0, 0, 18) };
        DockPanel.SetDock(card, Dock.Top);
        layout.Children.Add(card);
        header.Children.Add(new TextBlock { Text = "Request a check-up", Style = (Style)FindResource("SectionTitle") });
        var fields = new DockPanel();
        header.Children.Add(fields);
        var dates = new StackPanel { Width = 175, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(dates, Dock.Right);
        fields.Children.Add(dates);
        var people = new StackPanel();
        fields.Children.Add(people);
        var target = FormSelect(people, "Designer and project", targets);
        var due = FormDate(dates, "Due", DemoStore.CairoToday());
        due.DisplayDateStart = DemoStore.CairoToday().ToDateTime(TimeOnly.MinValue);
        var instructions = FormText(header, "What should they send? (optional)");
        var actions = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        header.Children.Add(actions);
        var request = WorkspaceButton("Send request");
        request.Style = (Style)FindResource("Primary");
        request.IsEnabled = targets.Length > 0;
        actions.Children.Add(request);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(feedback);
        if (targets.Length == 0)
        {
            fields.Visibility = instructions.Visibility = Visibility.Collapsed;
            header.Children.OfType<Label>().Single().Visibility = Visibility.Collapsed;
            feedback.Text = "Your team has no open design assignments.";
        }

        var historyTitle = new TextBlock { Text = "Sent requests", Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(historyTitle, Dock.Top);
        layout.Children.Add(historyTitle);
        var list = new DataGrid();
        layout.Children.Add(list);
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
            if (target.SelectedItem is not TeamCheckupTarget selected) return;
            try
            {
                var date = RequiredDate(due);
                store.RequestTeamCheckup(account, selected.MemberId, selected.ProjectId, "Progress check-up", date, instructions.Text);
                instructions.Clear();
                feedback.Text = $"Sent to {store.PersonName(selected.MemberId)} · Due {Project.FormatDate(date)}";
                Refresh();
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            { feedback.Text = error.Message; }
        };
        Refresh();
        window.ShowDialog();
        return "";
    });
}
