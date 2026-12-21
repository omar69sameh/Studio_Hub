using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StudioHub;

public partial class MainWindow
{
    private IEnumerable<Project> AccessibleProjects() => store.Projects.Where(project => HasProjectAccess(project, account));

    internal static bool HasProjectAccess(Project project, DemoAccount account) =>
        account.Can(P.Projects) || account.Can(P.Finance) ||
        account.Can(P.Work) && project.IsDesignAvailableTo(account.Name) ||
        DemoStore.CanOpenCreative(project, account);

    private void RefreshPageActions(object page)
    {
        PageActions.Children.Clear();
        void Link(string label, Action action) => PageActions.Children.Add(HomeButton(label, action, "Quiet"));
        if (page == UnassignedNav && account.Can(P.Intake)) Link("New project", () => OpenNewProject(this, new RoutedEventArgs()));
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
        PlaceCheckpoint(null, null);
        SpotlightInfo.Children.Clear();
        Spotlight.Visibility = Visibility.Collapsed;
        Priorities.Children.Clear();
        ActiveProjects.Children.Clear();
        HomeAgenda.Children.Clear();

        var projects = AccessibleProjects().OrderBy(p => p.Due ?? DateOnly.MaxValue).ToArray();
        var active = projects.Where(p => p.DeliveredOn == null).ToArray();
        if (account.Can(P.Checkups) && account.Can(P.Work))
        {
            foreach (var p in active.OrderBy(p => p.Title))
            foreach (var c in (p.Checkpoints ?? []).Where(c => DemoStore.CheckpointOpen(p, c, account.Name))
                         .OrderBy(c => c.Due).ThenBy(c => c.DueTime))
            {
                var by = c.RequestedById is string id ? store.PersonName(id) : "Admin";
                AddRow(Priorities, p.Title, $"{c.Title} · {c.DueLabel} · Requested by {by}", "Submit checkpoint",
                    () => TryAction(() => OpenDesignerProject(p.Id, c.Id, null, true)), "\uE823");
            }
        }
        Project? featured = null;
        if (account.Can(P.Finance) && !account.Can(P.Projects))
        {
            PriorityTitle.Text = "Collections";
            ActiveTitle.Text = "Recent projects";
            active = projects.OrderByDescending(p => p.Received).ToArray();
            var outstanding = active.Where(p => p.RemainingAmount > 0 || p.EffectiveFee == null && (p.DeliveredOn != null || p.EffectivePaid > 0)).OrderByDescending(p => p.DeliveredOn.HasValue).ToArray();
            ShowCollections(outstanding);
            foreach (var p in outstanding)
                AddRow(Priorities, p.Title, p.EffectiveFee == null ? "Fee missing · Balance unknown" : $"{p.ClientLabel}  ·  {p.RemainingLabel} remaining", p.EffectiveFee == null ? "Set fee" : "Records",
                    () => OpenHomeProject(p.Id, p.EffectiveFee != null), "\uE8C7");
        }
        else if (account.Can(P.Creative) && !account.Can(P.Projects) && !account.Can(P.Work))
        {
            PriorityTitle.Text = account.Role == DemoRole.Reviewer ? "Ready for review" : "Needs your direction";
            ActiveTitle.Text = "Recent handoffs";
            active = projects.OrderByDescending(p => p.Received).ToArray();
            var waiting = projects.Where(CreativeNeedsAttention).OrderBy(p => p.Routing?.Due ?? DateOnly.MaxValue).ToArray();
            featured = waiting.FirstOrDefault() ?? active.FirstOrDefault();
            if (featured != null) ShowHandoff(featured);
            foreach (var p in waiting.Where(p => p != featured))
            {
                var latest = p.CreativeDirections?.LastOrDefault();
                var status = latest == null ? "New brief" : latest.Decision == null ? $"Review version {latest.Version}" : "Changes requested";
                var due = p.Routing?.Due is DateOnly date ? $"  ·  Due {Project.FormatDate(date)}" : "";
                AddRow(Priorities, p.Title, status + due, account.Role == DemoRole.Reviewer ? "Review" : "Open",
                    () => OpenHomeProject(p.Id, true), "\uE790");
            }
        }
        else if (admin)
        {
            LoadAdminPriorities(projects);
            var focus = active.FirstOrDefault(p => p.FinalSubmissions?.LastOrDefault()?.Decision == ReviewDecision.ChangesRequested)
                ?? active.FirstOrDefault(p => NextAction(p) != ProjectAction.None) ?? active.FirstOrDefault();
            if (focus != null)
            {
                featured = focus;
                PaintCover(SpotlightCover, focus, 940);
                ShowSpotlight(focus, true);
            }
        }
        else
        {
            featured = active.Where(p => account.Can(P.Work) && p.IsDesignAvailableTo(account.Name)).OrderBy(p => p.FinalSubmissions?.LastOrDefault()?.Decision switch
            {
                ReviewDecision.ChangesRequested => 0,
                _ when p.FinalSubmissions?.LastOrDefault() is { Decision: null } => 2,
                _ => 1
            }).FirstOrDefault();
            if (featured != null)
            {
                PaintCover(SpotlightCover, featured, 940);
                ShowSpotlight(featured, false);
            }
        }
        if (!account.Can(P.Projects))
            foreach (var p in store.Projects)
                if (p.FinalSubmissions?.LastOrDefault() is { } latest && store.CanReviewSubmission(account, p, latest))
                    AddRow(Priorities, p.Title, $"Final submission v{latest.Version} · {latest.Designer}", "Review",
                        () => ShowSubmission(p, latest.Version), "\uE8A5");
        PriorityCard.Visibility = VisibleWhen(account.Role == DemoRole.Admin || Priorities.Children.Count > 0 || Spotlight.Visibility != Visibility.Visible);
        AgendaCard.Visibility = VisibleWhen(account.Can(P.Agenda));
        Grid.SetColumn(AgendaCard, Spotlight.Visibility == Visibility.Visible ? 2 : 0);
        Grid.SetColumnSpan(AgendaCard, Spotlight.Visibility == Visibility.Visible ? 1 : 3);
        Grid.SetColumnSpan(Spotlight, account.Can(P.Agenda) ? 1 : 3);
        Grid.SetColumn(ActiveCard, PriorityCard.Visibility == Visibility.Visible ? 2 : 0);
        Grid.SetColumnSpan(ActiveCard, PriorityCard.Visibility == Visibility.Visible ? 1 : 3);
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
        if (!string.IsNullOrWhiteSpace(store.Settings.StudioName)) HomeDate.Text += "    ·    " + store.Settings.StudioName;
        if (todaysItems.Count > 0)
            HomeDate.Text += $"    ·    {todaysItems.Count} agenda {(todaysItems.Count == 1 ? "item" : "items")} today";
        foreach (var item in todaysItems.Take(store.Settings.AgendaLimit))
        {
            var time = item.Time?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "Today";
            AddRow(HomeAgenda, item.Task, $"{time} · {item.ProjectTitle}", "", () => OpenAgendaItem(item), timeline: true);
        }
        if (todaysItems.Count == 0)
            HomeAgenda.Children.Add(Caption("Nothing scheduled for today."));
        if (todaysItems.Count > store.Settings.AgendaLimit)
            HomeAgenda.Children.Add(HomeButton($"View all {todaysItems.Count} items", () => MyDayNav.IsChecked = true, "Quiet"));

        foreach (var p in active.Where(p => p != featured).Take(4))
            AddRow(ActiveProjects, p.Title, admin && NextSteps(p) is { } steps ? steps : $"{p.ClientLabel}  ·  {p.Id}", account.Role switch
                {
                    DemoRole.Accountant => p.ReceivedLabel,
                    DemoRole.Creative or DemoRole.Reviewer => Project.FormatDate(p.Routing?.Due),
                    _ => p.DueLabel
                },
                () => OpenHomeProject(p.Id), status: HomeStatus(p), cover: true, checkpointProject: CanRequestFor(p) ? p : null, thumbnail: admin || account.Can(P.Work) && p.IsDesignAvailableTo(account.Name) ? p : null);
        ActiveCard.Visibility = VisibleWhen(ActiveProjects.Children.Count > 0 || admin || account.Can(P.Finance));
        Grid.SetColumnSpan(PriorityCard, ActiveCard.Visibility == Visibility.Visible ? 1 : 3);
        if (ActiveProjects.Children.Count == 0)
            ActiveProjects.Children.Add(Caption(account.Role == DemoRole.Designer ? "No other active assignments." : "No projects to display."));
    }

