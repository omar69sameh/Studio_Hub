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
    private bool includeResolved;

    private void OpenPage(object sender, RoutedEventArgs e)
    {
        store.RequireDeveloper(account);
        AccountsPanel.Visibility = ActivityPanel.Visibility = Visibility.Collapsed;
        ToolsScroll.Visibility = Visibility.Visible;
        ToolsScroll.ScrollToTop();
        ToolsBody.Children.Clear();
        StudioLabel.Text = string.IsNullOrWhiteSpace(store.Settings.StudioName) ? "Briefcase" : store.Settings.StudioName;
        PageTitle.Text = sender == OverviewNav ? $"Hello, {account.Name}" : ((RadioButton)sender).Content.ToString();
        try { DrawPage(sender); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            store.ReportError("Developer page",error);
            ToolsBody.Children.Add(new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap });
        }
    }

    private void DrawPage(object sender)
    {
        var window = this;
        var panel = ToolsBody;
        StackPanel Card(string title, string tone = "White")
        {
            var body = new StackPanel();
            var card = new Border { Style = (Style)FindResource("Card"), CornerRadius = new CornerRadius(24),
                Padding = new Thickness(22), Margin = new Thickness(0,0,0,16), Child = body };
            if (tone != "White") card.Background = (System.Windows.Media.Brush)FindResource(tone);
            ToolsBody.Children.Add(card);
            body.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("SectionTitle"), Margin = new Thickness(0,0,0,9) });
            return body;
        }
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)FindResource("Accent"),
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,0,10) };
        feedback.Visibility = Visibility.Collapsed;
        ToolsBody.Children.Add(feedback);
        void Heading(string title) => panel = Card(title);
        void Go(RadioButton nav)
        {
            nav.IsChecked = true;
            nav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,nav));
        }
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "Unknown";
        string Stamp(DateTime utc) => DemoStore.InCairo(new DateTimeOffset(utc)).ToString("d MMM yyyy · h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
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
                    feedback.Visibility = string.IsNullOrEmpty(feedback.Text) ? Visibility.Collapsed : Visibility.Visible;
                    if (feedback.IsVisible) ToolsScroll.ScrollToTop();
                }
                catch (Exception error) when (error is System.Runtime.InteropServices.COMException or ArgumentException or IOException or UnauthorizedAccessException
                    or InvalidDataException or System.Security.SecurityException or CryptographicException or System.ComponentModel.Win32Exception)
                { if (error is not ArgumentException) store.ReportError("System tools",error); MessageBox.Show(window, error.Message, label, MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            parent.Children.Add(button);
        }

        if (sender == OverviewNav)
        {
            var backups = store.BackupHistory(account);
            int openErrors = store.ErrorGroups(account).Count(g=>!g.Resolved);
            int pending = store.Tickets(account).Count(t=>t.Status!="Resolved");
            var checks = store.Checks(account);
            var latest = backups.FirstOrDefault();
            var check = checks.FirstOrDefault(c=>c.Name==latest?.Name && c.Length==latest.Length && c.Modified==latest.LastWriteTimeUtc.Ticks);
            int missing = store.MissingPackages(account).Length;
            var concerns = new List<string>();
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(store.BackupFolder))!);
            if (drive.AvailableFreeSpace < 2L*1024*1024*1024) concerns.Add("Under 2 GB free");
            if (!store.Settings.AutoBackup) concerns.Add("Daily backup off");
            if (latest == null) concerns.Add("No local backup");
            else if (check?.Passed != true) concerns.Add(check == null ? "Check latest backup" : "Backup check failed");
            else if (DateTime.UtcNow-latest.LastWriteTimeUtc>TimeSpan.FromHours(26)) concerns.Add("Local backup overdue");
            if (checks.FirstOrDefault() is { Passed:false } && check?.Passed!=false) concerns.Add("Last backup check failed");
            if (missing>0) concerns.Add($"{missing} missing checkpoint files");
            if (openErrors>0) concerns.Add($"{openErrors} unresolved errors");
            if (pending>0) concerns.Add($"{pending} open reports");
            var events = store.ActivityFor(account, DemoStore.CairoToday());
            var hero = new Grid { Margin = new Thickness(0,0,0,18) };
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            hero.ColumnDefinitions.Add(new ColumnDefinition());
            var art = new Border { CornerRadius = new CornerRadius(26,0,0,26), MinHeight = 220,
                Background = new System.Windows.Media.ImageBrush(new System.Windows.Media.Imaging.BitmapImage(
                    new Uri("pack://application:,,,/StudioHub;component/Brand/Atelier.png"))) {
                        Stretch = System.Windows.Media.Stretch.UniformToFill } };
            hero.Children.Add(art);
            panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var intro = new Border { Padding = new Thickness(26), Background = System.Windows.Media.Brushes.White,
                CornerRadius = new CornerRadius(0,26,26,0), Child = panel };
            Grid.SetColumn(intro,1);
            hero.Children.Add(intro);
            ToolsBody.Children.Add(hero);
            panel.Children.Add(new TextBlock { Text = "Around the studio", FontSize = 28, FontWeight = FontWeights.Bold });
            var status=Note(concerns.Count==0 ? "Local checks clear" : string.Join("   ·   ",concerns));
            status.FontSize=17;
            status.FontWeight=FontWeights.SemiBold;
            status.Foreground=concerns.Count==0 ? (System.Windows.Media.Brush)FindResource("Accent") : System.Windows.Media.Brushes.Sienna;
            Note($"Members  {store.Accounts.Count}   ·   Leaders  {store.Accounts.Count(a => store.IsTeamLeader(a))}   ·   {store.Accounts.Count(a=>store.Suspended(a.PersonId))} suspended");
            Note($"{events.Length} events today   ·   {events.Count(a=>a.Action=="Authentication failed")} failed sign-ins");
            var actions = new WrapPanel { Margin = new Thickness(0,12,0,0) };
            if (pending+openErrors>0) Command(actions,"Review issues",()=>{Go(DiagnosticsNav);return "";});
            else if (concerns.Count>0) Command(actions,"Review backups",()=>{Go(BackupsNav);return "";});
            panel.Children.Add(actions);
            var people = WorkspaceButton("Manage accounts");
            people.Style = (Style)FindResource("Primary");
            people.Click += (_,_) => Go(AccountsButton);
            actions.Children.Add(people);
            var roles = WorkspaceButton("Roles and permissions");
            roles.Style = (Style)FindResource("Mint");
            roles.Click += Roles;
            actions.Children.Add(roles);
            var highlights = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-6,0,-6,0) };
            ToolsBody.Children.Add(highlights);
            void Tile(string title, string detail, string tint, RadioButton link)
            {
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = title+"  ↗", FontSize = 18, FontWeight = FontWeights.Bold });
                content.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,0) });
                var tile = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = (System.Windows.Media.Brush)FindResource(tint), Padding = new Thickness(20,15,20,15),
                    Margin = new Thickness(6,0,6,16) };
                tile.Click += (_,_) => Go(link);
                highlights.Children.Add(tile);
            }
            Tile("Recovery",latest==null?"Create a local backup":$"{Stamp(latest.LastWriteTimeUtc)}\n{(check==null?"Unchecked":check.Passed?"Verified":"Failed check")}", "LinkMint", BackupsNav);
            Tile("Support",$"{pending} open reports   ·   {openErrors} unresolved errors", "LinkPeach", DiagnosticsNav);
            Tile("Briefcase", "Version " + version, "LinkLilac", UpdatesNav);
            Heading("Today’s activity");
            foreach (var entry in events.OrderByDescending(a=>a.At).Take(5))
                Note($"{entry.Time}    ·    {entry.Actor}    ·    {entry.Action}");
            if (events.Length == 0) Note("No activity recorded today.");
            Command(panel,"View activity",()=>{ Go(ActivityNav); return ""; });
            return;
        }
        if (sender == DiagnosticsNav)
        {
            var tickets = store.Tickets(account);
            var groups = store.ErrorGroups(account);
            panel = Card("Employee reports","LinkMint");
            Note("From this workspace only. Screenshots are shared by the employee.");
            if (!tickets.Any(t=>includeResolved || t.Status!="Resolved")) Note("No open reports.");
            var closed = new CheckBox {Content="Show resolved items",Margin=new Thickness(0,10,0,6),IsChecked=includeResolved};
            panel.Children.Add(closed);
            closed.Click+=(_,_)=>{includeResolved=closed.IsChecked==true; OpenPage(sender,new RoutedEventArgs());};
            foreach(var ticket in tickets.Where(t=>includeResolved || t.Status!="Resolved"))
            {
                Heading($"{ticket.Employee}   ·   {ticket.Page}");
                Note($"{ticket.Status}   ·   {Stamp(ticket.At.UtcDateTime)}");
                Note(ticket.Description.Length>180 ? ticket.Description[..180]+"…" : ticket.Description);
                var row = new WrapPanel();
                panel.Children.Add(row);
                Command(row,"View report",()=>{ ViewTicket(ticket); return ""; });
                foreach(var option in new[]{"Investigating","Resolved","New"}.Where(s=>s!=ticket.Status))
                    Command(row,option=="New"?"Reopen":option,()=>{
                        store.SetTicketStatus(account,ticket.Id,option);
                        OpenPage(sender,new RoutedEventArgs());
                        return "";
                    });
            }
            panel = Card("This computer","LinkLilac");
            Note(store.Health(account));
            Note($"Briefcase {version}  ·  {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
            Command(panel,"Refresh",()=>{ OpenPage(sender,e: new RoutedEventArgs()); return ""; });
            Heading("Recent errors");
            Note("Last 100 local errors, grouped by cause. Times are in Cairo. A new occurrence reopens a resolved error.");
            Command(panel,"Export diagnostics",()=>{
                var save=new SaveFileDialog {FileName="Briefcase diagnostics.txt",Filter="Text file|*.txt"};
                if (save.ShowDialog(this)!=true) return "";
                File.WriteAllLines(save.FileName,groups.SelectMany(g=>g.Events.Select(line=>(g.Resolved?"Resolved":"Open")+" · "+line)));
                return "Diagnostic log exported.";
            });
            if (!groups.Any(g=>includeResolved || !g.Resolved)) Note("No open errors.");
            foreach (var group in groups.Where(g=>includeResolved || !g.Resolved))
            {
                var parts=group.Latest.Split(" · ");
                var name=store.Accounts.Append(account).FirstOrDefault(a=>a.PersonId==parts.ElementAtOrDefault(4))?.Name ?? "System or former account";
                var detail=new StackPanel();
                var label=new TextBlock {Text=$"{group.Events.Length}×   {group.Title}   ·   {(group.Resolved?"Resolved":"Open")}",TextWrapping=TextWrapping.Wrap};
                panel.Children.Add(new Expander {Header=label,Content=detail,Margin=new Thickness(0,8,0,4)});
                ProgressView.Text(detail,$"Latest · {name} · {parts[0]}");
                var row=new WrapPanel();
                detail.Children.Add(row);
                Command(row,"Copy details",()=>{ Clipboard.SetText(string.Join(Environment.NewLine,group.Events)); return "Details copied."; });
                Command(row,group.Resolved?"Reopen":"Mark resolved",()=>{
                    store.ResolveError(account,group);
                    OpenPage(sender,new RoutedEventArgs());
                    return "";
                });
                foreach(var line in group.Events) ProgressView.Text(detail,line);
            }
            return;
        }
        if (sender == SystemNav)
        {
            panel = Card("Studio preferences","LinkLilac");
            var name = FormText(panel,"Studio name",store.Settings.StudioName);
            var limit = FormText(panel,"Agenda items on Home (1–10)",store.Settings.AgendaLimit.ToString());
        Heading("Studio settings");
        var interval = FormText(panel, "Check for notifications every (seconds)", store.Settings.AlertSeconds.ToString());
        var sound = new CheckBox { Content = "Play a sound for new notifications", IsChecked = store.Settings.Sound,
            Margin = new Thickness(0, 10, 0, 4) };
        panel.Children.Add(sound);
        Command(panel, "Save settings", () =>
        {
            if (!int.TryParse(interval.Text, out int seconds)) throw new ArgumentException("Enter a number of seconds.");
            if (!int.TryParse(limit.Text, out var count)) throw new ArgumentException("Enter the number of agenda items.");
            store.SaveSettings(account, store.Settings with { AlertSeconds = seconds, Sound = sound.IsChecked == true, StudioName = name.Text.Trim(), AgendaLimit = count });
            StudioLabel.Text = name.Text.Trim().Length == 0 ? "Briefcase" : name.Text.Trim();
            return "Studio settings saved.";
        });

            Heading("Daily progress · studio PCs");
            var local = store.LocalPolicy();
            Note($"{Environment.MachineName} · {(local == null ? "Off" : "Enrolled")} · Only this Windows profile and workspace. Never enroll a personal laptop.");
            var enabled = new CheckBox { Content="Enable on this studio PC", IsChecked=local != null, Margin=new Thickness(0,10,0,6) };
            panel.Children.Add(enabled);
            var devRead = new CheckBox { Content="Allow developer to view progress and export reports", IsChecked=local?.DeveloperView==true };
            panel.Children.Add(devRead);
            var idle = FormText(panel,"Idle after (minutes)",(local?.IdleMinutes??5).ToString());
            var days = FormText(panel,"Keep local records (days)",(local?.Days??30).ToString());
            var apps = FormText(panel,"Design apps · process names without .exe",string.Join(", ",local?.Apps??StudioPolicy.Defaults));
            Note("Tracking starts automatically at designer sign-in and stops at departure. Designers can pause it. Managers and direct leaders can view their team. Exports have separate retention.");
            Command(panel,"Save PC settings",()=>{
                bool active = enabled.IsChecked==true;
                if (active && MessageBox.Show(this,$"Confirm {Environment.MachineName} is a studio-owned workstation and staff have been informed. Enable daily progress for this Windows profile?",
                    "Enroll studio PC",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return "No changes.";
                int.TryParse(idle.Text,out int mins);
                int.TryParse(days.Text,out int retention);
                store.ConfigureProgress(account,active,mins,retention,apps.Text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),devRead.IsChecked==true);
                Go(SystemNav);
                return active?"PC enrolled.":"Tracking disabled.";
            });
            if (local?.DeveloperView==true)
                Command(panel,"View daily progress",()=>{ProgressView.Show(this,store,account);return "";});
            Heading("Sample projects");
            Note("Only the original bundled examples with matching titles, clients and briefs appear here. Archiving hides the entire project, including any edits. A private backup is made first.");
            foreach (var hidden in new[] { false, true })
            {
                var records = store.DemoRecords(account, hidden);
                if (records.Length == 0) continue;
                foreach (var record in records)
                {
                    var verb = hidden ? "Restore" : "Archive";
                    Command(panel, $"{verb} · {record.Title} ({record.Id})", () =>
                    {
                        if (MessageBox.Show(this,$"{verb} {record.Title} and its project history? A backup will be created first.",
                            "Sample projects",MessageBoxButton.YesNo, MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes)
                        {
                            store.ArchiveDemo(account,record.Id,hidden);
                            OpenPage(sender,new RoutedEventArgs());
                        }
                        return "";
                    });
                }
            }
            Heading("Workspace inventory");
            Note($"{store.Projects.Count} projects · {store.Team.Count} team profiles");
            var missing = store.Projects.SelectMany(p => (p.Checkups ?? []).Select(c => c.PackageId))
                .Count(id => !File.Exists(store.PackagePath(id)));
            Note($"Missing checkpoint packages · {missing}");
            Command(panel,"Open backups",()=>{ Go(BackupsNav); return ""; });
            return;
        }
        if (sender == BackupsNav)
        {
            panel = Card("Daily backup","LinkMint");
            Note("Runs while Briefcase is open, or catches up on the next launch after the scheduled hour. Keep an external copy for disk failures.");
            var enabled = new CheckBox { Content = "Back up automatically", IsChecked = store.Settings.AutoBackup, Margin = new Thickness(0,12,0,4) };
            panel.Children.Add(enabled);
            var hour = FormSelect(panel,"Cairo time",Enumerable.Range(0,24).Select(h=>new TimeOnly(h,0).ToString("h:mm tt",System.Globalization.CultureInfo.InvariantCulture)));
            hour.SelectedIndex = store.Settings.BackupHour;
            Command(panel,"Save schedule",()=>
            {
                store.SaveSettings(account,store.Settings with { AutoBackup = enabled.IsChecked==true, BackupHour=hour.SelectedIndex });
                store.DailyBackup();
                OpenPage(sender,new RoutedEventArgs());
                return "";
            });
        Heading("Backups");
        Note("Backups include projects, files, employee reports and screenshots, financial data and account credentials. Store the ZIP in a private location.");
        var backups = new WrapPanel();
        panel.Children.Add(backups);
        Command(backups, "Create backup", () =>
        {
            var save = new SaveFileDialog { FileName = $"StudioHub-{DateTime.Now:yyyyMMdd-hhmmss-tt}.zip", Filter = "Briefcase backup|*.zip" };
            if (save.ShowDialog(window) != true) return "";
            store.CreateBackup(account, save.FileName);
            OpenPage(sender,new RoutedEventArgs());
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

            var missing = store.MissingPackages(account);
            if (missing.Length>0)
            {
                Heading("Missing checkpoint files");
                Note("Choose a backup containing the missing submission. Existing files stay untouched.");
                foreach(var item in missing)
                    Command(panel,$"Recover · {item.Project}",()=>{
                        var file=new OpenFileDialog {Filter="Briefcase backup|*.zip",InitialDirectory=store.BackupFolder};
                        if (file.ShowDialog(this)!=true) return "";
                        store.RestorePackage(account,file.FileName,item.Id);
                        OpenPage(sender,new RoutedEventArgs());
                        return "";
                    });
            }
            Heading("Verification history");
            var history=store.Checks(account);
            if (history.Length==0) Note("No recorded checks yet. Choose Check a backup below.");
            string Describe(BackupCheck item) => $"{(item.Passed?"Passed":"Failed")}   ·   {Stamp(item.At.UtcDateTime)}   ·   {item.Name}";
            foreach(var item in history.Take(5)) Note(Describe(item));
            if (history.Length>5) panel.Children.Add(new Expander { Header="Earlier checks",
                Content=new TextBlock { Text=string.Join(Environment.NewLine,history.Skip(5).Select(Describe)), TextWrapping=TextWrapping.Wrap } });
            Heading("Local backup history");
            Note(store.BackupFolder);
            Note("Local copies stay here until you move them. Copies saved elsewhere are listed in Activity.");
            Command(panel,"Back up here",() =>
            {
                store.LocalBackup(account,"Manual");
                OpenPage(sender,new RoutedEventArgs());
                return "";
            });
            Command(panel,"Check a backup…",() =>
            {
                var file = new OpenFileDialog { Filter="Briefcase backup|*.zip",
                    InitialDirectory = Directory.Exists(store.BackupFolder) ? store.BackupFolder : "" };
                if (file.ShowDialog(this) != true) return "";
                try { store.VerifyBackup(account,file.FileName); }
                finally { OpenPage(sender,new RoutedEventArgs()); }
                MessageBox.Show(this,"The project and account records were readable and all archive entries opened.","Backup check");
                return "";
            });
            var copies = store.BackupHistory(account);
            if (copies.Length == 0) Note("No local backups yet.");
            foreach(var copy in copies) Note($"{Stamp(copy.LastWriteTimeUtc)}    ·    {copy.Name}    ·    {copy.Length/1048576d:N2} MB");
            var duplicates = store.Projects.GroupBy(p=>(p.Client.Trim().ToUpperInvariant(),p.Title.Trim().ToUpperInvariant()))
                .Where(g=>g.Count()>1).ToArray();
            Heading("Project inventory");
            if (duplicates.Length==0) Note("No repeated client and project names.");
            foreach(var group in duplicates)
                Note($"Possible duplicate · {group.First().Client} · {group.First().Title} · {string.Join(", ",group.Select(p=>p.Id))}");
            var usage = store.Projects.Select(p=>new { Project=p, Bytes=p.Attachments.Sum(a=>a.Content.LongLength)
                + (p.FinalSubmissions??[]).SelectMany(f=>f.Files).Sum(a=>a.Content.LongLength)
                + (p.Checkups??[]).Select(c=>new FileInfo(store.PackagePath(c.PackageId))).Where(f=>f.Exists).Sum(f=>f.Length) });
            panel.Children.Add(new Expander {Header="Brief, final and checkpoint file sizes",
                Content=new TextBlock {Text=string.Join(Environment.NewLine,usage.OrderByDescending(x=>x.Bytes)
                    .Select(x=>$"{x.Bytes/1048576d:N2} MB    {x.Project.Id} · {x.Project.Title}")),TextWrapping=TextWrapping.Wrap}});
            return;
        }
        panel = Card("Installed version","LinkLilac");
        Note($"Briefcase {version} · Windows desktop");
        Note("Updates are installed manually. Briefcase creates a local backup before starting the installer.");
        Heading("Application updates");
        Note("Select an MSI and verify it with the checksum supplied by the publisher.");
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
                    store.LocalBackup(account,"Before-update");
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
        Heading("Release history");
        Note("Current · Glass navigation, project boards, support reports and recovery tools.");
        Heading("Builds opened here");
        foreach (var line in store.RecentBuilds(account))
            Note(line.Length > 32 ? line[..^24] : line);
        Note("Installer selections are logged separately from confirmed installations.");
        Command(panel,"View activity",()=> { Go(ActivityNav); ActivitySearch.Text = "installer"; return ""; });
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
            panel.Children.Add(new PageScrollViewer { Content = sections, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var boxes = new Dictionary<P, CheckBox>();
            var search = new TextBox { Margin = new Thickness(0,6,0,6), ToolTip = "Find a permission" };
            var allowed = new CheckBox { Content = "Show granted permissions only", Margin = new Thickness(0,4,0,8) };
            panel.Children.Insert(panel.Children.Count-1, new Label { Content = "Find a permission" });
            panel.Children.Insert(panel.Children.Count-1, search);
            panel.Children.Insert(panel.Children.Count-1, allowed);
            void FilterPermissions()
            {
                foreach (Expander section in sections.Children)
                {
                    bool any = false;
                    foreach (CheckBox box in ((StackPanel)section.Content).Children)
                    {
                        var match = $"{section.Header} {box.Content}".Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                            && (allowed.IsChecked != true || box.IsChecked == true);
                        box.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                        any |= match;
                    }
                    section.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
                    if (search.Text.Length > 0 || allowed.IsChecked == true) section.IsExpanded = any;
                }
            }
            search.TextChanged += (_,_) => FilterPermissions();
            allowed.Checked += (_,_) => FilterPermissions();
            allowed.Unchecked += (_,_) => FilterPermissions();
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
                FilterPermissions();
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
