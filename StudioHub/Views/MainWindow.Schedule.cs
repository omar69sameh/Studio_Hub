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
            { Lead: null } => "Assign the project before scheduling a check-up.",
            _ when CheckpointGrid.Items.Count == 0 => "No check-ups scheduled yet.",
            _ => "Select a check-up to edit its schedule, or add a new one."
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
        CheckpointExpectedBox.Text = checkpoint?.Expected ?? "";
        NewCheckpointButton.IsEnabled = checkpoint is not null;
        SaveCheckpointButton.Content = checkpoint is null ? "_Schedule check-up" : "_Save schedule changes";
        CheckpointSaveStatus.Text = "";
    }

    private void NewScheduledCheckup(object sender, RoutedEventArgs e) => CheckpointGrid.SelectedIndex = -1;

    private void SaveScheduledCheckup(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = ProjectsGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var existing = (CheckpointGrid.SelectedItem as CheckpointRow)?.Checkpoint;
        var due = CheckpointDueBox.Date ?? throw new ArgumentException("Choose the check-up due date.");

        var checkpoint = store.SaveCheckpoint(project.Id, existing?.Id, CheckpointTitleBox.Text,
            CheckpointOwnerBox.SelectedItem as string, due, CheckpointExpectedBox.Text);
        RefreshAssignmentProjects(project.Id);
        CheckpointGrid.SelectedItem = CheckpointGrid.Items.OfType<CheckpointRow>().First(row => row.Checkpoint.Id == checkpoint.Id);
        CheckpointSaveStatus.Text = $"{checkpoint.Title} is due {checkpoint.DueLabel}.";
        return "";
    });

    private void LoadMyDay()
    {
        var today = DemoStore.CairoToday();
        var items = store.MyDayFor(account.Name, today);
        MyDayDate.Text = today.ToString("dddd, dd MMMM yyyy", CultureInfo.InvariantCulture);
        MyDayGrid.ItemsSource = items;
        MyDayGrid.SelectedIndex = items.Length > 0 ? 0 : -1;
        MyDayGrid.Visibility = VisibleWhen(items.Length > 0);
        MyDayEmpty.Visibility = VisibleWhen(items.Length == 0);
    }

    private void MyDaySelectionChanged(object sender, SelectionChangedEventArgs e) =>
        OpenMyDayButton.Visibility = VisibleWhen(MyDayGrid.SelectedItem is MyDayItem);

    private void OpenMyDayProject(object sender, RoutedEventArgs e)
    {
        if (MyDayGrid.SelectedItem is MyDayItem item)
            TryAction(() =>
            {
                if (item.MeetingId is Guid meetingId)
                    return OpenMeeting(meetingId, item.MeetingActionId);
                var status = OpenDesignerProject(item.ProjectId, item.CheckpointId, null, item.CheckpointId.HasValue);
                if (status.Length == 0 && item.CheckpointId is null)
                    Dispatcher.BeginInvoke(new Action(() => DesignerFinalPanel.BringIntoView()));
                return status;
            });
    }

    private string OpenDesignerProject(string projectId, Guid? checkpointId, int? version, bool showCheckup, Guid? clientFeedbackId = null)
    {
        if (!store.Projects.Any(project => project.Id == projectId && project.IsDesignAvailableTo(account.Name)))
            return "This project is unavailable in your design workspace.";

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

    private void ShowUnreadPopup()
    {
        var unread = store.NotificationsFor(account).Where(notice => !notice.IsRead).ToArray();
        if (unread.Length == 0)
            return;

        UnreadPopupTitle.Text = unread.Length == 1 ? "1 unread notification" : $"{unread.Length} unread notifications";
        UnreadPopupItems.ItemsSource = unread.Take(3);
        UnreadPopup.Visibility = Visibility.Visible;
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