    private string HomeStatus(Project project) => project.AgendaStage != null && account.Role != DemoRole.Accountant ? project.Status : account.Role switch
    {
        DemoRole.Accountant when account.Can(P.Finance) => (project.AgendaStage == null ? "" : project.Status + " · ") + (project.RemainingAmount.HasValue ? project.RemainingLabel : "Fee pending"),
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
        foreach (var (project, action) in projects.Select(p => (Project: p, Action: NextAction(p))).OrderBy(item => item.Action))
        {
            if (action == ProjectAction.None) continue;
            var (detail, verb, glyph) = action switch
            {
                ProjectAction.ReviewFinal => ($"Final review · {project.FinalSubmissions![^1].Designer} · v{project.FinalSubmissions![^1].Version}", "Review", "\uE8A5"),
                ProjectAction.ReviewCheckup => ("Checkpoint or revision", "Review", "\uE8A5"),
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
            var more = HomeButton($"Show {rows.Length} more", "Quiet");
            more.Click += (_, _) =>
            {
                foreach (var row in rows) row.Visibility = Visibility.Visible;
                Priorities.Children.Remove(more);
            };
            Priorities.Children.Add(more);
        }
    }

    private string? NextSteps(Project project)
    {
        if (project.Lead == null || !project.DesignReleased || project.DeliveredOn != null) return null;
        var reviewer = store.ReviewerName(project);
        return project.FinalSubmissions?.LastOrDefault() switch
        {
            { Decision: null } => $"Waiting for {reviewer} to review",
            { Decision: ReviewDecision.ChangesRequested } => $"{project.Lead} revises · {reviewer} reviews",
            { Decision: ReviewDecision.Approved } => null,
            _ => $"{project.Lead} submits next · {reviewer} reviews"
        };
    }

    private void ShowCollections(Project[] outstanding)
    {
        Spotlight.Visibility = Visibility.Visible;
        HomeRender.Visibility = Visibility.Collapsed;
        var labels = SpotlightInfo.Children;
        labels.Add(Caption("Outstanding balances"));
        var totals = CurrencyTotals.Calculate(outstanding.Where(p => p.RemainingAmount > 0));
        foreach (var total in totals)
            labels.Add(new TextBlock { Text = $"{total.Currency}  {total.Remaining:N2}", FontWeight = FontWeights.Bold,
                FontSize = 25, TextWrapping = TextWrapping.Wrap });
        int missing = outstanding.Count(p => p.EffectiveFee == null);
        var pending = outstanding.Length - missing;
        if (outstanding.Length == 0) labels.Add(Caption("No outstanding balances."));
        if (pending > 0) labels.Add(Caption($"{pending} {(pending == 1 ? "project" : "projects")} awaiting payment"));
        if (missing > 0) labels.Add(Caption($"{missing} missing a fee"));
        labels.Add(HomeButton("Open accounting", () => AccountingNav.IsChecked = true, "Primary"));
    }

    private void ShowHandoff(Project p)
    {
        Spotlight.Visibility = Visibility.Visible;
        HomeRender.Visibility = Visibility.Collapsed;
        var labels = SpotlightInfo.Children;
        labels.Add(Caption(HomeStatus(p)));
        labels.Add(new TextBlock { Text = p.Title, FontSize = 29, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        labels.Add(Caption($"{p.ClientLabel}   ·   {p.Region}"));
        if (p.Routing?.Due is DateOnly due) labels.Add(Caption($"Creative due {Project.FormatDate(due)}"));
        var actions = new WrapPanel { Margin = new Thickness(0,12,0,0) };
        actions.Children.Add(HomeButton(account.Role == DemoRole.Reviewer && CreativeNeedsAttention(p) ? "Review direction" : "Open handoff",
            () => OpenHomeProject(p.Id, account.Role == DemoRole.Reviewer), "Primary"));
        actions.Children.Add(HomeButton("All handoffs", () => CreativeNav.IsChecked = true, "Mint"));
        labels.Add(actions);
    }

    private void PlaceCheckpoint(WrapPanel? actions, Project? project)
    {
        var host = (Panel?)actions ?? CheckpointFallback;
        if (HomeCheckpoint.Parent != host)
        {
            (HomeCheckpoint.Parent as Panel)?.Children.Remove(HomeCheckpoint);
            host.Children.Add(HomeCheckpoint);
        }
        HomeCheckpoint.Tag = project != null && CanRequestFor(project) ? project : null;
        HomeCheckpoint.Content = actions == null ? "Request checkpoint" : "Checkpoint";
        HomeCheckpoint.ToolTip = HomeCheckpoint.Tag is Project selected
            ? $"Request checkpoint for {selected.Title}" : "Request a checkpoint";
        HomeCheckpoint.Margin = actions == null ? new Thickness(8,0,8,0) : new Thickness(0,5,0,0);
    }

    private void ShowSpotlight(Project p, bool admin)
    {
        Spotlight.Visibility = Visibility.Visible;
        var latest = p.FinalSubmissions?.LastOrDefault();
        var labels = SpotlightInfo.Children;
        var top = new WrapPanel();
        var date = Caption(p.Due.HasValue ? $"Due {p.DueLabel}" : "No deadline");
        date.Margin = new Thickness(10, 4, 0, 0);
        top.Children.Add(new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(18),
            Background = Brushes.PeachPuff, Padding = new Thickness(12, 6, 12, 6),
            Child = new TextBlock { Text = HomeStatus(p), Foreground = Brushes.SaddleBrown, FontWeight = FontWeights.SemiBold }
        });
        top.Children.Add(date);
        labels.Add(top);
        labels.Add(new TextBlock { Text = p.Title, FontSize = admin ? 33 : 32, FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 12, 0, 3), TextWrapping = TextWrapping.Wrap });
        labels.Add(Caption($"{p.ClientLabel}  ·  {(admin ? p.Region : p.RoleFor(account.Name))}"));
        var next = !admin && latest is { Decision: ReviewDecision.ChangesRequested, ReviewComment: string comment }
            ? comment : NextSteps(p) ?? (admin ? DescribeNextAction(p, NextAction(p)) : null);
        if (!string.IsNullOrWhiteSpace(next))
        {
            var heading = Caption("Up next");
            heading.Margin = new Thickness(0, 12, 0, 0);
            labels.Add(heading);
            labels.Add(new Border
            {
                BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = (Brush)FindResource("Accent"),
                Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(12, 0, 0, 0),
                Child = new TextBlock { Text = next, TextWrapping = TextWrapping.Wrap, FontSize = 16,
                    MaxHeight = 88, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = next }
            });
        }
        var actions = new WrapPanel { Margin = new Thickness(0, admin ? 10 : 16, 0, 0) };
        labels.Add(actions);
        if (admin)
        {
            var review = NextAction(p) == ProjectAction.ReviewFinal;
            actions.Children.Add(HomeButton(review ? "Review submission" : "Open project  ↗", () => OpenHomeProject(p.Id, review), "Primary"));
            actions.Children.Add(HomeButton("View brief", () =>
            {
                OpenHomeProject(p.Id);
                ViewProjectBrief(this, new RoutedEventArgs());
            }, "Mint"));
            PlaceCheckpoint(actions, p);
            return;
        }
        if (account.Can(P.Deliver)) actions.Children.Add(HomeButton(latest is { Decision: null } ? "View submission" : latest?.Decision == ReviewDecision.ChangesRequested ? "Submit revision" : "Submit work",
            () => OpenHomeProject(p.Id, section: DesignerFinalPanel), "Primary"));
        actions.Children.Add(HomeButton("Open brief", () => OpenHomeProject(p.Id, section: DesignerDetail), "Mint"));
        PlaceCheckpoint(actions, p);
        actions.Children.Add(HomeButton("Ask AI", () => OpenHomeProject(p.Id, section: DesignerBriefChatPanel), "Quiet"));

    }

    private TextBlock Caption(string text, string brush = "Muted") => new()
    {
        Text = text, FontSize = 13, Foreground = (Brush)FindResource(brush), TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 4)
    };

