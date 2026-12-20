using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

public partial class DeveloperWindow
{
    private void OpenSystem(object sender, RoutedEventArgs e)
    {
        store.RequireDeveloper(account);
        var window = DialogWindow(this, "Developer tools", 760, 690);
        var panel = new StackPanel { Margin = new Thickness(24) };
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        void Heading(string name) => panel.Children.Add(new TextBlock { Text = name, Style = (Style)FindResource("SectionTitle"),
            Margin = new Thickness(0, 12, 0, 4) });
        TextBlock Note(string text)
        {
            var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("MutedText") };
            panel.Children.Add(note);
            return note;
        }
        void Command(Panel parent, string label, Func<string> run)
        {
            var button = WorkspaceButton(label);
            button.Click += (_, _) =>
            {
                try
                {
                    store.RequireDeveloper(account);
                    feedback.Text = run();
                }
                catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
                    or InvalidDataException or System.ComponentModel.Win32Exception)
                { MessageBox.Show(window, error.Message, label, MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            parent.Children.Add(button);
        }

        Heading("System health");
        var health = Note(store.Health(account));
        var tools = new WrapPanel();
        panel.Children.Add(tools);
        Command(tools, "Refresh", () => { health.Text = store.Health(account); return ""; });
        Command(tools, "Roles and permissions", () =>
        {
            ManageAccess(window);
            return "";
        });

        Heading("Studio settings");
        var interval = FormText(panel, "Check for notifications every (seconds)", store.Settings.AlertSeconds.ToString());
        var sound = new CheckBox { Content = "Play a sound for new notifications", IsChecked = store.Settings.Sound,
            Margin = new Thickness(0, 10, 0, 4) };
        panel.Children.Add(sound);
        Command(panel, "Save settings", () =>
        {
            if (!int.TryParse(interval.Text, out int seconds)) throw new ArgumentException("Enter a number of seconds.");
            store.SaveSettings(account, new(seconds, sound.IsChecked == true));
            return "Studio settings saved.";
        });

        Heading("Backups");
        Note("Backups include projects, files, financial and employee data, and account credentials. Store the ZIP in a private location.");
        var backups = new WrapPanel();
        panel.Children.Add(backups);
        Command(backups, "Create backup", () =>
        {
            var save = new SaveFileDialog { FileName = $"StudioHub-{DateTime.Now:yyyyMMdd-hhmmss-tt}.zip", Filter = "Briefcase backup|*.zip" };
            if (save.ShowDialog(window) != true) return "";
            store.CreateBackup(account, save.FileName);
            return $"Backup saved to {save.FileName}";
        });
        Command(backups, "Recover a copy", () =>
        {
            var open = new OpenFileDialog { Filter = "Briefcase backup|*.zip" };
            var destination = new OpenFolderDialog { Title = "Choose an empty folder for the recovered copy" };
            if (open.ShowDialog(window) != true || destination.ShowDialog(window) != true) return "";
            store.RecoverCopy(account, open.FileName, destination.FolderName);
            return "Backup extracted. The live workspace is unchanged.";
        });

        Heading("Application updates");
        Note($"Briefcase {typeof(App).Assembly.GetName().Version}  ·  Manual updates. Back up before installing.");
        Command(panel, "Select update installer…", () =>
        {
            var picker = new OpenFileDialog { Title = "Select a trusted Briefcase installer", Filter = "Windows Installer|*.msi" };
            if (picker.ShowDialog(window) != true) return "";
            if (!Path.GetExtension(picker.FileName).Equals(".msi", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a Windows Installer package.");
            WorkspaceForm(window, "Verify Briefcase update", form =>
            {
                form.Children.Add(new TextBlock { Text = picker.FileName, TextWrapping = TextWrapping.Wrap });
                var checksum = FormText(form, "SHA-256 from the trusted release publisher");
                return () =>
                {
                    using var file = File.OpenRead(picker.FileName);
                    var hash = Convert.ToHexString(SHA256.HashData(file));
                    if (!hash.Equals(checksum.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("The installer does not match the publisher's checksum.");
                    if (MessageBox.Show(window, $"Start Windows Installer for {picker.SafeFileName}? Only continue if you trust the publisher.",
                        "Install update", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                        return;
                    store.LogUpdate(account, hash);
                    try
                    {
                        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
                            { UseShellExecute = false, ArgumentList = { "/i", picker.FileName } });
                    }
                    catch (System.ComponentModel.Win32Exception error) { throw new IOException(error.Message, error); }
                };
            });
            return "";
        });
        panel.Children.Add(feedback);
        window.ShowDialog();
        reloadAccounts();
        RefreshActivity();
    }

    private void ManageAccess(Window owner, string? selectedId = null)
    {
        WorkspaceForm(owner, "Roles and permissions", panel =>
        {
            var people = store.Accounts.Where(member => !member.IsSuperAdmin)
                .Select(member => new { Account = member, Label = $"{store.PersonName(member.PersonId)} · {member.Email}" }).ToArray();
            var person = FormSelect(panel, "Member", people);
            person.DisplayMemberPath = "Label";
            if (selectedId != null) person.SelectedIndex = Array.FindIndex(people, item => item.Account.PersonId == selectedId);
            var role = FormSelect(panel, "Sign-in role", Enum.GetValues<DemoRole>().Where(value => value != DemoRole.Developer));
            var reset = WorkspaceButton("Restore role defaults");
            panel.Children.Add(reset);
            panel.Children.Add(new TextBlock { Text = "Changing a role loads its defaults. Selecting an action also grants its required view. Assignments and direct reports still determine whose work is available.",
                TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("MutedText") });
            var sections = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = sections, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var boxes = new Dictionary<P, CheckBox>();
            int lastIndex = -1;
            var loading = false;
            foreach (var group in Permissions.List.GroupBy(item => item.Group))
            {
                var list = new StackPanel();
                var section = new Expander { Header = group.Key, Margin = new Thickness(0, 10, 0, 0), Content = list };
                sections.Children.Add(section);
                System.Windows.Automation.AutomationProperties.SetAutomationId(section, "Permissions" + group.Key);
                foreach (var item in group)
                {
                    var box = new CheckBox { Content = item.Label, Margin = new Thickness(item.Parent == P.None ? 6 : 25, 6, 0, 6) };
                    System.Windows.Automation.AutomationProperties.SetAutomationId(box, "Permission" + item.Key);
                    boxes.Add(item.Key, box);
                    list.Children.Add(box);
                    box.Checked += (_, _) =>
                    {
                        if (!loading && item.Parent != P.None) boxes[item.Parent].IsChecked = true;
                    };
                    box.Unchecked += (_, _) =>
                    {
                        if (!loading)
                            foreach (var child in Permissions.List.Where(child => child.Parent == item.Key))
                                boxes[child.Key].IsChecked = false;
                    };
                }
            }
            void LoadValues(P values)
            {
                loading = true;
                foreach (var (key, check) in boxes) check.IsChecked = values.HasFlag(key);
                loading = false;
            }
            void SelectMember()
            {
                if (person.SelectedIndex < 0) return;
                var selected = people[person.SelectedIndex].Account;
                role.SelectedItem = selected.Role;
                LoadValues(selected.EffectivePermissions);
            }
            person.SelectionChanged += (_, _) =>
            {
                if (loading) return;
                if (lastIndex >= 0)
                {
                    var old = people[lastIndex].Account;
                    if ((old.Role != (DemoRole)role.SelectedItem || boxes.Any(pair => pair.Value.IsChecked != old.Can(pair.Key))) &&
                        MessageBox.Show(owner, "Discard unsaved permission changes?", "Switch member", MessageBoxButton.YesNo,
                            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    {
                        loading = true;
                        person.SelectedIndex = lastIndex;
                        loading = false;
                        return;
                    }
                }
                lastIndex = person.SelectedIndex;
                SelectMember();
            };
            lastIndex = person.SelectedIndex;
            role.SelectionChanged += (_, _) => LoadValues(Permissions.Defaults((DemoRole)role.SelectedItem));
            reset.Click += (_, _) => LoadValues(Permissions.Defaults((DemoRole)role.SelectedItem));
            SelectMember();
            return () =>
            {
                if (person.SelectedIndex < 0) throw new ArgumentException("Select a member.");
                var selected = people[person.SelectedIndex].Account;
                var next = (DemoRole)role.SelectedItem;
                var values = boxes.Where(pair => pair.Value.IsChecked == true).Aggregate(P.None, (result, pair) => result | pair.Key);
                if (next != selected.Role && MessageBox.Show(owner,
                    $"Change {store.PersonName(selected.PersonId)} from {selected.Role} to {next}? Leaving Design removes team leadership links.",
                    "Change role", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    throw new ArgumentException("Role change cancelled.");
                store.SetAccess(account, selected.PersonId, next, false, values);
            };
        });
    }
}
