using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<BriefAttachment> intakeAttachments = [];
    private readonly Dictionary<string, ObservableCollection<BriefAttachment>> finalDrafts = [];
    private readonly DemoStore store;
    private readonly DemoAccount account;
    private readonly Action signOut;

    internal MainWindow(DemoStore store, DemoAccount account, Action signOut)
    {
        if (account.Role == DemoRole.Developer) throw new ArgumentException("Use the developer dashboard.");
        this.store = store;
        this.account = account;
        this.signOut = signOut;
        InitializeComponent();
        Closing += (_, e) => e.Cancel = packageOperationRunning;
        Closed += (_, _) =>
        {
            StopBriefSummaryJobs();
            briefChatRequest?.Cancel();
            ClearAssignmentAnalysis();
        };
        RefreshSessionName();
        ApplyPermissions();
        HomeNav.Visibility = Visibility.Visible;
        SearchButton.Visibility = VisibleWhen(account.Can(P.Projects) || account.Can(P.Work) ||
            account.Can(P.Finance) || account.Can(P.Creative));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Find, Key.K, ModifierKeys.Control));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, SearchProjects,
            (_, args) => args.CanExecute = SearchButton.Visibility == Visibility.Visible));
        SessionRole.Text = store.IsTeamLeader(account) ? "Design team leader" : account.RoleLabel;
        TeamCheckupsNav.Visibility = VisibleWhen(store.IsTeamLeader(account));

        IntakeNav.Visibility = VisibleWhen(account.Can(P.Intake) || account.Can(P.Assign));
        IntakeStep.Visibility = VisibleWhen(account.Can(P.Intake));
        AssignmentStep.Visibility = UnassignedNav.Visibility = VisibleWhen(account.Can(P.Assign));
        ProjectsNav.Visibility = VisibleWhen(account.Can(P.Projects));
        TeamNav.Visibility = VisibleWhen(account.Can(P.Team));
        CapacityNav.Visibility = VisibleWhen(account.Can(P.Capacity));
        CreativeNav.Visibility = VisibleWhen(account.Can(P.Creative));
        DesignerNav.Visibility = VisibleWhen(account.Can(P.Work));
        MyCheckupsNav.Visibility = VisibleWhen(account.Can(P.Checkups));
        MyDayNav.Visibility = VisibleWhen(account.Can(P.Agenda));
        MyDayNav.Content = account.Can(P.StudioAgenda) ? "Studio Agenda" : "My Day";
        MeetingsNav.Visibility = VisibleWhen(account.Can(P.Meetings));
        LeaveRequestsNav.Visibility = VisibleWhen(account.Can(P.Leave));
        AccountingNav.Visibility = VisibleWhen(account.CanViewFinance);
        AgenciesNav.Visibility = VisibleWhen(account.Can(P.Agencies));
        ReportsNav.Visibility = VisibleWhen(DemoStore.ReportKinds(account).Length > 0);
        NotificationsNav.Visibility = VisibleWhen(account.Can(P.Notifications));
        AttendanceStatusText.Visibility = ArrivalButton.Visibility = DepartureButton.Visibility = VisibleWhen(account.Can(P.Attendance));
        if (account.Can(P.Intake))
        {
            ClientName.SelectionChanged += (_, _) => UpdateIntakeClientFields();
            RefreshIntakeClients();
        }
        var prompts = new DeparturePrompts(this, CorrectionActions, store, account, () =>
        {
            RefreshAttendanceStatus();
            if (account.Can(P.Notifications)) LoadNotifications();
        });
        DepartureNotice.Click += (_, _) => prompts.Review();
        RefreshAttendanceStatus();
        var attendanceClock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        attendanceClock.Tick += (_, _) => RefreshAttendanceStatus();
        Activated += (_, _) => RefreshAttendanceStatus();
        Closed += (_, _) => attendanceClock.Stop();
        attendanceClock.Start();

        if (account.Role is DemoRole.Admin or DemoRole.Designer)
            OllamaChat.WarmupInBackground();

        if (account.CanViewFinance)
        {
            var currentMonth = StartOfMonth(DemoStore.CairoToday());
            AccountingMonthBox.ItemsSource = store.Projects.Select(project => StartOfMonth(project.Received))
                .Append(currentMonth).Distinct().OrderDescending().ToArray();
            AccountingMonthBox.SelectedItem = currentMonth;
        }

        if (account.Can(P.Projects) || account.Can(P.Intake))
        {
            RegionBox.ItemsSource = DemoStore.Regions;
            IntakeFiles.ItemsSource = intakeAttachments;
            ProductionRouteBox.ItemsSource = RouteChoices;
            AdviserScope.ItemsSource = AssignmentRulesWindow.ScopeChoices;
            AdviserComplexity.ItemsSource = new[] { "", "Simple", "Standard", "Complex" };
            if (account.Can(P.Projects)) RefreshAssignmentProjects();
            if (account.Can(P.Brief)) ResumeSavedBriefSummaries();
            if (!account.Can(P.Intake) && account.Can(P.Assign)) AssignmentStep.IsChecked = true;
        }
        if (account.Can(P.Work)) LoadDesignerProjects();
        HomeNav.IsChecked = true;

        if (account.Can(P.Notifications)) TryAction(() =>
        {
            if (account.Can(P.Checkups))
                store.EnsureCheckupReminders(account.Name);
            LoadNotifications();
            return "";
        });
        if (account.Can(P.Notifications)) Loaded += (_, _) => StartWorkspaceAlerts();
        if (account.Can(P.Downloads) && Environment.GetEnvironmentVariable("STUDIO_HUB_DEMO_DATA") is null)
            Loaded += (_, _) => TryAction(() =>
            {
                DesignerStartup.Register(account);
                int count = store.DownloadAssignments(account, DemoStore.DesignerRoot(account));
                return count == 0 ? "" : $"Downloaded {count} project(s) to Studio Hub on your desktop.";
            });
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Visibility: Visibility.Visible })
            return;

        HomePage.Visibility = HomeDate.Visibility = VisibleWhen(sender == HomeNav);
        PageTitle.Visibility = Visibility.Visible;
        HomeNew.Visibility = VisibleWhen(sender == HomeNav && account.Can(P.Intake));
        PageDescription.Visibility = VisibleWhen(sender != HomeNav);
        ProjectLinks.Visibility = VisibleWhen(!account.Can(P.Projects) || sender == ProjectsNav ||
            sender == IntakeNav || sender == UnassignedNav || sender == CreativeNav);
        TeamLinks.Visibility = VisibleWhen(!account.Can(P.Team) || sender == TeamNav ||
            sender == CapacityNav || sender == LeaveRequestsNav);
        CalendarLinks.Visibility = VisibleWhen(!account.Can(P.Agenda) || sender == MyDayNav || sender == MeetingsNav);
        IntakeAssignmentPage.Visibility = VisibleWhen(sender == IntakeNav);
        UnassignedPage.Visibility = VisibleWhen(sender == UnassignedNav);
        ProjectsPage.Visibility = VisibleWhen(sender == ProjectsNav);
        CreativePage.Visibility = VisibleWhen(sender == CreativeNav);
        DesignerPage.Visibility = VisibleWhen(sender == DesignerNav);
        MyCheckupsPage.Visibility = VisibleWhen(sender == MyCheckupsNav);
        if (sender == MyCheckupsNav)
            LoadMyCheckups();
        else if (MyCheckupHost.Child is not null)
        {
            MyCheckupHost.Child = null;
            ProjectCheckupHost.Child = DesignerCheckupPanel;
            DesignerCheckpointLabel.Visibility = DesignerCheckpointBox.Visibility = Visibility.Visible;
            SelectDesignerCheckup((DesignerGrid.SelectedItem as DesignerRow)?.Project);
        }
        MyDayPage.Visibility = VisibleWhen(sender == MyDayNav);
        NotificationsPage.Visibility = VisibleWhen(sender == NotificationsNav);
        AccountingPage.Visibility = VisibleWhen(sender == AccountingNav);
        TeamPage.Visibility = VisibleWhen(sender == TeamNav);
        CapacityPage.Visibility = VisibleWhen(sender == CapacityNav);
        LeaveRequestsPage.Visibility = VisibleWhen(sender == LeaveRequestsNav);
        MeetingsPage.Visibility = VisibleWhen(sender == MeetingsNav);
        (PageTitle.Text, PageDescription.Text) = sender switch
        {
            var nav when nav == HomeNav => ($"Hello, {SessionName.Text}", ""),
            var nav when nav == IntakeNav => ("Intake & Assignment", "Save a brief, then assign a lead now or return to it later."),
            var nav when nav == UnassignedNav => ("Unassigned Projects", "Choose a saved project that is waiting for a lead."),
            var nav when nav == ProjectsNav => ("Projects", "Select a project to view its details or open a review."),
            var nav when nav == CreativeNav => ("Creative handoffs", account.Role switch
            {
                DemoRole.Creative => "Read the brief and send your direction for review.",
                DemoRole.Reviewer => "Review the latest version and share your decision.",
                _ => "Review creative direction before releasing design work."
            }),
            var nav when nav == MyCheckupsNav => ("Check-ups", "Select a request to send files or view feedback."),
            var nav when nav == DesignerNav => ("My assignments", "View your briefs and submit final files for review."),
            var nav when nav == MyDayNav => account.Can(P.StudioAgenda)
                ? ("Studio Agenda", "Filter studio deadlines, handoffs, check-ups, reviews, meetings, and actions.")
                : ("My Day", "Open meetings, actions, check-ups, and deadlines."),
            var nav when nav == MeetingsNav => ("Meetings", "Review project meetings, minutes, and follow-up actions."),
            var nav when nav == NotificationsNav => ("Notifications", "Open project assignments, submissions, and review decisions."),
            var nav when nav == TeamNav => ("Team", "Manage profiles, availability and leave."),
            var nav when nav == LeaveRequestsNav => ("Days off", "View requests and supporting documents."),
            var nav when nav == CapacityNav => ("Capacity", "Choose a period for capacity or select a person to see project history."),
            _ => ("Accounting", "Review fees, payments, and balances by project intake month.")
        };
        LocationLabel.Text = sender == HomeNav ? "Home" : sender switch
        {
            var n when n == IntakeNav || n == UnassignedNav || n == CreativeNav || n == ProjectsNav => "Projects",
            var n when n == TeamNav || n == CapacityNav || n == LeaveRequestsNav => "People",
            var n when n == MeetingsNav || n == MyDayNav => "Calendar",
            var n when n == AccountingNav => "Finance",
            _ => "Inbox"
        };
        RefreshPageActions(sender);
        if (sender == HomeNav)
            LoadHome();
        if (sender == ProjectsNav)
        {
            SetProjectFocus(false);
            ProjectDetailsSection.IsSelected = true;
        }
        PageScroll.ScrollToTop();
        UnreadPopup.Visibility = Visibility.Collapsed;
        StatusText.Text = "";
        if (sender == CreativeNav)
            LoadCreativeWorkspace();
        if (sender == TeamNav)
            OpenTeam();
        if (sender == CapacityNav)
            OpenCapacity();
        if (sender == LeaveRequestsNav)
            LoadLeaveRequests();
        if (sender == MeetingsNav)
            LoadMeetings();
        if (account.Can(P.Checkups) && (sender == MyDayNav || sender == NotificationsNav))
        {
            TryAction(() =>
            {
                store.EnsureCheckupReminders(account.Name);
                LoadNotifications();
                return "";
            });
        }
        if (sender == MyDayNav)
            LoadMyDay();
        if (sender == IntakeNav && AssignmentStep.IsChecked == true)
        {
            LoadAdviserProject((AssignmentProject.SelectedItem as Project)?.Id);
            _ = PrefillDeadlineAsync();
        }
        else
            ClearAssignmentAnalysis();
        if (sender == ProjectsNav)
            LoadAdviceHistory(ProjectsGrid.SelectedItem as Project);
    }

    private void SignOut(object sender, RoutedEventArgs e) => signOut();

    private void LoadNotifications(ReviewNotification? selected = null)
    {
        var notices = store.NotificationsFor(account);
        int corrections = store.PendingReviews(account).Length;
        DepartureNotice.Visibility = VisibleWhen(corrections > 0);
        DepartureNotice.Content = $"Review departure requests ({corrections})";
        int unread = notices.Count(notice => !notice.IsRead) + corrections;
        NotificationsNav.Content = unread == 0 ? "Notifications" : $"Notifications ({unread})";
        NotificationsGrid.ItemsSource = notices;
        NotificationsGrid.Visibility = VisibleWhen(notices.Count > 0);
        NotificationsEmpty.Visibility = VisibleWhen(notices.Count == 0 && corrections == 0);
        var matching = selected is null ? null : notices.FirstOrDefault(notice =>
            notice.ProjectId == selected.ProjectId && notice.Version == selected.Version && notice.NoticeId == selected.NoticeId);
        NotificationsGrid.SelectedItem = matching ?? notices.FirstOrDefault();
    }

    private void NotificationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var notice = NotificationsGrid.SelectedItem as ReviewNotification;
        string commentLabel = notice?.Kind == ProjectNoticeKind.ClientFeedbackRequested ? "Client comments" : "Review comments";
        NotificationComments.Text = notice?.Comments is string comments ? $"{commentLabel}\n{comments}" : "";
        NotificationComments.Visibility = VisibleWhen(NotificationComments.Text.Length > 0);
        NotificationActions.Visibility = VisibleWhen(notice is not null);
        MarkNotificationButton.IsEnabled = notice is { IsRead: false };
        OpenNotificationButton.Content = notice?.Kind == ProjectNoticeKind.FeesReady ? "_Open in Accounting"
            : notice?.MeetingId is not null ? "_Open meeting"
            : notice?.LeaveRequestId is not null ? "_Open days-off request" : "_Open project";
    }

    private void MarkNotificationRead(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var notice = NotificationsGrid.SelectedItem as ReviewNotification;
        if (notice is null)
            return "";
        store.MarkNotificationRead(account, notice);
        LoadNotifications(notice);
        return "Notification marked as read.";
    });

    private void OpenNotification(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (NotificationsGrid.SelectedItem is not ReviewNotification notice)
            return "";
        return OpenNotice(notice);
    });

    private string OpenNotice(ReviewNotification notice)
    {
        store.MarkNotificationRead(account, notice);
        LoadNotifications(notice);
        if (notice.Kind == ProjectNoticeKind.FeesReady && account.Can(P.Finance))
        {
            var delivered = store.Projects.FirstOrDefault(project => project.Id == notice.ProjectId && project.DeliveredOn is not null);
            if (delivered is null)
                return "This delivered project is unavailable.";
            AccountingNav.IsChecked = true;
            AccountingMonthBox.SelectedItem = StartOfMonth(delivered.Received);
            LoadAccountingProjects(delivered.Id);
            Dispatcher.BeginInvoke(new Action(() => AccountingEditor.BringIntoView()));
            return "";
        }
        if (notice.MeetingId is Guid meetingId)
            return OpenMeeting(meetingId, notice.MeetingActionId);
        if (notice.LeaveRequestId is Guid requestId)
        {
            LeaveRequestsNav.IsChecked = true;
            LoadLeaveRequests(requestId);
            return "";
        }
        if (notice.Kind == ProjectNoticeKind.ProjectUpdatePosted)
            return OpenProjectUpdate(notice);
        if (notice.Kind is ProjectNoticeKind.CreativeAssigned or ProjectNoticeKind.CreativeScheduleChanged
            or ProjectNoticeKind.CreativeSubmitted or ProjectNoticeKind.CreativeReviewed)
        {
            var project = store.Projects.FirstOrDefault(item => item.Id == notice.ProjectId);
            if (project is null)
                return "This project is no longer available.";
            if (account.Can(P.Assign) && notice.Kind == ProjectNoticeKind.CreativeScheduleChanged)
            {
                RefreshAssignmentProjects(project.Id);
                ShowAssignment(project);
                CreativeRoutingPanel.IsExpanded = true;
                return "";
            }
            if (!DemoStore.CanOpenCreative(project, account))
                return "This creative handoff is no longer available to you.";
            CreativeNav.IsChecked = true;
            LoadCreativeWorkspace(project.Id, notice.Version);
            if (notice.Kind is ProjectNoticeKind.CreativeSubmitted or ProjectNoticeKind.CreativeReviewed)
                Dispatcher.BeginInvoke(new Action(() => CreativeVersionDetails.BringIntoView()));
            return "";
        }
        if (account.Can(P.Projects))
        {
            ProjectsNav.IsChecked = true;
            RefreshAssignmentProjects(notice.ProjectId);
            if (notice.Kind == ProjectNoticeKind.CheckupSubmitted)
            {
                AdminCheckupBox.SelectedItem = AdminCheckupBox.Items.OfType<ProjectCheckup>()
                    .FirstOrDefault(checkup => checkup.Version == notice.Version);
                OpenAdminProjectTab(AdminCheckupSection);
            }
            else
            {
                AdminVersionBox.SelectedItem = AdminVersionBox.Items.OfType<FinalSubmission>()
                    .FirstOrDefault(submission => submission.Version == notice.Version);
                OpenAdminProjectTab(AdminFinalSection);
            }
        }
        else
            return OpenDesignerProject(notice.ProjectId, notice.CheckpointId, notice.Version,
                notice.CheckpointId.HasValue || notice.ClientFeedbackId.HasValue
                || notice.Kind == ProjectNoticeKind.CheckupReviewed, notice.ClientFeedbackId);
        return "";
    }

    private void AddOriginals(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "Add original brief files" };
        if (dialog.ShowDialog(this) != true)
            return;

        TryAction(() =>
        {
            AttachFiles(intakeAttachments, dialog.FileNames);
            UpdateIntakeFiles();
            return $"{dialog.FileNames.Length} original file(s) added.";
        });
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add a brief folder" };
        if (dialog.ShowDialog(this) != true)
            return;

        TryAction(() => AttachFolder(dialog.FolderName));
    }

    private string AttachFolder(string folderPath)
    {
        var attachment = BriefFolder.Archive(folderPath, RemainingAttachmentBytes(intakeAttachments));
        intakeAttachments.Add(attachment);
        UpdateIntakeFiles();
        return $"Added {attachment.Name}.";
    }

    private static void AttachFiles(ObservableCollection<BriefAttachment> attachments, IEnumerable<string> paths)
    {
        var selected = new List<BriefAttachment>();
        long remaining = RemainingAttachmentBytes(attachments);
        foreach (string path in paths)
        {
            using var source = File.OpenRead(path);
            if (source.Length > remaining)
                throw new ArgumentException("The files exceed the remaining space in the 10 MB attachment limit.");

            var bytes = new byte[(int)source.Length];
            source.ReadExactly(bytes);
            remaining -= bytes.Length;
            selected.Add(new BriefAttachment(Path.GetFileName(path), bytes));
        }

        foreach (var file in selected)
            attachments.Add(file);
    }

    private static long RemainingAttachmentBytes(IEnumerable<BriefAttachment> attachments) =>
        DemoStore.AttachmentLimit - attachments.Sum(file => (long)file.Content.Length);

    private void RemoveSelectedOriginal(object sender, RoutedEventArgs e)
    {
        if (IntakeFiles.SelectedIndex >= 0)
            intakeAttachments.RemoveAt(IntakeFiles.SelectedIndex);
        UpdateIntakeFiles();
        StatusText.Text = "";
    }

    private void IntakeFileChanged(object sender, SelectionChangedEventArgs e) =>
        RemoveOriginal.IsEnabled = IntakeFiles.SelectedItem is not null;

    private void UpdateIntakeFiles()
    {
        IntakeFiles.Visibility = VisibleWhen(intakeAttachments.Count > 0);
        RemoveOriginal.Visibility = IntakeFiles.Visibility;
        BriefSourcesChanged(attachmentsChanged: true);
    }

    private void CreateProject(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        bool summaryPending = intakeSummaryJob is { Cancellation.IsCancellationRequested: false };
        var client = ClientName.SelectedItem as IntakeClientChoice ?? throw new ArgumentException("Choose a client or agency.");
        string agency = client.IsOther ? IntakeOtherClientName.Text : client.Agency;
        var project = store.Create(ProjectTitle.Text, agency, RegionBox.SelectedItem as string ?? "",
            client.IsOther, BriefText.Text, MissingText.Text, intakeAttachments, BriefSummaryBox.Text, intakeSuggestedDeadline,
            summaryPending, intakeAnalysis, actorId: account.PersonId);
        MoveSummaryToProject(project.Id);
        intakeAutoSummary = false;
        ProjectTitle.Clear();
        ClientName.SelectedIndex = -1;
        IntakeOtherClientName.Clear();
        RefreshIntakeClients();
        RegionBox.SelectedIndex = -1;
        BriefText.Clear();
        ResetBriefSummary();
        IntakeSummaryPanel.IsExpanded = false;
        IntakeNotesPanel.IsExpanded = false;
        MissingText.Clear();
        intakeAttachments.Clear();
        UpdateIntakeFiles();
        if (account.Can(P.Projects)) RefreshAssignmentProjects(project.Id);
        if (!account.Can(P.Assign)) return $"{project.Id} saved.";
        ShowAssignment(project);
        if (project.EffectiveRoute == ProductionRoute.CreativeFirst)
        {
            string assignment = project.Routing?.LeadId is string lead
                ? $"assigned to {store.PersonName(lead)} for creative direction"
                : "sent to Creative first and needs a creative lead";
            return $"{project.Id} saved and {assignment}.";
        }
        return $"{project.Id} saved. Assign it now or leave it in Unassigned Projects.";
    });

    private void AssignmentProjectChanged(object sender, SelectionChangedEventArgs e) => LoadAssignmentProject();

    private void LoadAssignmentProject()
    {
        ClearAssignmentAnalysis();
        var selected = AssignmentProject.SelectedItem as Project;
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        ShowAssignmentAnalysis(project);
        LoadRoutingControls(project);
        LeadBox.ItemsSource = store.DesignChoices(project?.Lead is string lead ? [lead] : []);
        LeadBox.SelectedValue = project?.Lead;
        SetContributorChoices(project?.Contributors ?? []);
        AssignmentContributors.IsExpanded = project?.Contributors is { Length: > 0 };
        SetAssignmentDeadline(project?.Due, project?.SuggestedDeadline);
        DesignerWorkloadGrid.ItemsSource = DesignerLeadAdvisor.GetWorkloads(store, project?.Id, DemoStore.CairoToday());
        SuggestLeadButton.IsEnabled = project is not null;
        LoadAdviserProject(project?.Id);
        if (IntakeNav.IsChecked == true && AssignmentStep.IsChecked == true)
            _ = PrefillDeadlineAsync();
    }

    private void EditSelectedAssignment(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is Project project)
            ShowAssignment(project);
    }

    private void OpenUnassignedProject(object sender, RoutedEventArgs e)
    {
        if (UnassignedGrid.SelectedItem is Project project)
            ShowAssignment(project);
    }

    private void UnassignedProjectChanged(object sender, SelectionChangedEventArgs e) =>
        AssignUnassignedButton.IsEnabled = UnassignedGrid.SelectedItem is Project;

    private void ShowAssignment(Project project)
    {
        AssignmentProject.SelectedItem = project;
        IntakeNav.IsChecked = true;
        AssignmentStep.IsChecked = true;
        PageScroll.ScrollToTop();
    }

    private void LeadChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LeadBox.SelectedValue is string && ProductionRouteBox.SelectedItem is RouteChoice { Route: ProductionRoute.Undecided })
            ProductionRouteBox.SelectedItem = RouteChoices.Single(choice => choice.Route == ProductionRoute.DirectToDesigner);
        SetContributorChoices(ContributorBox.SelectedItems.OfType<DemoPerson>().Select(person => person.Id).ToArray());
    }

    private void SetContributorChoices(IEnumerable<string> selected)
    {
        var current = (AssignmentProject.SelectedItem as Project)?.Contributors ?? [];
        var retained = selected.ToHashSet();
        var choices = store.DesignChoices(current).Where(person => !Equals(person.Id, LeadBox.SelectedValue)).ToArray();
        ContributorBox.ItemsSource = choices;
        foreach (var contributor in choices.Where(person => retained.Contains(person.Id)))
            ContributorBox.SelectedItems.Add(contributor);
    }

    private void SaveAssignment(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = AssignmentProject.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        if (currentAdvice is { Route: null } && project.EffectiveRoute == ProductionRoute.Undecided
            && ProductionRouteBox.SelectedItem is RouteChoice { Route: ProductionRoute.Undecided })
        {
            CreativeRoutingPanel.IsExpanded = true;
            throw new ArgumentException("Choose and save a production route before confirming the team.");
        }
        if (ProductionRouteBox.SelectedItem is RouteChoice route && route.Route != project.EffectiveRoute
            && !(project.EffectiveRoute == ProductionRoute.Undecided && route.Route == ProductionRoute.DirectToDesigner))
            throw new ArgumentException("Save the production route before saving the design assignment.");
        var date = DeadlineBox.Date ?? throw new ArgumentException("Choose the design deadline.");
        if (unconfirmedDeadline == date)
            throw new ArgumentException("Choose a date or select Use suggested date before saving the assignment.");
        var updated = store.Assign(project.Id, LeadBox.SelectedValue as string,
            ContributorBox.SelectedItems.OfType<DemoPerson>().Select(person => person.Id), date, currentAdvice?.Id, AdviserNoteBox.Text, actorId: account.PersonId);
        AdviserNoteBox.Clear();
        RefreshAssignmentProjects(updated.Id);
        return updated.DesignReleased ? $"Assignment saved for {updated.Id}."
            : $"Design assignment saved for {updated.Id}. It will open for the designer after creative approval.";
    });

    private void LoadDesignerProjects(string? projectId = null)
    {
        var assignments = store.Projects.Where(project => project.IsDesignAvailableTo(account.Name))
            .OrderBy(project => project.DeliveredOn.HasValue).ThenBy(project => project.Due)
            .Select(project => new DesignerRow(project, project.RoleFor(account.Name)))
            .ToArray();
        DesignerGrid.ItemsSource = assignments;
        DesignerGrid.SelectedItem = assignments.FirstOrDefault(row => row.Id == projectId) ?? assignments.FirstOrDefault();
        DesignerGrid.Visibility = VisibleWhen(assignments.Length > 0);
        DesignerEmpty.Visibility = VisibleWhen(assignments.Length == 0);
    }

    private void DesignerProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = DesignerGrid.SelectedItem as DesignerRow;
        DesignerDetail.Visibility = VisibleWhen(row is not null);
        SetAnalysisButton(DesignerAnalysisButton, row?.Project.Analysis);
        ShowProjectUpdates(DesignerUpdatesPanel, DesignerUpdateFeed, row?.Project);
        LoadDesignerCreativeHandoff(row?.Project);
        SelectDesignerCheckup(row?.Project);
        SelectDesignerBriefChat(row?.Project);
        if (row is null)
        {
            DesignerFiles.ItemsSource = null;
            FinalDraftFiles.ItemsSource = null;
            UpdateFinalDraft();
            return;
        }

        var project = row.Project;
        DesignerDetailTitle.Text = project.Title;
        DesignerDetailMeta.Text = $"{project.Id}  ·  {project.ClientLabel}  ·  {project.Region}  ·  Due {project.DueLabel}";
        DesignerBrief.Text = string.IsNullOrEmpty(project.Brief) ? "See the original files for the brief." : project.Brief;
        DesignerSummary.Text = project.BriefSummary ?? "";
        DesignerSummaryPanel.Visibility = VisibleWhen(DesignerSummary.Text.Length > 0);
        DesignerMissing.Text = $"Missing information: {project.MissingDetails}";
        DesignerMissing.Visibility = VisibleWhen(!string.IsNullOrEmpty(project.MissingDetails));
        DesignerTeam.Text = $"Lead: {project.LeadLabel}  ·  Contributors: {project.TeamLabel}";
        DesignerFiles.ItemsSource = project.Attachments;
        DesignerFiles.SelectedIndex = project.Attachments.Length > 0 ? 0 : -1;
        DesignerFiles.Visibility = VisibleWhen(project.Attachments.Length > 0);
        ExportButton.Visibility = DesignerFiles.Visibility;
        NoOriginals.Visibility = VisibleWhen(project.Attachments.Length == 0);
        var latest = project.FinalSubmissions?.LastOrDefault();
        DesignerSubmissionStatus.Text = latest is null ? "No files submitted yet." : latest.Label;
        bool isApproved = latest?.Decision == ReviewDecision.Approved;
        DesignerFinalShortcut.Content = latest?.Decision == ReviewDecision.ChangesRequested
            ? "Open _final revision" : isApproved ? "View _final approval" : "Go to _final submission";
        var feedback = isApproved ? latest : project.FinalSubmissions?.LastOrDefault(version => version.Decision == ReviewDecision.ChangesRequested);
        DesignerFeedback.Text = feedback?.ReviewComment is string comment ? $"Review comments for version {feedback.Version}\n{comment}" : "";
        DesignerFeedback.Visibility = VisibleWhen(DesignerFeedback.Text.Length > 0);
        FinalDraftEditor.Visibility = VisibleWhen(!isApproved);
        FinalDraftFiles.ItemsSource = isApproved ? null : GetFinalDraft();
        UpdateFinalDraft();
    }

    private void DesignerFileChanged(object sender, SelectionChangedEventArgs e) =>
        ExportButton.IsEnabled = DesignerFiles.SelectedItem is BriefAttachment;

    private void ExportOriginal(object sender, RoutedEventArgs e)
    {
        if (DesignerFiles.SelectedItem is BriefAttachment file)
            SaveAttachment(file, "Save a copy of the original");
    }

    private void SaveAttachment(BriefAttachment file, string title)
    {
        var dialog = new SaveFileDialog { FileName = file.Name, Title = title };
        if (dialog.ShowDialog(this) == true)
        {
            TryAction(() =>
            {
                File.WriteAllBytes(dialog.FileName, file.Content);
                return $"Saved a copy of {file.Name}.";
            });
        }
    }

    private ObservableCollection<BriefAttachment> GetFinalDraft()
    {
        var row = DesignerGrid.SelectedItem as DesignerRow ?? throw new ArgumentException("Select an assignment.");
        if (!finalDrafts.TryGetValue(row.Id, out var files))
        {
            files = [];
            finalDrafts.Add(row.Id, files);
        }
        return files;
    }

    private void AddFinalFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "Add final files" };
        if (dialog.ShowDialog(this) != true)
            return;

        TryAction(() =>
        {
            AttachFiles(GetFinalDraft(), dialog.FileNames);
            UpdateFinalDraft();
            return $"{dialog.FileNames.Length} final file(s) added.";
        });
    }

    private void UseDesktopFinal(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (DesignerGrid.SelectedItem is not DesignerRow row) throw new ArgumentException("Select a project.");
        string folder = Path.Combine(DemoStore.DesktopProjectPath(DemoStore.DesignerRoot(account), row.Project), "final submission");
        if (!Directory.Exists(folder)) throw new ArgumentException("The desktop folder is unavailable. Use Add final folder to select your files.");
        return AttachFinalFolder(folder);
    });

    private void AddFinalFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add a final files folder" };
        if (dialog.ShowDialog(this) == true)
            TryAction(() => AttachFinalFolder(dialog.FolderName));
    }

    private string AttachFinalFolder(string folderPath)
    {
        var files = GetFinalDraft();
        var attachment = BriefFolder.Archive(folderPath, RemainingAttachmentBytes(files));
        files.Add(attachment);
        UpdateFinalDraft();
        return $"Added {attachment.Name}.";
    }

    private void RemoveFinalFile(object sender, RoutedEventArgs e)
    {
        if (FinalDraftFiles.SelectedIndex >= 0)
            GetFinalDraft().RemoveAt(FinalDraftFiles.SelectedIndex);
        UpdateFinalDraft();
        StatusText.Text = "";
    }

    private void FinalDraftFileChanged(object sender, SelectionChangedEventArgs e) =>
        RemoveFinalButton.IsEnabled = FinalDraftFiles.SelectedItem is BriefAttachment;

    private void UpdateFinalDraft()
    {
        bool hasFiles = FinalDraftFiles.Items.Count > 0;
        FinalDraftFiles.Visibility = VisibleWhen(hasFiles);
        SubmitFinalButton.IsEnabled = hasFiles;
    }

    private void SubmitFinal(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var row = DesignerGrid.SelectedItem as DesignerRow ?? throw new ArgumentException("Select an assignment.");
        var submission = store.SubmitFinal(row.Id, account.Name, GetFinalDraft());
        finalDrafts.Remove(row.Id);
        LoadDesignerProjects(row.Id);
        return $"Version {submission.Version} submitted for admin review.";
    });

    private void RefreshAssignmentProjects(string? projectId = null)
    {
        AssignmentProject.ItemsSource = store.Projects;
        var selected = store.Projects.FirstOrDefault(project => project.Id == projectId) ?? store.Projects.FirstOrDefault();
        AssignmentProject.SelectedItem = selected;
        var projects = store.Projects.OrderBy(project => NextAction(project) switch
        {
            ProjectAction.ReviewFinal or ProjectAction.ReviewCheckup or ProjectAction.ReviewCreative => 0,
            ProjectAction.ReviewSchedule or ProjectAction.AssignCreative or ProjectAction.AssignDesign => 1,
            _ => 2
        }).ToArray();
        ProjectsGrid.ItemsSource = projects;
        ProjectsGrid.SelectedItem = projects.FirstOrDefault(project => project.Id == projectId) ?? projects.FirstOrDefault();
        ProjectsTotals.Text = ProjectTotals(store.Projects);
        var unassigned = store.Projects.Where(project => project.Lead is null).ToArray();
        UnassignedGrid.ItemsSource = unassigned;
        UnassignedGrid.SelectedItem = unassigned.FirstOrDefault(project => project.Id == projectId) ?? unassigned.FirstOrDefault();
        UnassignedCount.Text = unassigned.Length == 0 ? "No projects awaiting assignment"
            : $"{unassigned.Length} {(unassigned.Length == 1 ? "project" : "projects")} awaiting assignment";
    }

    private void AdminProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        var project = ProjectsGrid.SelectedItem as Project;
        UpdateProjectNextAction(project);
        UpdateLegacyContractButtons();
        LoadOverview(project);
        LoadAdviceHistory(project);
        LoadAdminUpdates(project);
        LoadAdminMemory(project);
        EditDeadlineButton.IsEnabled = project is not null;
        AdminProjectWorkspace.Visibility = VisibleWhen(project is not null);
        SelectAdminCheckups(project);
        SelectAdminSchedule(project);
        SelectAdminClientFeedback(project);
        ProjectsDetail.Text = project is not null
            ? $"Received {project.ReceivedLabel}  ·  Contributors: {project.TeamLabel}\n{ProjectDates(project)}" : "";
        SelectProjectSummary(project);
        AdminFinalReview.Visibility = VisibleWhen(project is not null);
        var versions = project?.FinalSubmissions ?? [];
        var hasSubmissions = versions.Length > 0;
        AdminSubmissionControls.Visibility = VisibleWhen(hasSubmissions);
        NoFinalSubmissions.Visibility = VisibleWhen(!hasSubmissions);
        AdminVersionBox.ItemsSource = versions.Reverse().ToArray();
        AdminVersionBox.SelectedIndex = hasSubmissions ? 0 : -1;
    }

    private void AdminVersionChanged(object sender, SelectionChangedEventArgs e)
    {
        var submission = AdminVersionBox.SelectedItem as FinalSubmission;
        AdminVersionDates.Text = submission is null ? "" :
            $"Submitted on: {Project.FormatDate(submission.SubmittedOn)}  ·  Approved on: {Project.FormatDate(submission.Decision == ReviewDecision.Approved ? submission.ReviewedOn : null)}";
        AdminFinalFiles.ItemsSource = submission?.Files;
        AdminFinalFiles.SelectedIndex = submission is null ? -1 : 0;
        var project = ProjectsGrid.SelectedItem as Project;
        bool canDecide = submission is { Decision: null } && submission.Version == project?.FinalSubmissions?.LastOrDefault()?.Version;
        AdminCommentsBox.Clear();
        AdminDecisionActions.Visibility = VisibleWhen(canDecide);
        AdminSavedFeedback.Text = submission?.ReviewComment is string comment ? $"Review comments\n{comment}" : "";
        AdminSavedFeedback.Visibility = VisibleWhen(AdminSavedFeedback.Text.Length > 0);
    }

    private void AdminFinalFileChanged(object sender, SelectionChangedEventArgs e) =>
        SaveFinalButton.IsEnabled = AdminFinalFiles.SelectedItem is BriefAttachment;

    private void SaveFinalFile(object sender, RoutedEventArgs e)
    {
        if (AdminFinalFiles.SelectedItem is BriefAttachment file)
            SaveAttachment(file, "Save a copy of the submitted file");
    }

    private void ApproveFinal(object sender, RoutedEventArgs e) => SaveReviewDecision(ReviewDecision.Approved);

    private void SendBackFinal(object sender, RoutedEventArgs e) => SaveReviewDecision(ReviewDecision.ChangesRequested);

    private void SaveReviewDecision(ReviewDecision decision) => TryAction(() =>
    {
        var project = ProjectsGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var submission = AdminVersionBox.SelectedItem as FinalSubmission ?? throw new ArgumentException("Select a submitted version.");
        store.DecideFinal(project.Id, submission.Version, decision, AdminCommentsBox.Text);
        RefreshAssignmentProjects(project.Id);
        return decision == ReviewDecision.Approved
            ? $"Version {submission.Version} approved and delivery recorded."
            : $"Version {submission.Version} sent back to the designer.";
    });

    private static string ProjectDates(Project project) =>
        $"Initial deadline: {project.InitialDeadlineLabel}  ·  Submitted on: {project.SubmittedOnLabel}  ·  Delivered on: {project.DeliveredOnLabel}";

    private static DateOnly StartOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    private void AccountingMonthChanged(object sender, SelectionChangedEventArgs e)
    {
        StatusText.Text = "";
        LoadAccountingProjects();
    }

    private void LoadAccountingProjects(string? projectId = null)
    {
        if (AccountingMonthBox.SelectedItem is not DateOnly month)
            return;

        var projects = store.Projects.Where(project => StartOfMonth(project.Received) == month).ToArray();
        AccountingGrid.ItemsSource = projects;
        AccountingGrid.SelectedItem = projects.FirstOrDefault(project => project.Id == projectId) ?? projects.FirstOrDefault();
        if (projects.Length == 0)
            AccountingDetail.Text = "No projects were received this month.";
        AccountingTotals.Text = ProjectTotals(projects);
        var currencyTotals = CurrencyTotals.Calculate(projects).ToArray();
        AccountingCurrencyGrid.ItemsSource = currencyTotals;
        AccountingCurrencyGrid.Visibility = VisibleWhen(currencyTotals.Length > 0);
        NoAccountingTotals.Visibility = VisibleWhen(currencyTotals.Length == 0);
    }

    private static string ProjectTotals(IReadOnlyList<Project> projects)
    {
        int awaiting = projects.Count(project => project.Lead is null);
        int delivered = projects.Count(project => project.DeliveredOn is not null);
        return $"{projects.Count} projects   ·   {awaiting} awaiting assignment   ·   {projects.Count - awaiting - delivered} assigned   ·   {delivered} delivered";
    }

    private void ExportAccountingCsv(object sender, RoutedEventArgs e)
    {
        if (AccountingMonthBox.SelectedItem is not DateOnly month)
            return;

        var dialog = new SaveFileDialog
        {
            Title = "Download monthly accounting CSV",
            FileName = $"StudioHub-Accounting-{month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.csv",
            DefaultExt = ".csv",
            Filter = "CSV files (*.csv)|*.csv"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        TryAction(() =>
        {
            AccountingCsv.Write(dialog.FileName, AccountingGrid.Items.OfType<Project>().ToArray());
            return $"Saved {dialog.SafeFileName}.";
        });
    }

    private void AccountingProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        var project = AccountingGrid.SelectedItem as Project;
        AccountingEditor.Visibility = VisibleWhen(project is not null);
        if (project is null)
        {
            AccountingDetail.Text = "Select a project to view or edit its accounting details.";
            return;
        }

        AccountingDetail.Text = $"Received {project.ReceivedLabel}  ·  Contributors: {project.TeamLabel}  ·  Current deadline: {project.DueLabel}\n{ProjectDates(project)}";
        AccountingEditorTitle.Text = $"{project.Id}  ·  {project.Title}";
        FeeBox.Text = project.EffectiveFee?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        CurrencyBox.Text = project.EffectiveCurrency ?? DemoStore.RegionalCurrency(project.Region) ?? "";
        PaidBox.Text = project.Finance is null ? project.PaidAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "" :
            project.EffectivePaid.ToString("0.00", CultureInfo.InvariantCulture);
        FeeBox.IsReadOnly = CurrencyBox.IsReadOnly = PaidBox.IsReadOnly = !account.Can(P.Fees) || project.Finance is not null;
        SaveAccountingButton.Visibility = VisibleWhen(account.Can(P.Fees) && project.Finance is null);
        RemainingAmountText.Text = project.RemainingLabel;
    }

    private void SaveAccounting(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = AccountingGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        if (!account.Can(P.Fees)) throw new ArgumentException("Only Accounting can edit fees.");
        store.UpdateAccounting(project.Id, ReadAmount(FeeBox.Text, "total fee"), CurrencyBox.Text,
            ReadAmount(PaidBox.Text, "paid amount"));
        LoadAccountingProjects(project.Id);
        return $"Accounting details saved for {project.Id}.";
    });

    private static decimal? ReadAmount(string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            return amount;
        throw new ArgumentException($"Enter the {label} as a number, using a decimal point for cents.");
    }

    private void TryAction(Func<string> action)
    {
        try
        {
            StatusText.Text = action();
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = error.Message;
        }
    }

    private static Visibility VisibleWhen(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;
}

public sealed record DesignerRow(Project Project, string RoleLabel)
{
    public string Id => Project.Id;
    public string Title => Project.Title;
    public string DueLabel => Project.DueLabel;
}