    private Button HomeButton(string title, string style) =>
        new() { Content = title, Style = (Style)FindResource(style), Margin = new Thickness(0, 5, 6, 0) };

    private Button HomeButton(string title, Action action, string style)
    {
        var button = HomeButton(title, style);
        button.Click += (_, _) => action();
        return button;
    }

    private void AddRow(StackPanel host, string title, string detail, string verb, Action action,
        string glyph = "", string status = "", bool cover = false, bool timeline = false, Project? thumbnail = null, Project? checkpointProject = null)
    {
        var row = new DockPanel();
        if (thumbnail != null)
        {
            var image = new Border { Width = 72, Height = 48, CornerRadius = new CornerRadius(10), Margin = new Thickness(0,0,14,0) };
            row.Children.Add(image);
            PaintCover(image, thumbnail, 170);
        }
        else if (cover)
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
                CornerRadius = new CornerRadius(16), Padding = new Thickness(10, 6, 10, 6), VerticalAlignment = VerticalAlignment.Center,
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
        UIElement content = button;
        if (checkpointProject != null)
        {
            var shortcut = HomeButton("Checkpoint", () => RequestCheckpoint(checkpointProject), "Mint");
            shortcut.FontSize = 12;
            shortcut.VerticalAlignment = VerticalAlignment.Center;
            shortcut.Margin = new Thickness(6, 0, 0, 0);
            shortcut.Padding = new Thickness(10, 6, 10, 6);
            shortcut.ToolTip = $"Request checkpoint for {title}";
            AutomationProperties.SetName(shortcut, $"Request checkpoint for {title}");
            AutomationProperties.SetAutomationId(shortcut, $"ActiveCheckpoint-{checkpointProject.Id}");
            var line = new DockPanel();
            DockPanel.SetDock(shortcut, Dock.Right);
            line.Children.Add(shortcut);
            line.Children.Add(button);
            content = line;
        }
        host.Children.Add(new Border
        {
            BorderThickness = timeline ? new Thickness(3, 0, 0, 0) : new Thickness(0, host.Children.Count > 0 ? 1 : 0, 0, 0),
            BorderBrush = (Brush)FindResource(timeline ? "Accent" : "Line"),
            Margin = new Thickness(0, timeline ? 12 : 0, 0, 0), Child = content
        });
    }

