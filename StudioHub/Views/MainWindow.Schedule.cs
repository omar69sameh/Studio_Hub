using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private void SelectAdminSchedule(Project? project)
    {
        CheckpointGrid.ItemsSource = project is null ? [] : DemoStore.CheckpointRows(project, DemoStore.CairoToday());
        CheckpointGrid.SelectedIndex = -1;
        CheckpointGrid.Visibility = VisibleWhen(CheckpointGrid.Items.Count > 0);
        CheckpointEditor.Visibility = VisibleWhen(project is { Lead: not null, DeliveredOn: null });
        CheckpointScheduleHelp.Text = project switch
        {
            { DeliveredOn: not null } => "This project has been delivered.",
            { Lead: null } => "Assign the project before scheduling a checkpoint.",
            _ when CheckpointGrid.Items.Count == 0 => "No checkpoints scheduled yet.",
            _ => "Select a checkpoint to edit its schedule, or add a new one."
        };
        LoadCheckpointEditor(project, null);
    }

    private void ScheduledCheckupChanged(object sender, SelectionChangedEventArgs e) =>
        LoadCheckpointEditor(ProjectsGrid.SelectedItem as Project, (CheckpointGrid.SelectedItem as CheckpointRow)?.Checkpoint);

    private void LoadCheckpointEditor(Project? project, ScheduledCheckup? checkpoint)
    {
        var team = DemoStore.AssignedDesignNames(project).ToArray();
        CheckpointOwnerBox.ItemsSource = team;
        CheckpointOwnerBox.SelectedItem = checkpoint?.Designer ?? project?.Lead;
        CheckpointOwnerBox.IsEnabled = checkpoint is null || project is null || DemoStore.LatestCheckpointSubmission(project, checkpoint.Id) is null;
        CheckpointTitleBox.Text = checkpoint?.Title ?? "";
        CheckpointDueBox.Date = checkpoint?.Due;
        CheckpointTime.ItemsSource = ClockOptions();
        CheckpointTime.Text = checkpoint?.DueTime?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "";
        CheckpointExpectedBox.Text = checkpoint?.Expected ?? "";
        NewCheckpointButton.IsEnabled = checkpoint is not null;
        SaveCheckpointButton.Content = checkpoint is null ? "_Schedule checkpoint" : "_Save schedule changes";
        CheckpointSaveStatus.Text = "";
    }

    private void NewScheduledCheckup(object sender, RoutedEventArgs e) => CheckpointGrid.SelectedIndex = -1;

    private void SaveScheduledCheckup(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = ProjectsGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var existing = (CheckpointGrid.SelectedItem as CheckpointRow)?.Checkpoint;
        var due = CheckpointDueBox.Date ?? throw new ArgumentException("Choose the checkpoint due date.");

        var checkpoint = store.SaveCheckpoint(project.Id, existing?.Id, CheckpointTitleBox.Text,
            CheckpointOwnerBox.SelectedItem as string, due, CheckpointExpectedBox.Text, ParseClock(CheckpointTime.Text));
        RefreshAssignmentProjects(project.Id);
        CheckpointGrid.SelectedItem = CheckpointGrid.Items.OfType<CheckpointRow>().First(row => row.Checkpoint.Id == checkpoint.Id);
        CheckpointSaveStatus.Text = $"{checkpoint.Title} is due {checkpoint.DueLabel}.";
        return "";
    });

    private bool updatingAgendaFilters;

    private void LoadMyDay()
    {
        var today = DemoStore.CairoToday();
        if (AgendaPeriod.Items.Count == 0)
        {
            AgendaPeriod.ItemsSource = new[] { "All dates", "Today", "This week", "Upcoming", "Overdue" };
            AgendaPeriod.SelectedIndex = 0;
        }
        bool isManagement = account.Can(P.StudioAgenda);
        AgendaFiltersPanel.Visibility = VisibleWhen(isManagement);

        MyDayItem[] items;
        if (isManagement)
        {
            var allItems = store.StudioAgenda(today, viewer: account);
            if (!updatingAgendaFilters)
            {
                updatingAgendaFilters = true;
                try
                {
                    PopulateAgendaFilter(AgendaPersonFilter, allItems.SelectMany(i => i.FilterPeople));
                    PopulateAgendaFilter(AgendaProjectFilter, allItems.Select(i => i.ProjectTitle));
                    PopulateAgendaFilter(AgendaAgencyFilter, allItems.Select(i => i.Agency));
                    PopulateAgendaFilter(AgendaActivityFilter, allItems.Select(i => i.Activity));
                }
                finally
                {
                    updatingAgendaFilters = false;
                }
            }

            items = store.StudioAgenda(
                today,
                SelectedAgendaFilter(AgendaPersonFilter),
                SelectedAgendaFilter(AgendaProjectFilter),
                SelectedAgendaFilter(AgendaAgencyFilter),
                SelectedAgendaFilter(AgendaActivityFilter), account);
        }
        else
        {
            items = store.MyDayFor(account, today);
        }

        bool weekly = AgendaWeekMode.IsChecked == true;
        WeekTools.Visibility = VisibleWhen(weekly);
        PeriodLabel.Visibility = AgendaPeriod.Visibility = VisibleWhen(!weekly);
        if (weekly)
            items = items.Where(i => i.Due >= weekStart && i.Due < weekStart.AddDays(7)).ToArray();
        else if (AgendaCalendarToggle.IsChecked == true && AgendaCalendar.SelectedDate is DateTime date)
            items = items.Where(item => item.Due == DateOnly.FromDateTime(date)).ToArray();
        else if (SelectedAgendaFilter(AgendaPeriod) is string period && period != "All dates")
            items = items.Where(item => item.When == period || period == "This week" && item.When == "Today").ToArray();

        MyDayDate.Text = weekly ? weekStart.ToString("d MMM", CultureInfo.InvariantCulture) + " – " +
            weekStart.AddDays(6).ToString("d MMM yyyy", CultureInfo.InvariantCulture) : today.ToString("dddd, dd MMMM yyyy", CultureInfo.InvariantCulture);
        MyDayGrid.ItemsSource = items;
        MyDayGrid.SelectedIndex = items.Length > 0 ? 0 : -1;
        agendaItems = items;
        DisplayAgenda();
        MyDayEmpty.Visibility = VisibleWhen(!weekly && items.Length == 0);
    }

    private void AgendaCalendarChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        bool calendar = AgendaCalendarToggle.IsChecked == true;
        AgendaCalendar.Visibility = VisibleWhen(calendar);
        AgendaPeriod.IsEnabled = !calendar;
        if (calendar && AgendaCalendar.SelectedDate is null)
        {
            var today = DemoStore.CairoToday().ToDateTime(TimeOnly.MinValue);
            AgendaCalendar.DisplayDate = today;
            AgendaCalendar.SelectedDate = today;
        }
        LoadMyDay();
    }

    private void AgendaCalendarDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            if (AgendaWeekMode.IsChecked == true && AgendaCalendar.SelectedDate is DateTime chosen)
                weekStart = StartOfWeek(DateOnly.FromDateTime(chosen));
            LoadMyDay();
        }
    }

    private static void PopulateAgendaFilter(ComboBox box, IEnumerable<string> values)
    {
        string? previous = box.SelectedItem as string;
        var choices = values.Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Prepend("All")
            .ToArray();
        box.ItemsSource = choices;
        box.SelectedItem = previous is not null && choices.Contains(previous) ? previous : "All";
    }

    private static string? SelectedAgendaFilter(ComboBox box) =>
        box.SelectedItem is string val && val != "All" ? val : null;

    private void AgendaFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingAgendaFilters && IsLoaded)
            LoadMyDay();
    }

    private void ClearAgendaFilters(object sender, RoutedEventArgs e)
    {
        updatingAgendaFilters = true;
        try
        {
            AgendaPersonFilter.SelectedIndex = 0;
            AgendaProjectFilter.SelectedIndex = 0;
            AgendaAgencyFilter.SelectedIndex = 0;
            AgendaActivityFilter.SelectedIndex = 0;
        }
        finally
        {
            updatingAgendaFilters = false;
        }
        LoadMyDay();
    }

    private void MyDaySelectionChanged(object sender, SelectionChangedEventArgs e) =>
        OpenMyDayButton.Visibility = VisibleWhen(AgendaListMode.IsChecked == true && MyDayGrid.SelectedItem is MyDayItem);

    private void OpenMyDayProject(object sender, RoutedEventArgs e)
    {
        if (MyDayGrid.SelectedItem is MyDayItem item)
            OpenAgendaItem(item);
    }

    private void OpenAgendaItem(MyDayItem item)
    {
        TryAction(() =>
        {
            if (item.MeetingId is Guid meetingId)
                return OpenMeeting(meetingId, item.MeetingActionId);
            if (account.Can(P.Finance) && !account.Can(P.Projects))
            {
                var project = store.Projects.FirstOrDefault(row => row.Id == item.ProjectId);
                if (project is null)
                    return "This project is unavailable.";
            SelectAccountingProject(project);
                return "";
            }
            if (account.Can(P.Projects))
            {
                if (item.CreativeVersion.HasValue || item.Activity == "Creative handoff")
                {
                    CreativeNav.IsChecked = true;
                    LoadCreativeWorkspace(item.ProjectId, item.CreativeVersion);
                    return "";
                }
                ProjectsNav.IsChecked = true;
                RefreshAssignmentProjects(item.ProjectId);
                SetProjectFocus(true);
                if (item.CheckupVersion is int checkupVersion)
                {
                    OpenAdminProjectTab(AdminCheckupSection);
                    AdminCheckupBox.SelectedItem = AdminCheckupBox.Items.OfType<ProjectCheckup>()
                        .FirstOrDefault(checkup => checkup.CheckpointId == item.CheckpointId && checkup.Version == checkupVersion);
                }
                else if (item.CheckpointId is Guid checkpointId)
                {
                    OpenAdminProjectTab(CheckpointSchedulePanel);
                    CheckpointGrid.SelectedItem = CheckpointGrid.Items.OfType<CheckpointRow>()
                        .FirstOrDefault(row => row.Checkpoint.Id == checkpointId);
                }
                else if (item.FinalVersion is int finalVersion)
                {
                    OpenAdminProjectTab(AdminFinalSection);
                    AdminVersionBox.SelectedItem = AdminVersionBox.Items.OfType<FinalSubmission>()
                        .FirstOrDefault(submission => submission.Version == finalVersion);
                }
                return "";
            }
            if (account.Can(P.Creative) && (!account.Can(P.Work) || item.CreativeVersion.HasValue || item.Activity == "Creative handoff"))
            {
                CreativeNav.IsChecked = true;
                LoadCreativeWorkspace(item.ProjectId, item.CreativeVersion);
                return "";
            }
            var status = OpenDesignerProject(item.ProjectId, item.CheckpointId, null, item.CheckpointId.HasValue);
            if (status.Length == 0 && item.CheckpointId is null)
                Dispatcher.BeginInvoke(new Action(() => DesignerFinalPanel.BringIntoView()));
            return status;
        });
    }

    private string OpenDesignerProject(string projectId, Guid? checkpointId, int? version, bool showCheckup, Guid? clientFeedbackId = null)
    {
        if (!account.Can(P.Work) || showCheckup && !account.Can(P.Checkups) || !store.Projects.Any(project => project.Id == projectId && project.IsDesignAvailableTo(account.Name)))
            return "This project is unavailable in your design workspace.";

        if (showCheckup && checkpointId is Guid id && clientFeedbackId is null)
        {
            if (MyCheckupsNav.IsChecked == true) LoadMyCheckups(id);
            else
            {
                requestedCheckup = id;
                try { MyCheckupsNav.IsChecked = true; }
                finally { requestedCheckup = null; }
            }
            if (SelectedDesignerCheckpoint?.Id != id) return "This checkpoint is unavailable.";
            if (version is int requested)
                DesignerCheckupBox.SelectedItem = DesignerCheckupBox.Items.OfType<ProjectCheckup>()
                    .FirstOrDefault(item => item.Version == requested) ?? DesignerCheckupBox.SelectedItem;
            return "";
        }
        DesignerNav.IsChecked = true;
        LoadDesignerProjects(projectId);
        if (showCheckup)
        {
            var choice = DesignerCheckpointBox.Items.OfType<DesignerCheckpointChoice>()
                .FirstOrDefault(item => item.Checkpoint?.Id == checkpointId && item.Feedback?.Id == clientFeedbackId);
            if (choice is not null)
                DesignerCheckpointBox.SelectedItem = choice;
            else
                return "This checkpoint is no longer assigned to you.";

            if (version is int checkupVersion)
                DesignerCheckupBox.SelectedItem = DesignerCheckupBox.Items.OfType<ProjectCheckup>()
                    .FirstOrDefault(checkup => checkup.Version == checkupVersion);
            Dispatcher.BeginInvoke(new Action(() => DesignerCheckupPanel.BringIntoView()));
        }
        return "";
    }

    private readonly System.Media.SoundPlayer noticeSound = new(
        typeof(MainWindow).Assembly.GetManifestResourceStream("StudioHub.Templates.Notice.wav")!);

    private void StartWorkspaceAlerts()
    {
        var announced = new HashSet<(string, Guid?, int?, DateTimeOffset)>();
        void Check()
        {
            if (packageOperationRunning) return;
            if (account.Can(P.Checkups)) store.EnsureCheckupReminders(account.Name);
            var notices = store.NotificationsFor(account);
            bool fresh = false;
            foreach (var item in notices)
                if (!item.IsRead)
                    fresh |= announced.Add((item.ProjectId, item.NoticeId, item.Version, item.CreatedAt));
            if (fresh) LoadNotifications(NotificationsGrid.SelectedItem as ReviewNotification, notices, announce: true);
        }
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(store.Settings.AlertSeconds) };
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromSeconds(store.Settings.AlertSeconds);
            try { Check(); }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
            { StatusText.Text = error.Message; }
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            noticeSound.Dispose();
        };
        Check();
        timer.Start();
    }

    private void ShowUnreadPopup(IReadOnlyList<ReviewNotification> notices, bool playSound)
    {
        var unread = notices.Where(notice => !notice.IsRead).ToArray();
        if (unread.Length == 0)
        {
            UnreadPopup.Visibility = Visibility.Collapsed;
            UnreadPopupItems.ItemsSource = null;
            return;
        }

        UnreadPopupTitle.Text = unread.Length == 1 ? "1 unread notification" : $"{unread.Length} unread notifications";
        UnreadPopupItems.ItemsSource = unread.Take(3);
        UnreadPopup.Visibility = Visibility.Visible;
        if (!playSound || !store.Settings.Sound) return;
        try { noticeSound.Play(); }
        catch (Exception error) when (error is InvalidOperationException or System.IO.IOException or TimeoutException)
        { System.Media.SystemSounds.Asterisk.Play(); }
    }

    private void OpenPopupNotifications(object sender, RoutedEventArgs e)
    {
        UnreadPopup.Visibility = Visibility.Collapsed;
        NotificationsNav.IsChecked = true;
    }

    private void OpenLatestPopupNotification(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var latest = store.NotificationsFor(account).FirstOrDefault(notice => !notice.IsRead);
        UnreadPopup.Visibility = Visibility.Collapsed;
        return latest is null ? "" : OpenNotice(latest);
    });

    private void DismissUnreadPopup(object sender, RoutedEventArgs e) => UnreadPopup.Visibility = Visibility.Collapsed;
}
