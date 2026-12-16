using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private sealed class CheckupDraft
    {
        public string Notes { get; set; } = "";
        public ObservableCollection<CheckupSource> Sources { get; } = [];
    }

    private sealed record DesignerCheckpointChoice(ScheduledCheckup? Checkpoint = null, ClientFeedbackRound? Feedback = null)
    {
        public string Label => Feedback is not null ? $"Client revision · {Feedback.Title}"
            : Checkpoint?.Label ?? "";
    }

    private readonly Dictionary<(string ProjectId, Guid? CheckpointId, Guid? ClientFeedbackId, int? Revision), CheckupDraft> checkupDrafts = [];
    private bool packageOperationRunning;

    private sealed record MyCheckupRow(Project Project, ScheduledCheckup Request, string Requester, string Status, bool Open);

    private void LoadMyCheckups(Guid? selectedId = null)
    {
        if (ProjectCheckupHost.Child is not null)
        {
            ProjectCheckupHost.Child = null;
            MyCheckupHost.Child = DesignerCheckupPanel;
        }
        DesignerCheckpointLabel.Visibility = DesignerCheckpointBox.Visibility = Visibility.Collapsed;
        SelectDesignerCheckup((DesignerGrid.SelectedItem as DesignerRow)?.Project);
        var today = DemoStore.CairoToday();
        var rows = AccessibleProjects().SelectMany(project => DemoStore.CheckpointRows(project, today)
                .Where(row => row.Designer == account.Name)
                .Select(row => new MyCheckupRow(project, row.Checkpoint,
                    row.Checkpoint.RequestedById is string id ? store.PersonName(id) : "Admin",
                    row.Status, DemoStore.CheckpointOpen(project, row.Checkpoint, account.Name))))
            .OrderByDescending(row => row.Open).ThenBy(row => row.Request.Due).ToArray();
        MyCheckupsSummary.Text = rows.Length == 0 ? "No check-ups yet" : $"{rows.Count(row => row.Open)} to send";
        MyCheckupsGrid.Visibility = VisibleWhen(rows.Length > 0);
        MyCheckupsGrid.ItemsSource = rows;
        MyCheckupsGrid.SelectedItem = rows.FirstOrDefault(row => row.Request.Id == selectedId) ?? rows.FirstOrDefault();
        DesignerCheckupPanel.Visibility = VisibleWhen(rows.Length > 0);
    }

    private void MyCheckupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MyCheckupsGrid.SelectedItem is not MyCheckupRow selected) return;
        DesignerGrid.SelectedItem = DesignerGrid.Items.OfType<DesignerRow>().First(row => row.Id == selected.Project.Id);
        SelectDesignerCheckup(selected.Project);
        DesignerCheckpointBox.SelectedItem = DesignerCheckpointBox.Items.OfType<DesignerCheckpointChoice>()
            .First(choice => choice.Checkpoint?.Id == selected.Request.Id);
        DesignerCheckupHeading.Text = $"{selected.Project.Title} · {selected.Request.Title}";
    }

    private void SelectDesignerCheckup(Project? project)
    {
        bool inbox = MyCheckupsNav.IsChecked == true;
        var scheduled = !inbox ? [] : project?.Checkpoints?.Where(checkpoint => checkpoint.Designer == account.Name)
            .OrderBy(checkpoint => checkpoint.Due).ToArray() ?? [];
        var feedback = inbox ? [] : project?.ClientFeedback?.Where(round => round.Designer == account.Name).Reverse().ToArray() ?? [];
        var choices = scheduled.Select(checkpoint => new DesignerCheckpointChoice(checkpoint)).ToList();
        choices.AddRange(feedback.Select(round => new DesignerCheckpointChoice(Feedback: round)));
        DesignerCheckupPanel.Visibility = VisibleWhen(choices.Count > 0);
        DesignerCheckupHeading.Text = scheduled.Length == 0 ? "Client revisions"
            : feedback.Length == 0 ? "Scheduled check-ups" : "Scheduled check-ups and client revisions";
        DesignerCheckpointBox.ItemsSource = choices;
        DesignerCheckpointBox.SelectedItem = choices.FirstOrDefault(choice => project is not null
            && ((choice.Checkpoint is ScheduledCheckup checkpoint && DemoStore.CheckpointOpen(project, checkpoint, account.Name))
                || (choice.Feedback is ClientFeedbackRound round && DemoStore.ClientFeedbackOpen(project, round, account.Name))))
            ?? choices.FirstOrDefault();
        LoadDesignerCheckupVersions();
    }

    private void DesignerCheckpointChanged(object sender, SelectionChangedEventArgs e) => LoadDesignerCheckupVersions();

    private ScheduledCheckup? SelectedDesignerCheckpoint => (DesignerCheckpointBox.SelectedItem as DesignerCheckpointChoice)?.Checkpoint;
    private ClientFeedbackRound? SelectedDesignerFeedback => (DesignerCheckpointBox.SelectedItem as DesignerCheckpointChoice)?.Feedback;

    private void LoadDesignerCheckupVersions()
    {
        var project = (DesignerGrid.SelectedItem as DesignerRow)?.Project;
        var checkpoint = SelectedDesignerCheckpoint;
        var feedback = SelectedDesignerFeedback;
        var ownCheckups = project?.Checkups?.Where(checkup => checkup.Designer == account.Name
            && checkup.CheckpointId == checkpoint?.Id && checkup.ClientFeedbackId == feedback?.Id)
            .Reverse().ToArray() ?? [];
        DesignerCheckpointExpected.Text = checkpoint?.Expected ?? "";
        DesignerCheckpointExpected.Visibility = VisibleWhen(DesignerCheckpointExpected.Text.Length > 0);
        DesignerClientComments.Text = feedback is null ? "" : $"Client comments\n{feedback.Comments}";
        DesignerClientComments.Visibility = VisibleWhen(feedback is not null);
        DesignerCheckupStatus.Visibility = VisibleWhen(ownCheckups.Length == 0);
        DesignerCheckupStatus.Text = feedback is not null ? "Awaiting your revised files."
            : checkpoint is not null ? $"Due {checkpoint.DueLabel} · No submission yet." : "";
        DesignerCheckupBox.Visibility = VisibleWhen(ownCheckups.Length > 0);
        DesignerCheckupBox.ItemsSource = ownCheckups;
        DesignerCheckupBox.SelectedIndex = ownCheckups.Length > 0 ? 0 : -1;
        UpdateDesignerCheckup();
    }

    private void DesignerCheckupChanged(object sender, SelectionChangedEventArgs e) => UpdateDesignerCheckup();

    private void UpdateDesignerCheckup()
    {
        var project = (DesignerGrid.SelectedItem as DesignerRow)?.Project;
        var checkpoint = SelectedDesignerCheckpoint;
        var feedback = SelectedDesignerFeedback;
        var checkup = DesignerCheckupBox.SelectedItem as ProjectCheckup;
        var returnedVersion = checkup?.Decision == ReviewDecision.ChangesRequested ? checkup.Version : (int?)null;
        bool alreadyRevised = returnedVersion is int version && project?.Checkups?.Any(item => item.RevisesVersion == version) == true;
        DesignerCheckupSavedNotes.Text = checkup?.Notes is { Length: > 0 } savedNotes ? $"Submitted notes\n{savedNotes}" : "";
        DesignerCheckupSavedNotes.Visibility = VisibleWhen(DesignerCheckupSavedNotes.Text.Length > 0);
        DesignerCheckupFeedback.Text = checkup?.ReviewComment is string comment ? $"Review comments\n{comment}" : "";
        DesignerCheckupFeedback.Visibility = VisibleWhen(DesignerCheckupFeedback.Text.Length > 0);
        DownloadOwnCheckupButton.Visibility = VisibleWhen(checkup is not null);
        CheckupRevisionHint.Text = returnedVersion is null ? "" : alreadyRevised
            ? $"A revision was already sent for check-up {returnedVersion}."
            : $"Your next submission will revise check-up {returnedVersion}.";
        CheckupRevisionHint.Visibility = VisibleWhen(CheckupRevisionHint.Text.Length > 0 && (project is { DeliveredOn: null } || feedback is not null));

        bool canSend = project is not null && !alreadyRevised && (feedback is not null
            ? DemoStore.ClientFeedbackOpen(project, feedback, account.Name)
                && DemoStore.LatestClientRevision(project, feedback.Id)?.Version == returnedVersion
            : checkpoint is not null && DemoStore.CheckpointOpen(project, checkpoint, account.Name)
                && DemoStore.LatestCheckpointSubmission(project, checkpoint.Id)?.Version == returnedVersion);
        CheckupEditor.Visibility = VisibleWhen(canSend);
        if (!canSend || project is null)
        {
            CheckupNotesBox.DataContext = null;
            CheckupSources.ItemsSource = null;
            UpdateCheckupDraft();
            return;
        }

        var key = (project.Id, checkpoint?.Id, feedback?.Id, returnedVersion);
        if (!checkupDrafts.TryGetValue(key, out var draft))
        {
            draft = new CheckupDraft();
            checkupDrafts.Add(key, draft);
        }
        CheckupNotesBox.DataContext = draft;
        CheckupSources.ItemsSource = draft.Sources;
        SendCheckupButton.Content = feedback is not null ? "_Submit revised files"
            : returnedVersion is null ? "_Send check-up" : "_Send revised check-up";
        UpdateCheckupDraft();
    }

    private void AddCheckupFiles(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Add check-up source files", Multiselect = true, Filter = "All files (*.*)|*.*" };
        if (picker.ShowDialog(this) == true)
            AddCheckupSources(picker.FileNames.Select(path => new CheckupSource(path, IsFolder: false)));
    }

    private void AddCheckupFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Add a check-up source folder" };
        if (picker.ShowDialog(this) == true)
            AddCheckupSources([new CheckupSource(picker.FolderName, IsFolder: true)]);
    }

    private void AddCheckupSources(IEnumerable<CheckupSource> sources)
    {
        if (CheckupSources.ItemsSource is not ObservableCollection<CheckupSource> draft)
            return;

        foreach (var source in sources)
        {
            if (!draft.Any(item => string.Equals(item.Path, source.Path, StringComparison.OrdinalIgnoreCase)))
                draft.Add(source);
        }
        UpdateCheckupDraft();
    }

    private void RemoveCheckupSource(object sender, RoutedEventArgs e)
    {
        if (CheckupSources.SelectedItem is CheckupSource source && CheckupSources.ItemsSource is ObservableCollection<CheckupSource> draft)
            draft.Remove(source);
        UpdateCheckupDraft();
    }

    private void CheckupSourceChanged(object sender, SelectionChangedEventArgs e) =>
        RemoveCheckupSourceButton.IsEnabled = CheckupSources.SelectedItem is CheckupSource;

    private void UpdateCheckupDraft()
    {
        bool hasSources = CheckupSources.Items.Count > 0;
        SendCheckupButton.IsEnabled = hasSources;
        CheckupSources.Visibility = VisibleWhen(hasSources);
    }

    private async void SendCheckup(object sender, RoutedEventArgs e)
    {
        if (DesignerGrid.SelectedItem is not DesignerRow row)
            return;

        var sources = CheckupSources.Items.OfType<CheckupSource>().ToArray();
        string notes = CheckupNotesBox.Text;
        var selected = DesignerCheckupBox.SelectedItem as ProjectCheckup;
        var revisesVersion = selected?.Decision == ReviewDecision.ChangesRequested ? selected.Version : (int?)null;
        var checkpointId = SelectedDesignerCheckpoint?.Id;
        var feedbackId = SelectedDesignerFeedback?.Id;
        await RunPackageOperation("Packaging source files…", () =>
            store.SubmitCheckup(row.Id, account.Name, notes, sources, revisesVersion, checkpointId, feedbackId), checkup =>
        {
            checkupDrafts.Remove((row.Id, checkpointId, feedbackId, revisesVersion));
            LoadDesignerProjects(row.Id);
            DesignerCheckpointBox.SelectedItem = DesignerCheckpointBox.Items.OfType<DesignerCheckpointChoice>()
                .FirstOrDefault(choice => choice.Checkpoint?.Id == checkpointId && choice.Feedback?.Id == feedbackId);
            if (MyCheckupsNav.IsChecked == true) LoadMyCheckups(checkpointId);
            LoadNotifications();
            StatusText.Text = feedbackId.HasValue ? $"Client revision {checkup.Version} sent to the admin."
                : $"Check-up {checkup.Version} sent to the admin.";
        });
    }

    private void SelectAdminCheckups(Project? project)
    {
        AdminCheckupPanel.Visibility = VisibleWhen(project is not null);
        var checkups = project?.Checkups ?? [];
        AdminCheckupControls.Visibility = VisibleWhen(checkups.Length > 0);
        NoCheckups.Visibility = VisibleWhen(checkups.Length == 0);
        AdminCheckupBox.ItemsSource = checkups.Reverse().ToArray();
        AdminCheckupBox.SelectedIndex = checkups.Length > 0 ? 0 : -1;
    }

    private void AdminCheckupChanged(object sender, SelectionChangedEventArgs e)
    {
        var checkup = AdminCheckupBox.SelectedItem as ProjectCheckup;
        var project = ProjectsGrid.SelectedItem as Project;
        var checkpoint = project?.Checkpoints?.FirstOrDefault(item => item.Id == checkup?.CheckpointId);
        string schedule = checkpoint is null ? "" : $"Scheduled check-up: {checkpoint.Title} (due {checkpoint.DueLabel}).\n";
        var feedback = project?.ClientFeedback?.FirstOrDefault(item => item.Id == checkup?.ClientFeedbackId);
        string feedbackContext = feedback is null ? "" : $"{feedback.Title}\nClient comments: {feedback.Comments}\n";
        string revision = checkup?.RevisesVersion is int prior ? $"Revision of version {prior}.\n" : "";
        AdminCheckupNotes.Text = (schedule + feedbackContext + revision + checkup?.Notes).TrimEnd();
        AdminCheckupNotes.Visibility = VisibleWhen(AdminCheckupNotes.Text.Length > 0);
        DownloadCheckupButton.IsEnabled = checkup is not null;
        CheckupCommentsBox.Clear();
        CheckupDecisionActions.Visibility = VisibleWhen(checkup is { Decision: null });
        SavedCheckupComments.Text = checkup?.ReviewComment is string comment ? $"Review comments\n{comment}" : "";
        SavedCheckupComments.Visibility = VisibleWhen(SavedCheckupComments.Text.Length > 0);
    }

    private async void DownloadCheckup(object sender, RoutedEventArgs e)
    {
        if (AdminCheckupBox.SelectedItem is ProjectCheckup checkup)
            await SaveCheckupPackage(checkup);
    }

    private async void DownloadOwnCheckup(object sender, RoutedEventArgs e)
    {
        if (DesignerCheckupBox.SelectedItem is ProjectCheckup checkup)
            await SaveCheckupPackage(checkup);
    }

    private Task SaveCheckupPackage(ProjectCheckup checkup) =>
        SaveSourcePackage(checkup.PackageId, checkup.PackageName, "Save check-up source package");

    private async Task SaveSourcePackage(Guid packageId, string packageName, string title)
    {
        var picker = new SaveFileDialog { FileName = packageName, Title = title, Filter = "ZIP files (*.zip)|*.zip" };
        if (picker.ShowDialog(this) != true)
            return;

        await RunPackageOperation("Saving source package…", () =>
        {
            string staged = picker.FileName + $".{Guid.NewGuid():N}.tmp";
            try
            {
                File.Copy(store.PackagePath(packageId), staged);
                File.Move(staged, picker.FileName, overwrite: true);
            }
            finally
            {
                File.Delete(staged);
            }
            return picker.SafeFileName;
        }, name => StatusText.Text = $"Saved {name}.");
    }

    private void ApproveCheckup(object sender, RoutedEventArgs e) => SaveCheckupDecision(ReviewDecision.Approved);

    private void SendBackCheckup(object sender, RoutedEventArgs e) => SaveCheckupDecision(ReviewDecision.ChangesRequested);

    private void SaveCheckupDecision(ReviewDecision decision) => TryAction(() =>
    {
        var project = ProjectsGrid.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var checkup = AdminCheckupBox.SelectedItem as ProjectCheckup ?? throw new ArgumentException("Select a check-up.");
        store.DecideCheckup(project.Id, checkup.Version, decision, CheckupCommentsBox.Text);
        RefreshAssignmentProjects(project.Id);
        AdminCheckupBox.SelectedItem = AdminCheckupBox.Items.OfType<ProjectCheckup>()
            .First(item => item.Version == checkup.Version);
        string label = checkup.ClientFeedbackId.HasValue ? "Client revision" : "Check-up";
        return decision == ReviewDecision.Approved
            ? $"{label} {checkup.Version} approved."
            : $"{label} {checkup.Version} sent back to {checkup.Designer}.";
    });

    private async Task RunPackageOperation<T>(string message, Func<T> operation, Action<T> showResult)
    {
        if (packageOperationRunning)
            return;

        packageOperationRunning = true;
        IsEnabled = false;
        StatusText.Text = message;
        try
        {
            showResult(await Task.Run(operation));
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = error.Message;
        }
        finally
        {
            IsEnabled = true;
            packageOperationRunning = false;
        }
    }
}
