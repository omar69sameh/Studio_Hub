using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StudioHub;

public partial class MainWindow
{
    private IEnumerable<Project> AccessibleProjects() => store.Projects.Where(project =>
        account.Can(P.Projects) || account.Can(P.Finance) ||
        account.Can(P.Work) && project.IsDesignAvailableTo(account.Name) ||
        DemoStore.CanOpenCreative(project, account));

    private void RefreshPageActions(object page)
    {
        PageActions.Children.Clear();
        void Link(string label, Action action) => PageActions.Children.Add(HomeButton(label, action, "Quiet"));
        if (page == HomeNav && account.Can(P.FinanceReports))
            Link("Monthly reports", () => OpenMonthlyReports(this, new RoutedEventArgs()));
        else if (page == UnassignedNav && account.Can(P.Intake)) Link("New project", () => OpenNewProject(this, new RoutedEventArgs()));
        else if (page == TeamNav && account.Can(P.Capacity)) Link("Capacity", () => CapacityNav.IsChecked = true);
        else if (page == CapacityNav && account.Can(P.AttendanceExport))
            Link("Monthly attendance", () => ExportAttendanceWorkbook(this, new RoutedEventArgs()));
        else if (page == AccountingNav)
            Link("Finance records", () => OpenFinanceRecords(this, new RoutedEventArgs()));
        else if (page == DesignerNav)
        {
            var ask = HomeButton("Ask AI", () => OpenProjectSection(DesignerBriefChatPanel), "Quiet");
            ask.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = DesignerBriefChatPanel });
            PageActions.Children.Add(ask);
        }
    }

    private void LoadHome()
    {
        var today = DemoStore.CairoToday();
        var admin = account.Can(P.Projects);
        HomeDate.Text = today.ToString("dddd, d MMMM", CultureInfo.InvariantCulture);
        var hour = DemoStore.InCairo(DateTimeOffset.UtcNow).Hour;
        var greeting = hour switch { < 12 => "morning", < 18 => "afternoon", _ => "evening" };
        PageTitle.Text = $"Good {greeting}, {SessionName.Text}";
        PriorityTitle.Text = admin ? "Needs your attention" : "Your priority";
        ActiveTitle.Text = admin ? "Active projects" : "Other assignments";
        Priorities.Children.Clear();
        ActiveProjects.Children.Clear();
        HomeAgenda.Children.Clear();

        var projects = AccessibleProjects().OrderBy(p => p.Due ?? DateOnly.MaxValue).ToArray();
        var active = projects.Where(p => p.DeliveredOn == null).ToArray();
        Project? featured = null;
        if (account.Can(P.Finance) && !account.Can(P.Projects))
        {
            PriorityTitle.Text = "Collections";
            ActiveTitle.Text = "Recent projects";
            active = projects.OrderByDescending(p => p.Received).ToArray();
            foreach (var p in active.Where(p => p.RemainingAmount > 0).OrderByDescending(p => p.DeliveredOn.HasValue))
                AddRow(Priorities, p.Title, $"{p.ClientLabel}  ·  {p.RemainingLabel} remaining", "Records",
                    () => OpenHomeProject(p.Id, true), "\uE8C7");
        }
        else if (account.Can(P.Creative) && !account.Can(P.Projects) && !account.Can(P.Work))
        {
            PriorityTitle.Text = account.Role == DemoRole.Reviewer ? "Ready for review" : "Needs your direction";
            ActiveTitle.Text = "Recent handoffs";
            active = projects.OrderByDescending(p => p.Received).ToArray();
            foreach (var p in projects.Where(CreativeNeedsAttention).OrderBy(p => p.Routing?.Due ?? DateOnly.MaxValue))
            {
                var latest = p.CreativeDirections?.LastOrDefault();
                var status = latest == null ? "New brief" : latest.Decision == null ? $"Review version {latest.Version}" : "Changes requested";
                var due = p.Routing?.Due is DateOnly date ? $"  ·  Due {Project.FormatDate(date)}" : "";
                AddRow(Priorities, p.Title, status + due, account.Role == DemoRole.Reviewer ? "Review" : "Open",
                    () => OpenHomeProject(p.Id, true), "\uE790");
            }
        }
        else if (admin)
            LoadAdminPriorities(projects);
        else
        {
            featured = active.Where(p => account.Can(P.Work) && p.IsDesignAvailableTo(account.Name)).OrderBy(p => p.FinalSubmissions?.LastOrDefault()?.Decision switch
            {
                ReviewDecision.ChangesRequested => 0,
                _ when p.FinalSubmissions?.LastOrDefault() is { Decision: null } => 2,
                _ => 1
            }).FirstOrDefault();
            if (featured != null)
                ShowDesignerPriority(featured);
        }
        LimitPriorities();
        if (Priorities.Children.Count == 0)
            Priorities.Children.Add(Caption(account.Role switch
            {
                DemoRole.Admin => "No pending reviews or assignments.",
                DemoRole.Accountant => "No outstanding project balances.",
                DemoRole.Designer => "No active assignments.",
                _ => "No handoffs need your attention."
            }));

        var agenda = !account.Can(P.Agenda) ? [] : account.Can(P.StudioAgenda) ? store.StudioAgenda(today, viewer: account) : store.MyDayFor(account, today);
        var todaysItems = agenda.Where(i => i.Due == today).OrderBy(i => i.Time ?? TimeOnly.MaxValue).ToList();
        foreach (var item in todaysItems.Take(3))
        {
            var time = item.Time?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "Today";
            AddRow(HomeAgenda, item.Task, $"{time} · {item.ProjectTitle}", "", () => OpenAgendaItem(item), timeline: true);
        }
        if (todaysItems.Count == 0)
            HomeAgenda.Children.Add(Caption("Nothing scheduled for today."));
        if (todaysItems.Count > 3)
            HomeAgenda.Children.Add(HomeButton($"View all {todaysItems.Count} items", () => MyDayNav.IsChecked = true, "Quiet"));

        foreach (var p in active.Where(p => p != featured).Take(4))
            AddRow(ActiveProjects, p.Title, $"{p.ClientLabel}  ·  {p.Id}", account.Role switch
                {
                    DemoRole.Accountant => p.ReceivedLabel,
                    DemoRole.Creative or DemoRole.Reviewer => Project.FormatDate(p.Routing?.Due),
                    _ => p.DueLabel
                },
                () => OpenHomeProject(p.Id), status: HomeStatus(p), cover: true);
        if (ActiveProjects.Children.Count == 0)
            ActiveProjects.Children.Add(Caption(account.Role == DemoRole.Designer ? "No other active assignments." : "No projects to display."));
    }

    private string HomeStatus(Project project) => account.Role switch
    {
        DemoRole.Accountant when account.Can(P.Finance) => project.RemainingAmount.HasValue ? project.RemainingLabel : "Fee pending",
        DemoRole.Creative or DemoRole.Reviewer => project.CreativeDirections?.LastOrDefault()?.Decision switch
        {
            ReviewDecision.Approved => "Approved",
            ReviewDecision.ChangesRequested => "Changes requested",
            _ => project.CreativeDirections is { Length: > 0 } ? "In review" : "New brief"
        },
        _ => project.FinalSubmissions?.LastOrDefault()?.Status ?? project.Status
    };

    private void LoadAdminPriorities(Project[] projects)
    {
        foreach (var project in projects.OrderBy(p => NextAction(p)))
        {
            var action = NextAction(project);
            if (action == ProjectAction.None) continue;
            var (detail, verb, glyph) = action switch
            {
                ProjectAction.ReviewFinal => ($"Final review · {project.FinalSubmissions![^1].Designer} · v{project.FinalSubmissions![^1].Version}", "Review", "\uE8A5"),
                ProjectAction.ReviewCheckup => ("Check-up or revision", "Review", "\uE8A5"),
                ProjectAction.ReviewCreative => ("Creative handoff", "Review", "\uE790"),
                ProjectAction.ReviewSchedule => ("Schedule changed", "Review", "\uE787"),
                ProjectAction.AssignCreative => ("Needs a creative lead", "Assign", "\uE8FA"),
                ProjectAction.AssignDesign => ("Needs a lead designer", "Assign", "\uE8FA"),
                _ => ("Brief summary pending", "Open", "\uE8A5")
            };
            AddRow(Priorities, project.Title, detail, verb, () => OpenHomeProject(project.Id, true), glyph);
        }
        foreach (var row in store.LeaveRequestsFor(account).Where(r => r.Request.Approved == null))
            AddRow(Priorities, $"{row.Name}’s leave request", row.Period, "Review", () =>
            {
                LeaveRequestsNav.IsChecked = true;
                LoadLeaveRequests(row.Request.Id);
            }, "\uE787");

    }

    private void LimitPriorities()
    {
        // Keep the first screen short without dropping any pending actions.
        if (Priorities.Children.Count > 4)
        {
            var rows = Priorities.Children.Cast<UIElement>().Skip(3).ToArray();
            foreach (var row in rows) row.Visibility = Visibility.Collapsed;
            var more = HomeButton($"Show {rows.Length} more", () =>
            {
                foreach (var row in rows) row.Visibility = Visibility.Visible;
                Priorities.Children.RemoveAt(Priorities.Children.Count - 1);
            }, "Quiet");
            Priorities.Children.Add(more);
        }
    }

    private void ShowDesignerPriority(Project p)
    {
        var latest = p.FinalSubmissions?.LastOrDefault();
        var status = latest switch
        {
            { Decision: ReviewDecision.ChangesRequested } => "Changes requested",
            { Decision: null } => "In review",
            _ => "In progress"
        };
        var feature = new Grid { Margin = new Thickness(0, 6, 0, 12) };
        feature.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        feature.ColumnDefinitions.Add(new ColumnDefinition());
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        labels.Children.Add(Caption($"{status}  ·  {(p.Due.HasValue ? "Due " + p.DueLabel : "No deadline")}", "Accent"));
        labels.Children.Add(new TextBlock { Text = p.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        labels.Children.Add(Caption($"{p.ClientLabel}  ·  {p.RoleFor(account.Name)}"));
        var cover = new Image { Source = (ImageSource)FindResource("StudioCover"), MaxHeight = 165 };
        Grid.SetColumn(cover, 1);
        feature.Children.Add(labels);
        feature.Children.Add(cover);
        Priorities.Children.Add(feature);
        var actions = new WrapPanel();
        if (account.Can(P.Deliver)) actions.Children.Add(HomeButton(latest is { Decision: null } ? "View submission" : "Submit work",
            () => OpenHomeProject(p.Id, section: DesignerFinalPanel), "Primary"));
        actions.Children.Add(HomeButton("Open brief", () => OpenHomeProject(p.Id, section: DesignerDetail), "Quiet"));
        actions.Children.Add(HomeButton("Ask AI", () => OpenHomeProject(p.Id, section: DesignerBriefChatPanel), "Quiet"));
        Priorities.Children.Add(actions);
    }

    private TextBlock Caption(string text, string brush = "Muted") => new()
    {
        Text = text, FontSize = 13, Foreground = (Brush)FindResource(brush), TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 4)
    };

    private Button HomeButton(string title, Action action, string style)
    {
        var button = new Button { Content = title, Style = (Style)FindResource(style), Margin = new Thickness(0, 5, 6, 0) };
        button.Click += (_, _) => action();
        return button;
    }

    private void AddRow(StackPanel host, string title, string detail, string verb, Action action,
        string glyph = "", string status = "", bool cover = false, bool timeline = false)
    {
        var row = new DockPanel();
        if (cover)
            row.Children.Add(new Image { Source = (ImageSource)FindResource("StudioCover"), Width = 60, Height = 38, Margin = new Thickness(0, 0, 14, 0) });
        if (glyph.Length != 0)
        {
            var color = glyph switch { "\uE8FA" => "#F0EBFB", "\uE787" => "#FFF1E2", _ => "#E4F2EB" };
            row.Children.Add(new Border
            {
                Background = (Brush)new BrushConverter().ConvertFromString(color)!, CornerRadius = new CornerRadius(9),
                Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 17,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
        }
        if (verb.Length > 0)
        {
            var end = new Border
            {
                BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(cover ? 0 : 1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0), Child = new TextBlock { Text = verb, FontSize = 13 }
            };
            DockPanel.SetDock(end, Dock.Right);
            row.Children.Add(end);
        }
        if (status.Length > 0)
        {
            var label = Caption("●  " + status, "Accent");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(label, Dock.Right);
            row.Children.Add(label);
        }
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        labels.Children.Add(Caption(detail));
        row.Children.Add(labels);
        var button = HomeButton(title, action, "Quiet");
        button.Foreground = (Brush)FindResource("Ink");
        AutomationProperties.SetAutomationId(button, $"{host.Name}Row{host.Children.Count}");
        AutomationProperties.SetName(button, $"{title}, {detail}, {verb}");
        button.Content = row;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(timeline ? 12 : 4, 7, 4, 7);
        button.Margin = new Thickness(0, 2, 0, 2);
        button.FontWeight = FontWeights.Normal;
        host.Children.Add(new Border
        {
            BorderThickness = timeline ? new Thickness(3, 0, 0, 0) : new Thickness(0, host.Children.Count > 0 ? 1 : 0, 0, 0),
            BorderBrush = (Brush)FindResource(timeline ? "Accent" : "Line"),
            Margin = new Thickness(0, timeline ? 12 : 0, 0, 0), Child = button
        });
    }

    private void OpenHomeProject(string id, bool next = false, FrameworkElement? section = null)
    {
        var project = AccessibleProjects().FirstOrDefault(p => p.Id == id);
        if (project == null) return;
        if (account.Can(P.Finance) && !account.Can(P.Projects))
        {
            AccountingNav.IsChecked = true;
            AccountingMonthBox.SelectedItem = StartOfMonth(project.Received);
            LoadAccountingProjects(id);
            if (next && AccountingGrid.SelectedItem is Project current && current.Id == id) OpenFinanceRecords(this, new RoutedEventArgs());
            return;
        }
        if (account.Can(P.Creative) && !account.Can(P.Projects) && (!account.Can(P.Work) || !project.IsDesignAvailableTo(account.Name)))
        {
            CreativeNav.IsChecked = true;
            LoadCreativeWorkspace(id);
            if (next && account.Role == DemoRole.Reviewer)
                Dispatcher.BeginInvoke(new Action(() => CreativeVersionDetails.BringIntoView()));
            else if (next && CreativeDraftEditor.Visibility == Visibility.Visible)
                Dispatcher.BeginInvoke(new Action(() => OpenCreativeDraft(this, new RoutedEventArgs())));
            return;
        }
        if (!account.Can(P.Projects) && account.Can(P.Work) && project.IsDesignAvailableTo(account.Name))
        {
            TryAction(() => OpenDesignerProject(id, null, null, false));
            if (section == DesignerBriefChatPanel) DesignerBriefChatPanel.IsExpanded = true;
            if (section != null)
                Dispatcher.BeginInvoke(new Action(() => section.BringIntoView(new Rect(0, 0, 1, 1))));
            return;
        }
        ProjectsNav.IsChecked = true;
        RefreshAssignmentProjects(id);
        ProjectDetailsSection.IsSelected = true;
        SetProjectFocus(true);
        if (next) OpenProjectNextAction(this, new RoutedEventArgs());
    }

    private void ViewAllProjects(object sender, RoutedEventArgs e)
    {
        if (account.Can(P.Projects)) ProjectsNav.IsChecked = true;
        else if (account.Can(P.Work)) DesignerNav.IsChecked = true;
        else if (account.Can(P.Finance) && !account.Can(P.Projects)) AccountingNav.IsChecked = true;
        else CreativeNav.IsChecked = true;
    }

    private void OpenCalendar(object sender, RoutedEventArgs e) => MyDayNav.IsChecked = true;

    private void SearchProjects(object sender, RoutedEventArgs e)
    {
        var query = new TextBox { Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(query, "Project name, ID or client");
        var results = new ListBox { DisplayMemberPath = "Label", SelectedValuePath = "Id", MinHeight = 190, MaxHeight = 300 };
        AutomationProperties.SetAutomationId(results, "ProjectSearchResults");
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Search by project, ID or client", Style = (Style)FindResource("SectionTitle") });
        panel.Children.Add(query);
        panel.Children.Add(results);
        var empty = Caption("No matching projects available.");
        panel.Children.Add(empty);
        var dialog = new Window { Owner = this, Title = "Search projects", Content = panel, Width = 500,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = 14 };
        var projects = AccessibleProjects().Select(p => new { p.Id, Label = $"{p.Title}   ·   {p.ClientLabel}   ·   {p.Id}" }).ToList();
        void Filter()
        {
            results.ItemsSource = projects.Where(p => p.Label.Contains(query.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
            results.SelectedIndex = results.Items.Count > 0 ? 0 : -1;
            empty.Visibility = VisibleWhen(results.Items.Count == 0);
        }
        void Open()
        {
            if (results.SelectedValue is not string selectedId) return;
            dialog.Close();
            OpenHomeProject(selectedId);
        }
        query.TextChanged += (_, _) => Filter();
        results.MouseDoubleClick += (_, _) => Open();
        dialog.KeyDown += (_, key) =>
        {
            if (key.Key == Key.Enter) Open();
            if (key.Key == Key.Escape) dialog.Close();
            if (key.Key == Key.Down && query.IsKeyboardFocused) results.Focus();
        };
        var open = HomeButton("Open project", Open, "Primary");
        open.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(open);
        Filter();
        dialog.Loaded += (_, _) => query.Focus();
        dialog.ShowDialog();
    }
}
