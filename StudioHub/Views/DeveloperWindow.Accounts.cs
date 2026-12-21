using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

public partial class DeveloperWindow
{
    private sealed record AccountRow(DemoAccount Account, string EmployeeId, string Name, string Role, string Leader, string DirectReports, string Status)
    {
        public string Email => Account.Email;
    }

    private void AddMemberForm(Window window) => WorkspaceForm(window, "Add team member", panel =>
        {
            var name = FormText(panel, "Name");
            var email = FormText(panel, "Sign-in email");
            var role = FormSelect(panel, "Role", new[] { DemoRole.Designer, DemoRole.Creative, DemoRole.Accountant, DemoRole.Admin, DemoRole.Reviewer });
            var password = PasswordField(panel, "Initial password");
            AutomationProperties.SetAutomationId(name, "NewMemberName");
            AutomationProperties.SetAutomationId(email, "NewMemberEmail");
            AutomationProperties.SetAutomationId(password, "NewMemberPassword");
            return () => store.AddAccount(account, name.Text, email.Text, (DemoRole)role.SelectedItem, password.Password);
        });

    private void DeleteMemberForm(Window owner, string id)
    {
        if (MessageBox.Show(owner, $"Delete {store.PersonName(id)}'s sign-in and team leadership links? Project history will be retained.",
            "Delete team member", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            store.RemoveAccount(account, id);
    }

    private void InitializeAccounts()
    {
        store.RequireDeveloper(account);
        var window = this;
        var grid = AccountsGrid;
        var actions = MemberActions;
        var feedback = AccountFeedback;

        void Column(string title, string path, double weight) => grid.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(path), Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
            ElementStyle = (Style)FindResource("TableText")
        });
        Column("Employee ID", nameof(AccountRow.EmployeeId), 1);
        Column("Name", nameof(AccountRow.Name), 1);
        Column("Sign-in email", nameof(AccountRow.Email), 2.3);
        Column("Access", nameof(AccountRow.Status), 1.25);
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
                return new AccountRow(member, store.EmployeeId(member.PersonId), store.PersonName(member.PersonId), leader is null ? member.RoleLabel : "Design team leader",
                    supervisor is null ? "" : store.PersonName(supervisor.PersonId),
                    leader is null ? "" : string.Join(", ", leader.MemberIds.Select(store.PersonName)),
                    store.Suspended(member.PersonId) ? "Suspended" : store.NeedsPasswordChange(member) ? "Reset due" : "Active");
            }).ToArray();
            var leaders = rows.Count(row => store.LeadershipFor(row.Account.PersonId) != null);
            AccountSummary.Text = $"{rows.Length} {(rows.Length == 1 ? "account" : "accounts")}    ·    {leaders} {(leaders == 1 ? "team leader" : "team leaders")}";
            grid.ItemsSource = rows;
            grid.SelectedItem = rows.FirstOrDefault(row => row.Account.PersonId == selectedId);
        }

        void ActionButton(string label, Action execute, Func<DemoAccount, bool>? available = null)
        {
            var button = WorkspaceButton(label);
            if (label == "Add member")
            {
                button.Style = (Style)FindResource("Primary");
                AccountHeader.Children.Add(button);
            }
            else
            {
                if (label == "Delete member") button.Foreground = System.Windows.Media.Brushes.Firebrick;
                if (label == "Edit account") button.SetResourceReference(BackgroundProperty, "LinkMint");
                if (label == "Set leader & direct reports") button.SetResourceReference(BackgroundProperty, "LinkLilac");
                actions.Children.Add(button);
            }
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
        var permissions = WorkspaceButton("Roles and permissions");
        permissions.Click += Roles;
        AccountHeader.Children.Add(permissions);
        ActionButton("Add member", () => AddMemberForm(window));
        ActionButton("Edit account", () =>
        {
            var selected = Selected();
            WorkspaceForm(window, "Edit account", panel =>
            {
                var name = FormText(panel, "Display name", store.PersonName(selected.PersonId));
                name.MaxLength = 100;
                var email = FormText(panel, "Sign-in email", selected.Email);
                return () => store.EditMember(account, selected.PersonId, name.Text, email.Text);
            });
        }, _ => true);
        ActionButton("Preview access", () => PreviewAccess(Selected()), _ => true);
        ActionButton("Permissions", () => ManageAccess(window, Selected().PersonId), _ => true);
        ActionButton("Set leader & direct reports", () =>
        {
            var selected = Selected();
            WorkspaceForm(window, $"Team leader · {store.PersonName(selected.PersonId)}", panel =>
            {
                var current = store.LeadershipFor(selected.PersonId);
                var directReports = FormField(panel, "Direct reports", new ListBox
                {
                    SelectionMode = SelectionMode.Multiple, DisplayMemberPath = nameof(DemoAccount.Name), MaxHeight = 280,
                    ItemsSource = store.Accounts.Where(member => member.Role == DemoRole.Designer && member.PersonId != selected.PersonId)
                        .Select(member => member with { Name = store.PersonName(member.PersonId) }).ToArray()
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
            if (MessageBox.Show(window, $"Remove {store.PersonName(selected.PersonId)} as team leader and clear their direct reports?",
                "Remove leader role", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                store.SetTeamLeader(account, selected.PersonId, null);
        }, member => store.LeadershipFor(member.PersonId) is not null);
        ActionButton("Reset password", () =>
        {
            var selected = Selected();
            WorkspaceForm(window, $"Reset password · {store.PersonName(selected.PersonId)}", panel =>
            {
                var password = PasswordField(panel, "New password");
                return () => store.ResetPassword(account, selected.PersonId, password.Password);
            });
        }, _ => true);
        void LoginAction(string label, bool suspend, bool reset) => ActionButton(label, () =>
        {
            var id = Selected().PersonId;
            if (MessageBox.Show(this, $"{label} · {store.PersonName(id)}?", "Account access",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                store.SetLoginState(account, id, suspend, reset);
        }, member => reset ? !store.Suspended(member.PersonId) && !store.NeedsPasswordChange(member)
            : suspend != store.Suspended(member.PersonId));
        LoginAction("Suspend", true, false);
        LoginAction("Reactivate", false, false);
        LoginAction("Require password change", false, true);
        ActionButton("Delete member", () => DeleteMemberForm(window, Selected().PersonId), member => member.PersonId != account.PersonId);
        Refresh();
        reloadAccounts = Refresh;
    }

    private Action reloadAccounts = () => { };

}