    private void OpenHomeProject(string id, bool next = false, FrameworkElement? section = null)
    {
        var project = AccessibleProjects().FirstOrDefault(p => p.Id == id);
        if (project == null) return;
        if (account.Can(P.Finance) && !account.Can(P.Projects))
        {
            SelectAccountingProject(project);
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
                Dispatcher.InvokeAsync(() =>
                {
                    if (!section.IsVisible) return;
                    PageScroll.UpdateLayout();
                    var top = section.TranslatePoint(new Point(), PageScroll).Y;
                    PageScroll.ScrollToVerticalOffset(PageScroll.VerticalOffset + top - 12);
                }, System.Windows.Threading.DispatcherPriority.Loaded);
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
        var dialog = new Window { Owner = this, FontFamily = FontFamily, Background = Background, Title = "Search projects", Content = panel, Width = 500,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = 14 };
        var projects = AccessibleProjects().Concat(store.Projects.Where(p => p.FinalReviewerId == account.PersonId &&
            store.CanDecideFinal(account, p) && p.FinalSubmissions?.Length > 0)).DistinctBy(p => p.Id)
            .Select(p => new { p.Id, Label = $"{p.Title}   ·   {p.ClientLabel}   ·   {p.Id}" }).ToList();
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
            var selected = store.Projects.First(p => p.Id == selectedId);
            if (!account.Can(P.Projects) && store.CanDecideFinal(account, selected) &&
                selected.FinalSubmissions?.LastOrDefault() is { } last) ShowSubmission(selected, last.Version);
            else OpenHomeProject(selectedId);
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
