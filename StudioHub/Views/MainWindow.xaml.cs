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
    private readonly ArabicPreparation arabicPreparation;
    private readonly DemoAccount account;
    private readonly Action signOut;

    internal MainWindow(DemoStore store, DemoAccount account, Action signOut)
    {
        if (account.Role == DemoRole.Developer) throw new ArgumentException("Use the developer dashboard.");
        this.store = store;
        arabicPreparation=new(store);
        this.account = account;
        this.signOut = signOut;
        InitializeComponent();
        if(store.Connected)
        {
            IntakeFileHint.Text=FinalFileHint.Text="Files or a folder · up to 256 GB each · automatic resume";
            store.FileProgress+=TransferStatus;
            Closed+=(_,_)=>store.FileProgress-=TransferStatus;
        }
        foreach (var field in new FrameworkElement[] { BriefSummaryBox, ProjectSummary, DesignerSummary, CreativeConfirmedSummary, BriefRevisedSummaryBox })
            _ = new SummaryLanguage(field,arabicPreparation);
        WorkspaceDialogs.ConnectProfile(this, ProfilePanel, ProfileButton, RefreshAttendanceStatus);
        Closing += (_, e) => e.Cancel = packageOperationRunning;
        Closed += (_, _) =>
        {
            StopBriefSummaryJobs();
            arabicPreparation.Dispose();
            briefChatRequest?.Cancel();
            ClearAssignmentAnalysis();
        };
        RefreshSessionName();
        ApplyPermissions();
        ConfigureLayout();
        Closed += (_, _) => reports?.Dispose();
        HomeNav.Visibility = Visibility.Visible;
        SearchButton.Visibility = VisibleWhen(account.Can(P.Projects) || account.Can(P.Work) ||
            account.Can(P.Finance) || account.Can(P.Creative) || account.Can(P.AssignedFinalReview));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Find, Key.K, ModifierKeys.Control));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, SearchProjects,
            (_, args) => args.CanExecute = SearchButton.Visibility == Visibility.Visible));
        SessionRole.Text = store.IsTeamLeader(account) ? "Design team leader" : account.RoleLabel;
        TeamCheckupsNav.Visibility = VisibleWhen(store.IsTeamLeader(account));

        IntakeNav.Visibility = VisibleWhen(account.Can(P.Intake) || account.Can(P.Assign));
        if (!account.Can(P.Intake)) IntakeNav.Content = "Assign";
        IntakeStep.Visibility = VisibleWhen(account.Can(P.Intake));
        AssignmentStep.Visibility = UnassignedNav.Visibility = VisibleWhen(account.Can(P.Assign));
        ProjectsNav.Visibility = VisibleWhen(account.Can(P.Projects));
        TeamNav.Visibility = VisibleWhen(account.Can(P.Team));
        CreativeNav.Visibility = VisibleWhen(account.Can(P.Creative));
        DesignerNav.Visibility = VisibleWhen(account.Can(P.Work));
        MyCheckupsNav.Visibility = VisibleWhen(account.Can(P.Checkups));
        MyDayNav.Visibility = VisibleWhen(account.Can(P.Agenda));
        MyDayNav.Content = account.Can(P.StudioAgenda) ? "Studio Agenda" : "My Day";
        MeetingsNav.Visibility = VisibleWhen(account.Can(P.Meetings));
        LeaveRequestsNav.Visibility = VisibleWhen(account.Can(P.Leave));
        AccountingNav.Visibility = VisibleWhen(account.CanViewFinance);
        MonthlyInvoiceButton.Visibility = VisibleWhen(account.Can(P.Finance | P.Invoices | P.FinanceExport));
        AgenciesNav.Visibility = VisibleWhen(account.Can(P.Agencies));
        ReportsNav.Visibility = VisibleWhen(account.Can(P.Reports));
        NotificationsNav.Visibility = VisibleWhen(account.Can(P.Notifications));
        AttendanceStatusText.Visibility = DepartureButton.Visibility = VisibleWhen(account.Can(P.Attendance));
        if (account.Can(P.Intake))
        {
            ClientName.SelectionChanged += (_, _) => UpdateIntakeClientFields();
            RefreshIntakeClients();
            SetupQuickTeam();
            ConfigureIntakeStage();
            QuickDue.SelectedDateChanged += (_, _) => OfferDate(quickDate);
            ProjectTitle.TextChanged += (_, _) => ShowMissing();
            IntakeOtherClientName.TextChanged += (_, _) => ShowMissing();
            ClientName.SelectionChanged += (_, _) => ShowMissing();
            RegionBox.SelectionChanged += (_, _) => ShowMissing();
            ShowMissing();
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

        if (account.Can(P.Intake) && account.Role == DemoRole.Admin)
            OllamaChat.WarmupInBackground();

        if (account.CanViewFinance) RefreshAccountingMonths();

        if (account.Can(P.Projects) || account.Can(P.Intake))
        {
            RegionBox.ItemsSource = DemoStore.Regions;
            IntakeFiles.ItemsSource = intakeAttachments;
            ProductionRouteBox.ItemsSource = RouteChoices;
            AdviserScope.ItemsSource = AssignmentRulesWindow.ScopeChoices;
            AdviserComplexity.ItemsSource = new[] { "", "Simple", "Standard", "Complex" };
            if (account.Can(P.Projects)) RefreshAssignmentProjects();
            if (!account.Can(P.Intake) && account.Can(P.Assign)) AssignmentStep.IsChecked = true;
        }
        if (account.Can(P.Work)) LoadDesignerProjects();
        if (account.Can(P.Brief) || account.Can(P.Intake) || account.Can(P.Work)) ResumeSavedBriefSummaries();
        HomeNav.IsChecked = true;

        if (account.Can(P.Notifications)) TryAction(() =>
        {
            if (account.Can(P.Checkups))
                store.EnsureCheckupReminders(account.Name);
            LoadNotifications();
            return "";
        });
        Loaded += (_,_) => ProgressView.Safe(this,InitProgress);
        if(store.Connected)StartSync();
#if BRIEFCASE_PILOT
        if(store.Connected && account.Can(P.Notifications))Loaded+=(_,_)=>StartWorkspaceAlerts();
        // Never register a version-specific ClickOnce executable in the user's Run key.
        if (!store.Connected && account.Can(P.Downloads) && !App.Practicing)
            Loaded += (_, _) => TryAction(() =>
            {
                int count = store.DownloadAssignments(account, DemoStore.DesignerRoot(account));
                return count == 0 ? "" : $"Downloaded {count} project(s) to the local workspace.";
            });
#else
        if (account.Can(P.Notifications)) Loaded += (_, _) => StartWorkspaceAlerts();
        if (!store.Connected && account.Can(P.Downloads) && Environment.GetEnvironmentVariable("STUDIO_HUB_DEMO_DATA") is null)
            Loaded += (_, _) => TryAction(() =>
            {
                DesignerStartup.Register(account);
                int count = store.DownloadAssignments(account, DemoStore.DesignerRoot(account));
                return count == 0 ? "" : $"Downloaded {count} project(s) to your desktop project folder.";
            });
#endif
    }

    private void ConfigureLayout()
    {
        // Keep standalone links in the main bar for roles without the parent page.
        foreach (var (group, permission) in new[] { (ProjectLinks, P.Projects), (TeamLinks, P.Team), (CalendarLinks, P.Agenda) })
        {
            if (!account.Can(permission)) continue;
            if (group == TeamLinks || group == CalendarLinks)
            {
                var link = group == TeamLinks ? LeaveRequestsNav : MeetingsNav;
                link.Style = (Style)FindResource("ProjectLink");
                link.SetResourceReference(BackgroundProperty, group == TeamLinks ? "LinkPeach" : "LinkLilac");
            }
            MainLinks.Children.Remove(group);
            group.Margin = new Thickness(20, 5, 0, 0);
            InlineProjectLinks.Children.Add(group);
        }
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Visibility: Visibility.Visible })
            return;

        if (DailyProgressPage.Visibility == Visibility.Visible)
        {
            DailyProgressPage.Visibility = Visibility.Collapsed;
            DailyProgressPage.Children.Clear();
            PageHeading.Visibility = Visibility.Visible;
        }
        HomePage.Visibility = HomeDate.Visibility = VisibleWhen(sender == HomeNav);
        BackToProjects.Visibility = Visibility.Collapsed;
        PageHeading.Margin = new Thickness(0, 0, 8, 14);
        PageTitle.Visibility = Visibility.Visible;
        HomeCheckpoint.Visibility = VisibleWhen(sender == HomeNav && (account.Can(P.ScheduleCheckups) || store.IsTeamLeader(account)));
        HomeNew.Visibility = VisibleWhen(sender == HomeNav && account.Can(P.Intake));
        PageDescription.Visibility = VisibleWhen(sender != HomeNav && sender != ReportsNav);
        ProjectLinks.Visibility = VisibleWhen(!account.Can(P.Projects) || sender == ProjectsNav ||
            sender == IntakeNav || sender == UnassignedNav || sender == CreativeNav);
        TeamLinks.Visibility = VisibleWhen(!account.Can(P.Team) || sender == TeamNav);
        CalendarLinks.Visibility = VisibleWhen(!account.Can(P.Agenda) || sender == MyDayNav);
        IntakeAssignmentPage.Visibility = VisibleWhen(sender == IntakeNav);
        if (sender == IntakeNav && account.Can(P.Intake))
        {
            IntakeStep.IsChecked = true;
            if (account.Role == DemoRole.Admin) OllamaChat.WarmupInBackground();
        }
        UnassignedPage.Visibility = VisibleWhen(sender == UnassignedNav);
        ProjectsPage.Visibility = VisibleWhen(sender == ProjectsNav);
        CreativePage.Visibility = VisibleWhen(sender == CreativeNav);
        DesignerWorkspace.Visibility = VisibleWhen(sender == DesignerNav || sender == MyCheckupsNav);
        DesignerPage.Visibility = VisibleWhen(sender == DesignerNav);
        MyCheckupsPage.Visibility = VisibleWhen(sender == MyCheckupsNav);
        if (sender == MyCheckupsNav)
            LoadMyCheckups(requestedCheckup);
        else if (sender == DesignerNav)
        {
            DesignerCheckpointLabel.Visibility = DesignerCheckpointBox.Visibility = Visibility.Visible;
            SelectDesignerCheckup((DesignerGrid.SelectedItem as DesignerRow)?.Project);
        }
        MyDayPage.Visibility = VisibleWhen(sender == MyDayNav);
        NotificationsPage.Visibility = VisibleWhen(sender == NotificationsNav);
        AccountingPage.Visibility = VisibleWhen(sender == AccountingNav);
        TeamPage.Visibility = VisibleWhen(sender == TeamNav);
        ReportsPage.Visibility = VisibleWhen(sender == ReportsNav);
        LeaveRequestsPage.Visibility = VisibleWhen(sender == LeaveRequestsNav);
        MeetingsPage.Visibility = VisibleWhen(sender == MeetingsNav);
        (PageTitle.Text, PageDescription.Text) = sender switch
        {
            var nav when nav == HomeNav => ($"Hello, {SessionName.Text}", ""),
            var nav when nav == IntakeNav => ("Intake & Assignment", "Save a brief, then assign a lead now or return to it later."),
            var nav when nav == UnassignedNav => ("Unassigned Projects", "Choose a saved project that is waiting for a lead."),
            var nav when nav == ProjectsNav => ("Projects", "Double-click a project row to see its details."),
            var nav when nav == CreativeNav => ("Creative handoffs", account.Role switch
            {
                DemoRole.Creative => "Read the brief and send your direction for review.",
                DemoRole.Reviewer => "Review the latest version and share your decision.",
                _ => "Review creative direction before releasing design work."
            }),
            var nav when nav == MyCheckupsNav => ("Checkpoints", "Select a request to send files or view feedback."),
            var nav when nav == DesignerNav => ("My assignments", "View your briefs and submit final files for review."),
            var nav when nav == MyDayNav => account.Can(P.StudioAgenda)
                ? ("Studio Agenda", "Deadlines, reviews and meetings across the studio.")
                : ("My Day", "Open meetings, actions, checkpoints, and deadlines."),
            var nav when nav == MeetingsNav => ("Meetings", "Review project meetings, minutes, and follow-up actions."),
            var nav when nav == NotificationsNav => ("Notifications", "Open project assignments, submissions, and review decisions."),
            var nav when nav == TeamNav => ("Team", "Manage profiles, availability and leave."),
            var nav when nav == LeaveRequestsNav => ("Days off", "View requests and supporting documents."),
            var nav when nav == ReportsNav => ("Monthly reports", ""),
            _ => ("Accounting", "Fees and balances by intake month. Double-click a project for its records.")
        };
        LocationLabel.Text = sender == HomeNav ? "Home" : sender switch
        {
            var n when n == IntakeNav || n == UnassignedNav || n == CreativeNav || n == ProjectsNav => "Projects",
            var n when n == TeamNav || n == LeaveRequestsNav => "People",
            var n when n == MeetingsNav || n == MyDayNav => "Calendar",
            var n when n == ReportsNav => "Reports",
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
        reports?.Dispose();
        reports = null;
        ReportsPage.Content = null;
        if (sender == ReportsNav)
            TryAction(() =>
            {
                reports = new MonthlyReports(this);
                reports.Show();
                return "";
            });
        if (sender == CreativeNav)
            LoadCreativeWorkspace();
        if (sender == TeamNav)
            OpenTeam();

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
        RefreshAssignmentAnalysis(sender == IntakeNav && AssignmentStep.IsChecked == true);
        if (sender == ProjectsNav)
            LoadAdviceHistory(ProjectsGrid.SelectedItem as Project);
    }

    private void SignOut(object sender, RoutedEventArgs e) => signOut();

    private void LoadNotifications(ReviewNotification? selected = null,
        IReadOnlyList<ReviewNotification>? notices = null, bool announce = false)
    {
        notices ??= store.NotificationsFor(account);
        int corrections = store.PendingReviews(account).Length;
        DepartureNotice.Visibility = VisibleWhen(corrections > 0);
        DepartureNotice.Content = $"Review departure requests ({corrections})";
        int unread = notices.Count(notice => !notice.IsRead) + corrections;
        NotificationsNav.Content = unread == 0 ? "" : unread.ToString();
        NotificationsNav.ToolTip = $"Notifications ({unread})";
        System.Windows.Automation.AutomationProperties.SetName(NotificationsNav, (string)NotificationsNav.ToolTip);
        if (announce || UnreadPopup.Visibility == Visibility.Visible)
            ShowUnreadPopup(notices, announce);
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
        if (notice.Kind == null && notice.NoticeId == null && notice.Version is int version && !account.Can(P.Projects) &&
            store.Projects.FirstOrDefault(p => p.Id == notice.ProjectId) is Project final && store.CanDecideFinal(account, final))
        {
            ShowSubmission(final, version);
            return "";
        }
        if (notice.Kind == ProjectNoticeKind.FeesReady && account.Can(P.Finance))
        {
            var approved = store.Projects.FirstOrDefault(project => project.Id == notice.ProjectId && project.Approval != null);
            if (approved is null)
                return "This approved project is unavailable.";
            SelectAccountingProject(approved);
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
            SetProjectFocus(true);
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
    private void AddOriginals(object sender, RoutedEventArgs e) =>
        AddBriefPaths(ChooseBriefFiles("Add original brief files"));

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Add a brief folder") is string path)
            AddBriefPaths([path]);
    }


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

    private void CreateProject(object sender, RoutedEventArgs e) => WithFiles(null,intakeAttachments,() =>
    {
        bool summaryPending = intakeSummaryJob is { Cancellation.IsCancellationRequested: false } || intakeAnalysis?.InferenceInterrupted == true;
        var client = ClientName.SelectedItem as IntakeClientChoice ?? throw new ArgumentException("Choose a client or agency.");
        string agency = client.IsOther ? IntakeOtherClientName.Text : client.Agency;
        var stage = ReadIntakeStage();
        DemoStore.IntakeAssignment? assignment = sender == CreateAssign
            ? new(QuickLead.SelectedValue as string ?? throw new ArgumentException("Choose a designer or save without assigning."),
                QuickDue.Date, null)
            : null;
        var project = store.Create(ProjectTitle.Text, agency, RegionBox.SelectedItem as string ?? "",
            client.IsOther, BriefText.Text, MissingText.Text, intakeAttachments,
            BriefSummaryBox.Text.Length == 0 && (assignment != null || !summaryPending) ? suggestedFacts : BriefSummaryBox.Text,
            intakeSuggestedDeadline ?? quickDate, summaryPending, intakeAnalysis, actorId: account.PersonId, assignment: assignment,
            provisionalSummary: (assignment != null && BriefSummaryBox.Text.Length == 0 && suggestedFacts.Length > 0)
                || (intakeAnalysis?.InferenceInterrupted == true && BriefSummaryBox.Text == generatedIntakeSummary), stage: stage);
        QuickDue.Date = null;
        IntakeFee.Clear();
        IntakeStatus.SelectedIndex = 0;
        SetupQuickTeam();
        MoveSummaryToProject(project.Id);
        arabicPreparation.Prepare(project);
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
        if (project.CompletedByAdmin)
        {
            ProjectsNav.IsChecked = true;
            RefreshAssignmentProjects(project.Id);
            SetProjectFocus(true);
            return $"{project.Id} completed. Confirm the approved fee for Accounting.";
        }
        if (!account.Can(P.Assign)) return $"{project.Id} saved.";
        ShowAssignment(project);
        if (assignment != null)
            return project.DesignReleased ? $"{project.Id} created and assigned to {project.Lead}."
                : $"{project.Id} created. Design starts after creative approval.";
        if (project.EffectiveRoute == ProductionRoute.CreativeFirst)
        {
            string routingMessage = project.Routing?.LeadId is string lead
                ? $"assigned to {store.PersonName(lead)} for creative direction"
                : "sent to Creative first and needs a creative lead";
            return $"{project.Id} saved and {routingMessage}.";
        }
        return $"{project.Id} saved. Assign it now or leave it in Unassigned Projects.";
    });

    private void AssignmentProjectChanged(object sender, SelectionChangedEventArgs e) => LoadAssignmentProject();

    private void LoadAssignmentProject()
    {
        ClearAssignmentAnalysis();
        var selected = AssignmentProject.SelectedItem as Project;
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        AssignmentBrief.Visibility = VisibleWhen(project != null && CanUpdateBrief);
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
        var date = DeadlineBox.Date;
        if (date == null && project.AgendaStage != DemoStore.HoldLane)
            throw new ArgumentException("Choose the design deadline.");
        if (date != null && unconfirmedDeadline == date)
            throw new ArgumentException("Choose a date or select Use suggested date before saving the assignment.");
        var updated = store.Assign(project.Id, LeadBox.SelectedValue as string,
            ContributorBox.SelectedItems.OfType<DemoPerson>().Select(person => person.Id), date, currentAdvice?.Id, AdviserNoteBox.Text, actorId: account.PersonId);
        AdviserNoteBox.Clear();
        RefreshAssignmentProjects(updated.Id);
        return updated.DesignReleased ? $"{updated.Id} assigned to {updated.Lead}. Final review by {store.ReviewerName(updated)}."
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
        ShowProjectUpdates(DesignerUpdatesPanel, DesignerUpdateFeed, row?.Project);
        LoadDesignerCreativeHandoff(row?.Project);
        if (MyCheckupsNav.IsChecked != true) SelectDesignerCheckup(row?.Project);
        SelectDesignerBriefChat(row?.Project);
        if (row is null)
        {
            DesignerFiles.ItemsSource = null;
            FinalDraftFiles.ItemsSource = null;
            UpdateFinalDraft();
            return;
        }

        var project = store.Projects.FirstOrDefault(p => p.Id == row.Id) ?? row.Project;
        PaintCover(AssignmentCover, project, 1440);
        ShowProjectPeople(DesignPeople, project);
        DesignStatus.Text = project.Status;
        DesignDeadline.Text = project.Due.HasValue ? $"Due {project.DueLabel}" : "No deadline";
        LeaderRequest.Visibility = VisibleWhen(CanRequestFor(project));
        DesignerDetailTitle.Text = project.Title;
        DesignerDetailMeta.Text = $"{project.Id}  ·  {project.ClientLabel}  ·  {project.Region}";
        DesignerCurrent.Text = CurrentSourceLabel(project);
        DesignerBrief.Visibility = VisibleWhen(project.Brief != project.BriefSummary && !string.IsNullOrWhiteSpace(project.Brief));
        DesignerBrief.Text = string.IsNullOrEmpty(project.Brief) ? "See the original files for the brief." : project.Brief;
        DesignerReviewer.Text = $"Final review by {store.ReviewerName(project)}";
        ShowDesignerSummary(project);
        DesignerMissing.Text = $"Missing information: {project.MissingDetails}";
        DesignerMissing.Visibility = VisibleWhen(!string.IsNullOrEmpty(project.MissingDetails));
        DesignerTeam.Text = $"Lead: {project.LeadLabel}  ·  Contributors: {project.TeamLabel}";
        DesignerFiles.ItemsSource = project.Attachments;
        DesignerFiles.SelectedIndex = CurrentSourceIndex(project);
        DesignerFiles.Visibility = VisibleWhen(project.Attachments.Length > 0);
        ExportButton.Visibility = DesignerFiles.Visibility;
        NoOriginals.Visibility = VisibleWhen(project.Attachments.Length == 0);
        var latest = project.FinalSubmissions?.LastOrDefault();
        DesignTask.Text = latest?.Decision == ReviewDecision.ChangesRequested ? "Revise your submission" :
            latest == null ? "Prepare your submission" : latest.Label;
        DesignerSubmissionStatus.Text = latest is null ? "No files submitted yet." : latest.Label;
        bool isApproved = latest?.Decision == ReviewDecision.Approved;
        if (project.CompletedByAdmin)
        {
            DesignTask.Text = "Completed by admin";
            DesignerSubmissionStatus.Text = "Completed without final approval";
        }
        DesignerFinalShortcut.Content = project.CompletedByAdmin ? "View submission history" : latest?.Decision == ReviewDecision.ChangesRequested
            ? "Open _final revision" : isApproved ? "View _final approval" : "Go to _final submission";
        var feedback = isApproved ? latest : project.FinalSubmissions?.LastOrDefault(version => version.Decision == ReviewDecision.ChangesRequested);
        DesignerFeedback.Text = feedback?.ReviewComment is string comment ? $"Review comments for version {feedback.Version}\n{comment}" : "";
        DesignerFeedback.Visibility = VisibleWhen(DesignerFeedback.Text.Length > 0);
        FinalDraftEditor.Visibility = VisibleWhen(!isApproved && !project.CompletedByAdmin);
        FinalDraftFiles.ItemsSource = isApproved ? null : GetFinalDraft();
        UpdateFinalDraft();
    }

    private void DesignerFileChanged(object sender, SelectionChangedEventArgs e)
    {
        ExportButton.IsEnabled = DesignerFiles.SelectedItem is BriefAttachment;
        ShowTextExcerpt(DesignerFiles.SelectedItem as BriefAttachment, DesignerExcerpt);
    }

    private void ExportOriginal(object sender, RoutedEventArgs e)
    {
        if (DesignerFiles.SelectedItem is BriefAttachment file)
            SaveAttachment(file, "Save a copy of the original");
    }

    private async void SaveAttachment(BriefAttachment file, string title)
    {
        var dialog = new SaveFileDialog { FileName = file.Name, Title = title };
        if (dialog.ShowDialog(this) == true)
        {
            string destination=dialog.FileName;
            await RunPackageOperation("Saving a copy…",()=> {
                file.SaveCopy(destination,true);
                return $"Saved a copy of {file.Name}.";
            },message=>StatusText.Text=message);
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

    private void AddFinalFiles(object sender, RoutedEventArgs e) =>
        PickAttachments("Add final files", GetFinalDraft, UpdateFinalDraft, "final");

    private void UseDesktopFinal(object sender, RoutedEventArgs e)
    {
        if (DesignerGrid.SelectedItem is not DesignerRow row){StatusText.Text="Select a project.";return;}
        string folder = Path.Combine(DemoStore.DesktopProjectPath(DemoStore.DesignerRoot(account), row.Project), "final submission");
        if (!Directory.Exists(folder))
        {
            StatusText.Text="The desktop folder is unavailable. Select Add files or folder to choose another folder.";
            return;
        }
        AttachFinalFolder(folder);
    }

    private void AddFinalFolder(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Add a final files folder") is string path)
            AttachFinalFolder(path);
    }

    private void AttachFinalFolder(string folderPath)=>AttachArchive(GetFinalDraft(),folderPath,UpdateFinalDraft);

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
        FinalPreflight.Text = hasFiles && DesignerGrid.SelectedItem is DesignerRow row
            ? SubmissionPreflight.Check(row.Project, GetFinalDraft()) : "";
        FinalPreflight.Visibility = VisibleWhen(FinalPreflight.Text.Length > 0);
    }

    private void SubmitFinal(object sender, RoutedEventArgs e) => WithFiles((DesignerGrid.SelectedItem as DesignerRow)?.Id,DesignerGrid.SelectedItem is DesignerRow ? GetFinalDraft() : [],() =>
    {
        var row = DesignerGrid.SelectedItem as DesignerRow ?? throw new ArgumentException("Select an assignment.");
        var submission = store.SubmitFinal(row.Id, account.Name, GetFinalDraft());
        finalDrafts.Remove(row.Id);
        LoadDesignerProjects(row.Id);
        return $"Version {submission.Version} sent to {store.ReviewerName(row.Project)} for review.";
    });

    private void RefreshAssignmentProjects(string? projectId = null)
    {
        DeleteProjectButton.Visibility = VisibleWhen(store.CanDeleteProjects);
        DeletedProjectsButton.Visibility = VisibleWhen(store.DeletedProjects().Length > 0);
        AssignmentProject.ItemsSource = store.Projects;
        var selected = store.Projects.FirstOrDefault(project => project.Id == projectId) ?? store.Projects.FirstOrDefault();
        AssignmentProject.SelectedItem = selected;
        var projects = store.Projects.OrderBy(project => NextAction(project) switch
        {
            ProjectAction.ReviewFinal or ProjectAction.ReviewCheckup or ProjectAction.ReviewCreative => 0,
            ProjectAction.ReviewSchedule or ProjectAction.AssignCreative or ProjectAction.AssignDesign => 1,
            _ => 2
        }).ToArray();
        UpdateCatalog(projects, projectId);
        var unassigned = store.Projects.Where(project => project.Lead is null && project.DeliveredOn == null).ToArray();
        UnassignedGrid.ItemsSource = unassigned;
        UnassignedGrid.SelectedItem = unassigned.FirstOrDefault(project => project.Id == projectId) ?? unassigned.FirstOrDefault();
        UnassignedCount.Text = unassigned.Length == 0 ? "No projects awaiting assignment"
            : $"{unassigned.Length} {(unassigned.Length == 1 ? "project" : "projects")} awaiting assignment";
    }

    private void AdminProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        var project = store.Projects.FirstOrDefault(p => p.Id == (ProjectsGrid.SelectedItem as Project)?.Id);
        UpdateProjectNextAction(project);
        UpdateLegacyContractButtons();
        LoadOverview(project);
        LoadAdviceHistory(project);
        LoadAdminUpdates(project);
        LoadAdminMemory(project);
        EditDeadlineButton.IsEnabled = project is not null;
        AdminProjectWorkspace.Visibility = VisibleWhen(project is not null && BackToProjects.Visibility == Visibility.Visible);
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
        bool canDecide = account.Can(P.ReviewFinal) && store.CanReviewSubmission(account, project, submission);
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
        if (!account.Can(P.ReviewFinal) || !store.CanReviewSubmission(account, project, submission))
            throw new ArgumentException("Select the latest submission awaiting your review.");
        store.DecideFinal(project.Id, submission.Version, decision, AdminCommentsBox.Text);
        RefreshAfterFinalReview(project);
        return decision == ReviewDecision.Approved
            ? $"Version {submission.Version} approved and delivery recorded."
            : $"Version {submission.Version} sent back to the designer.";
    });

    private static string ProjectDates(Project project) =>
        $"Initial deadline: {project.InitialDeadlineLabel}  ·  Submitted on: {project.SubmittedOnLabel}  ·  Delivered on: {project.DeliveredOnLabel}";

    private static DateOnly StartOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    private void SelectAccountingProject(Project project)
    {
        AccountingNav.IsChecked = true;
        AccountingMonthBox.SelectionChanged -= AccountingMonthChanged;
        try { AccountingMonthBox.SelectedItem = StartOfMonth(project.Received); }
        finally { AccountingMonthBox.SelectionChanged += AccountingMonthChanged; }
        LoadAccountingProjects(project.Id);
    }

    private void RefreshAccountingMonths()
    {
        var current = StartOfMonth(DemoStore.CairoToday());
        var months = store.Projects.Select(p => StartOfMonth(p.Received)).Append(current).Distinct().OrderDescending().ToArray();
        var selected = AccountingMonthBox.SelectedItem is DateOnly month && months.Contains(month) ? month : current;
        AccountingMonthBox.SelectionChanged -= AccountingMonthChanged;
        try
        {
            AccountingMonthBox.ItemsSource = months;
            AccountingMonthBox.SelectedItem = selected;
        }
        finally { AccountingMonthBox.SelectionChanged += AccountingMonthChanged; }
        LoadAccountingProjects();
    }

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
        AccountingEditorTitle.Text = project.Title;
        // Read-only admins can inspect all invoices and payments through Finance records.
        BillingTabs.Visibility = VisibleWhen(account.Role != DemoRole.Admin || account.Can(P.Fees));
        BillingTabs.SelectedIndex = 0;
        var records = FinanceRows(project);
        BillingInvoices.Content = records.Where(row => row.Type == "Invoice").ToArray();
        BillingPayments.Content = records.Where(row => row.Type is not ("Invoice" or "Quotation")).ToArray();
        BillingMeta.Text = $"{project.Status}   ·   {project.ClientLabel}   ·   {project.Region}   ·   {project.Id}";
        ShowProjectPeople(BillingPeople, project);
        if (account.Can(P.Projects)) PaintCover(BillingCover, project, 1440);
        else
        {
            BillingCover.Background = Placeholder(project);
            BillingCover.Child = new TextBlock
            {
                Text = "Sample cover", Background = System.Windows.Media.Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(16)
            };
            BillingCover.ToolTip = "Sample cover";
        }
        BillingDeadline.Text = $"Received {project.ReceivedLabel}  ·  {project.Status}" +
            (project.ActiveBatch is { } billed ? $"  ·  Invoice {billed.Number}" : "");
        GateDownloadInvoicePdf18.Visibility = VisibleWhen(account.Can(P.FinanceExport) && project.ActiveBatch == null);
        BillingStatus.Text = project.EffectiveFee == null ? "Fee pending" :
            project.RemainingAmount <= 0 ? "Paid" : project.EffectivePaid + project.EffectiveCredits > 0 ? "Partially paid" : "Awaiting payment";
        BillingTask.Text = project.EffectiveFee == null ? "Agreed fee pending" : $"Balance · {project.RemainingLabel}";
        BillingSummary.Text = $"Fee  {project.FeeLabel}   ·   Paid  {project.PaidLabel}   ·   Credits  {project.EffectiveCredits:N2}";
        BillingPayment.Visibility = VisibleWhen(account.Can(P.Finance) && account.Can(P.Payments));
        FeeBox.Text = project.EffectiveFee?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        CurrencyBox.Text = project.EffectiveCurrency ?? DemoStore.RegionalCurrency(project.Region) ?? "";
        PaidBox.Text = project.Finance is null ? project.PaidAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "" :
            project.EffectivePaid.ToString("0.00", CultureInfo.InvariantCulture);
        FeeBox.IsReadOnly = project.Approval != null || !account.Can(P.Fees) || !project.CanSetAgreedFee;
        CurrencyBox.IsReadOnly = PaidBox.IsReadOnly = project.Approval != null || !account.Can(P.Fees) || project.Finance is not null;
        SaveAccountingButton.Visibility = VisibleWhen(!FeeBox.IsReadOnly);
        SaveAccountingButton.Content = project.Finance is null ? "_Save opening figures" : "_Save agreed fee";
        RemainingAmountText.Text = project.EffectiveFee == null ? "Unknown · Enter the agreed fee" : project.RemainingLabel;
    }

    private void SaveAccounting(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = AccountingGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        if (!account.Can(P.Fees)) throw new ArgumentException("Only Accounting can edit fees.");
        store.UpdateAccounting(project.Id, ReadAmount(FeeBox.Text, "total fee"), CurrencyBox.Text,
            project.Finance == null ? ReadAmount(PaidBox.Text, "paid amount") : null);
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

    private void TransferStatus(string message)
    {
        if(packageOperationRunning)Dispatcher.InvokeAsync(()=>{if(packageOperationRunning)StatusText.Text=message;});
    }

    private async void WithFiles(string? project,IEnumerable<BriefAttachment> files,Func<string> save)
    {
        var pending=files.ToArray();
        if(!store.Connected || pending.Length==0){TryAction(save);return;}
        await RunPackageOperation("Preparing files…",()=>{
            store.PrepareFiles(project,pending);
            return true;
        },_=>TryAction(save));
    }

    private void TryAction(Func<string> action)
    {
        try
        {
            StatusText.Text = action();
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            if (error is not ArgumentException) store.ReportError(HomeNav.IsChecked==true ? "Home" : PageTitle.Text, error);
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

