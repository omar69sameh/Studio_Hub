using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private sealed class ProjectSummaryDraft(Project project)
    {
        internal string ProjectId { get; } = project.Id;
        internal string Text { get; set; } = project.BriefSummary ?? "";
        internal DateOnly? SuggestedDeadline { get; set; } = project.SuggestedDeadline;
        internal BriefAnalysis? Analysis { get; set; } = project.Analysis;
        internal string Status { get; set; } = "";
    }

    private readonly Dictionary<string, ProjectSummaryDraft> projectSummaryDrafts = [];
    private sealed class AutomaticSummaryJob
    {
        internal CancellationTokenSource Cancellation { get; } = new();
        internal string? ProjectId { get; set; }
    }

    private readonly Dictionary<string, AutomaticSummaryJob> savedSummaryJobs = [];
    private AutomaticSummaryJob? intakeSummaryJob;
    private bool intakeAutoSummary;
    private string generatedIntakeSummary = "";
    private readonly BriefAnalysisCache briefCache = new();
    private CancellationTokenSource? briefSummaryRequest;
    private string? summaryRequestProjectId;
    private ProjectSummaryDraft? currentProjectSummary;
    private DateOnly? intakeSuggestedDeadline;
    private BriefAnalysis? intakeAnalysis;

    private void DraftBriefSummary(object sender, RoutedEventArgs e)
    {
        StartIntakeSummary(refresh: true);
    }

    private void StartIntakeSummary(bool refresh = false)
    {
        intakeSummaryJob?.Cancellation.Cancel();
        var job = new AutomaticSummaryJob();
        intakeSummaryJob = job;
        DraftSummaryButton.IsEnabled = false;
        ClearTextPreview();
        CancelSummaryButton.Visibility = Visibility.Visible;
        BriefSummaryStatus.Text = "Preparing the brief summary… You can save the project while it runs.";
        _ = RunAutomaticSummary(job, BriefText.Text, intakeAttachments.ToArray(), debounce: true, refresh: refresh);
    }

    private void ResumeSavedBriefSummaries()
    {
        foreach (var project in store.Projects.Where(project => !savedSummaryJobs.ContainsKey(project.Id) && DemoStore.CanResumeSummary(project, account)))
        {
            var job = new AutomaticSummaryJob { ProjectId = project.Id };
            savedSummaryJobs.Add(project.Id, job);
            _ = RunAutomaticSummary(job, project.Brief, project.Attachments, debounce: false);
        }
        if (ProjectsGrid.SelectedItem is Project selected)
        {
            UpdateProjectNextAction(selected);
            SetProjectDraftBusy(false);
        }
        if (DesignerGrid.SelectedItem is DesignerRow row) ShowDesignerSummary(row.Project);
    }

    private string? highlights, fullSummary;
    private bool showFullBrief;

    private void ToggleSummaryMode(object sender, RoutedEventArgs e)
    {
        showFullBrief = !showFullBrief;
        DisplayDesignerSummary();
        DesignerSummary.ScrollToHome();
    }

    private void DisplayDesignerSummary()
    {
        SummaryMode.Visibility = VisibleWhen(highlights != null);
        SummaryMode.Content = showFullBrief ? "Highlights" : "Full summary";
        DesignerSummary.Text = !showFullBrief && highlights != null ? highlights : fullSummary ?? "";
    }

    private void ShowDesignerSummary(Project project)
    {
        SetAnalysisButton(DesignerAnalysisButton, project.Analysis);
        if (fullSummary != project.BriefSummary) showFullBrief = false;
        fullSummary = project.BriefSummary;
        highlights = OllamaBriefSummary.DesignerHighlights(project);
        DisplayDesignerSummary();
        DesignerSummaryPanel.Visibility = VisibleWhen(DesignerSummary.Text.Length > 0);
        bool running = project.BriefSummaryPending && savedSummaryJobs.ContainsKey(project.Id);
        DesignerSummaryProgress.Visibility = VisibleWhen(running);
        DesignerSummaryStatus.Text = running ? "Preparing the brief summary… You can open the original files now."
            : project.BriefSummaryPending ? "Summary paused. You can still open the original files."
            : project.BriefSummaryProvisional ? "Showing the quick preview. Full analysis was unavailable."
            : DesignerSummary.Text.Length == 0 && project.Analysis != null ? "No summary available. See the original brief." : "";
        DesignerSummaryStatus.Visibility = VisibleWhen(DesignerSummaryStatus.Text.Length > 0);
    }

    private void MoveSummaryToProject(string projectId)
    {
        if (intakeSummaryJob is not { } job || job.Cancellation.IsCancellationRequested)
            return;
        job.ProjectId = projectId;
        savedSummaryJobs.Add(projectId, job);
        intakeSummaryJob = null;
    }

    private async Task RunAutomaticSummary(AutomaticSummaryJob job, string brief,
        IReadOnlyList<BriefAttachment> attachments, bool debounce, bool refresh = false)
    {
        using var request = job.Cancellation;
        try
        {
            if (debounce)
                await Task.Delay(550, request.Token);
            var preview = new Progress<string>(text =>
            {
                if (intakeSummaryJob != job || request.IsCancellationRequested) return;
                IntakePreviewText.Text = text;
                IntakePreview.Visibility = Visibility.Visible;
            });
            await ReadBriefDraft(brief, attachments, request.Token, Report, draft =>
            {
                if (job.ProjectId is string projectId)
                {
                    var project = store.Projects.FirstOrDefault(item => item.Id == projectId);
                    if (project is not { BriefSummaryPending: true })
                        return;
                    try
                    {
                        store.SaveBriefAnalysis(projectId, draft, publishSummary: true);
                    }
                    catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
                    {
                        store.ReportError("Saving brief",error);
                        Report($"Summary could not be saved. {error.Message}");
                        return;
                    }
                    UpdateSavedAutomaticSummary(projectId, draft);
                    return;
                }

                intakeSuggestedDeadline = draft.SuggestedDeadline;
                if (draft.SuggestedDeadline != null) OfferDate(draft.SuggestedDeadline);
                intakeAnalysis = draft.Analysis;
                SetAnalysisButton(IntakeAnalysisButton, intakeAnalysis);
                if (!string.IsNullOrWhiteSpace(draft.Text))
                {
                    if (BriefSummaryBox.Text.Length == 0 || BriefSummaryBox.Text == generatedIntakeSummary)
                    {
                        BriefSummaryBox.Text = draft.Text;
                        generatedIntakeSummary = BriefSummaryBox.Text;
                        if (!draft.Analysis.InferenceInterrupted)
                            _=arabicPreparation.PrepareAsync(draft.Text);
                    }
                    BriefSummaryEditor.Visibility = Visibility.Visible;
                }
                DraftSummaryButton.Content = "_Regenerate summary";
                BriefSummaryStatus.Text = DraftStatus(draft, string.IsNullOrWhiteSpace(draft.Text)
                    ? "You can still save the project." : "Review the draft below or save the project.");
                if (intakeSuggestedDeadline is DateOnly date)
                    BriefSummaryStatus.Text += $" Suggested deadline: {Project.FormatDate(date)}.";
            }, preview, refresh);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        finally
        {
            if (job.ProjectId is string projectId && savedSummaryJobs.GetValueOrDefault(projectId) == job)
            {
                savedSummaryJobs.Remove(projectId);
                var saved = store.Projects.FirstOrDefault(p => p.Id == projectId);
                if (saved != null && (DesignerGrid.SelectedItem as DesignerRow)?.Id == projectId)
                    ShowDesignerSummary(saved);
                if ((ProjectsGrid.SelectedItem as Project)?.Id == projectId)
                {
                    UpdateProjectNextAction(saved);
                    SetProjectDraftBusy(briefSummaryRequest != null);
                }
            }
            if (intakeSummaryJob == job)
            {
                intakeSummaryJob = null;
                DraftSummaryButton.IsEnabled = true;
                CancelSummaryButton.Visibility = Visibility.Collapsed;
            }
        }

        void Report(string message)
        {
            if (job.ProjectId is string id)
            {
                if (savedSummaryJobs.GetValueOrDefault(id) == job && (ProjectsGrid.SelectedItem as Project)?.Id == id
                    && store.Projects.Any(p => p.Id == id && p.BriefSummaryPending))
                    SetProjectSummaryStatus(message.Replace(" You can save now.", ""));
            }
            else if (intakeSummaryJob == job)
                BriefSummaryStatus.Text = message;
        }
    }

    private void UpdateSavedAutomaticSummary(string projectId, BriefDraft draft)
    {
        var saved = store.Projects.First(item => item.Id == projectId);
        arabicPreparation.Prepare(saved);
        if (projectSummaryDrafts.TryGetValue(projectId, out var editing))
        {
            if (string.IsNullOrWhiteSpace(editing.Text))
                editing.Text = saved.BriefSummary ?? "";
            editing.SuggestedDeadline = saved.SuggestedDeadline;
            editing.Analysis = saved.Analysis;
            if (editing == currentProjectSummary)
            {
                ProjectSummary.Text = editing.Text;
                ShowProjectDeadline(editing.SuggestedDeadline);
            }
        }
        if ((ProjectsGrid.SelectedItem as Project)?.Id == projectId)
        {
            SetAnalysisButton(ProjectAnalysisButton, saved.Analysis);
            if (saved.BriefIsShared)
            {
                ProjectSummary.Text = saved.BriefSummary ?? "";
                ShowProjectDeadline(saved.SuggestedDeadline);
            }
            ShowOverviewBrief(saved);
            if (revisionProject == saved.Id && revisedFiles.Count == 0 && BriefChangeSummaryBox.Text.Length == 0
                && BriefRevisedSummaryBox.Text == generatedSummary && !string.IsNullOrWhiteSpace(saved.BriefSummary))
                BriefRevisedSummaryBox.Text = revisionBase = generatedSummary = saved.BriefSummary;
            var message = draft.Analysis.NeedsRetry ? "Analysis incomplete. Check the originals or select Analyze brief to retry."
                : string.IsNullOrWhiteSpace(saved.BriefSummary) ? "No summary generated. Check the original files."
                : saved.BriefSummaryProvisional ? "Showing the quick preview. Try analyzing again."
                : saved.BriefIsShared ? "Brief summary available to the team." : "Review the draft summary.";
            SetProjectSummaryStatus(DraftStatus(draft, message));
        }
        if ((AssignmentProject.SelectedItem as Project)?.Id == projectId)
        {
            ShowAssignmentAnalysis(saved);
            if (saved.Due is null && (DeadlineBox.Date is null || unconfirmedDeadline.HasValue))
            {
                if (saved.SuggestedDeadline is DateOnly date)
                    SetAssignmentDeadline(null, date);
                else if (unconfirmedDeadline.HasValue && saved.Analysis?.Conflicts.Length > 0)
                {
                    SetAssignmentDeadline(null, null);
                    DeadlineHint.Text = "The analysis found conflicting dates. Check the sources and choose a date.";
                    DeadlineHint.Visibility = Visibility.Visible;
                }
            }
        }
    }

    private async void GenerateProjectSummary(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is not Project selection
            || store.Projects.FirstOrDefault(project => project.Id == selection.Id) is not Project project)
            return;
        var editing = currentProjectSummary;
        if (briefSummaryRequest is not null)
            return;
        if (savedSummaryJobs.TryGetValue(project.Id, out var automatic))
            automatic.Cancellation.Cancel();
        using var request = new CancellationTokenSource();
        briefSummaryRequest = request;
        summaryRequestProjectId = project.Id;
        SetProjectDraftBusy(true);
        try
        {
            await ReadBriefDraft(project.Brief, project.Attachments, request.Token, SetProjectSummaryStatus, draft =>
            {
                if (store.Projects.FirstOrDefault(item => item.Id == project.Id)?.LatestConfirmedBriefVersion?.Id
                    != project.LatestConfirmedBriefVersion?.Id) return;
                if (editing is null || store.Projects.Any(item => item.Id == project.Id && item.BriefIsShared))
                {
                    TryAction(() =>
                    {
                        store.SaveBriefAnalysis(project.Id, draft, publishSummary: false);
                        UpdateSavedAutomaticSummary(project.Id, draft);
                        return "";
                    });
                    return;
                }
                if (draft.Analysis.HasEvidence || editing.Analysis is null)
                {
                    editing.Analysis = draft.Analysis.KeepConfirmedDates(editing.Analysis);
                    editing.SuggestedDeadline = draft.SuggestedDeadline;
                }
                if (!string.IsNullOrWhiteSpace(draft.Text))
                {
                    ProjectSummary.Text = draft.Text;
                    if (!draft.Analysis.InferenceInterrupted)
                        _=arabicPreparation.PrepareAsync(draft.Text);
                }
                ShowProjectDeadline(editing.SuggestedDeadline);
                SetAnalysisButton(ProjectAnalysisButton, editing.Analysis);
                SetProjectSummaryStatus(DraftStatus(draft, draft.Analysis.NeedsRetry
                    ? "Incomplete analysis. Check the originals or retry."
                    : "Review the analysis, then save if you want to keep this draft."));
            });
        }
        finally
        {
            briefSummaryRequest = null;
            summaryRequestProjectId = null;
            SetProjectDraftBusy(false);
        }
    }

    private async Task ReadBriefDraft(string brief, IReadOnlyList<BriefAttachment> attachments,
        CancellationToken cancellation, Action<string> report, Action<BriefDraft> showResult, IProgress<string>? preview = null, bool refresh = false)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        bool completed=false;
        string stage = "Reading brief sources on this PC…";
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Report($"{stage}  ·  {(int)elapsed.Elapsed.TotalSeconds}s");
        Report(stage);
        timer.Start();
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (!timer.IsEnabled) return;
                stage = preview == null ? message : message + " You can save now.";
                Report(stage);
            });
            var draft = await Task.Run(() => briefCache.DraftAsync(brief, attachments, progress, cancellation,
                preview, refresh: refresh || preview == null), cancellation);
            completed=true;
            if (!cancellation.IsCancellationRequested)
                showResult(draft);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException error)
        {
            store.ReportError("Brief analysis",error);
            Report("Ollama took too long to respond. Try analyzing a smaller batch of pages or images.");
        }
        catch (HttpRequestException error)
        {
            store.ReportError("Brief analysis",error);
            Report("Could not reach Ollama. Open Ollama on this PC and try again.");
        }
        catch (JsonException error)
        {
            store.ReportError("Brief analysis",error);
            Report("Ollama returned a draft Briefcase could not read. Try generating it again.");
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            store.ReportError("Brief analysis",error);
            Report(error.Message);
        }
        finally
        {
            timer.Stop();
            if(!cancellation.IsCancellationRequested) store.TrackAnalysis(false,completed,elapsed.ElapsedMilliseconds);
        }

        void Report(string message)
        {
            if (!cancellation.IsCancellationRequested)
                report(message);
        }
    }

    private static string DraftStatus(BriefDraft draft, string message) =>
        message
        + (draft.Warnings.Count == 0 ? "" : $" {draft.Warnings[0]}");

    private void SetProjectDraftBusy(bool busy)
    {
        var project = store.Projects.FirstOrDefault(project => project.Id == (ProjectsGrid.SelectedItem as Project)?.Id);
        bool canEdit = project is { BriefIsShared: false };
        GenerateProjectSummaryButton.Visibility = VisibleWhen(project is not null);
        SaveProjectSummaryButton.Visibility = VisibleWhen(canEdit);
        bool running = project is { BriefSummaryPending: true } && savedSummaryJobs.ContainsKey(project.Id);
        SummaryProgress.Visibility = VisibleWhen(project != null && (running || busy && summaryRequestProjectId == project.Id));
        GenerateProjectSummaryButton.IsEnabled = project is not null && !busy && !running;
        SaveProjectSummaryButton.IsEnabled = canEdit && !busy;
        ProjectSummary.IsReadOnly = !canEdit;
        ProjectSummary.IsEnabled = !busy;
        CancelProjectSummaryButton.Visibility = VisibleWhen(project is not null && busy);
    }

    private void CancelBriefSummary(object sender, RoutedEventArgs e)
    {
        StopIntakeSummary();
        BriefSummaryStatus.Text = "Summary paused. You can draft it again here.";
    }

    private void CancelProjectSummary(object sender, RoutedEventArgs e)
    {
        briefSummaryRequest?.Cancel();
        SetProjectSummaryStatus("Draft cancelled.");
    }

    private void SelectProjectSummary(Project? project)
    {
        var saved = store.Projects.FirstOrDefault(item => item.Id == project?.Id);
        if (briefSummaryRequest is not null && summaryRequestProjectId != project?.Id)
        {
            briefSummaryRequest?.Cancel();
            SetProjectSummaryStatus("Draft cancelled when changing projects.");
        }

        currentProjectSummary = null;
        if (saved is { BriefIsShared: true })
        {
            projectSummaryDrafts.Remove(saved.Id);
            ProjectSummary.Text = saved.BriefSummary ?? "";
            ProjectSummaryStatus.Text = saved.BriefSummaryPending && savedSummaryJobs.ContainsKey(saved.Id)
                ? "Preparing the brief summary for the team…"
                : saved.BriefSummaryPending ? "Analysis incomplete. Select Analyze brief to retry."
                : string.IsNullOrWhiteSpace(saved.BriefSummary) ? "No summary yet. Analyze the brief to prepare one."
                : "The shared brief is read-only. Use Brief history to confirm a revision.";
            ShowProjectDeadline(saved.SuggestedDeadline);
            SetAnalysisButton(ProjectAnalysisButton, saved.Analysis);
            SetProjectDraftBusy(false);
            return;
        }
        if (saved is not null)
        {
            if (!projectSummaryDrafts.TryGetValue(saved.Id, out var draft))
            {
                draft = new ProjectSummaryDraft(saved);
                if (saved.BriefSummaryPending)
                    draft.Status = savedSummaryJobs.ContainsKey(saved.Id)
                        ? "Preparing the brief summary…" : "Automatic summary pending.";
                projectSummaryDrafts.Add(saved.Id, draft);
            }
            currentProjectSummary = draft;
        }

        ProjectSummary.Text = currentProjectSummary?.Text ?? "";
        ProjectSummaryStatus.Text = currentProjectSummary?.Status ?? "";
        SetAnalysisButton(ProjectAnalysisButton, currentProjectSummary?.Analysis);
        ShowProjectDeadline(currentProjectSummary?.SuggestedDeadline);
        SetProjectDraftBusy(briefSummaryRequest is not null);
    }

    private void ShowProjectDeadline(DateOnly? date)
    {
        ProjectSuggestedDeadline.Text = date is null ? "" : $"Suggested deadline from brief: {Project.FormatDate(date)}";
        ProjectSuggestedDeadline.Visibility = VisibleWhen(date is not null);
    }

    private void SetProjectSummaryStatus(string message)
    {
        if (currentProjectSummary is not null)
            currentProjectSummary.Status = message;
        ProjectSummaryStatus.Text = message;
    }

    private void ProjectSummaryChanged(object sender, TextChangedEventArgs e)
    {
        if (currentProjectSummary is not null)
            currentProjectSummary.Text = ProjectSummary.Text;
    }

    private void SaveProjectSummary(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var editing = currentProjectSummary ?? throw new ArgumentException("Select a project.");
        store.SaveBriefSummary(editing.ProjectId, editing.Text, editing.SuggestedDeadline, editing.Analysis);
        arabicPreparation.Prepare(store.Projects.First(p=>p.Id==editing.ProjectId));
        projectSummaryDrafts.Remove(editing.ProjectId);
        RefreshAssignmentProjects(editing.ProjectId);
        SetProjectSummaryStatus("Summary saved. The team will see it when the brief is shared.");
        return "";
    });

    private void BriefTextChanged(object sender, TextChangedEventArgs e) => BriefSourcesChanged(attachmentsChanged: false);

    private void BriefSourcesChanged(bool attachmentsChanged)
    {
        if (BriefSummaryStatus is null)
            return;
        if (attachmentsChanged)
            intakeAutoSummary = intakeAttachments.Count > 0;
        var manual = BriefSummaryBox.Text != generatedIntakeSummary ? BriefSummaryBox.Text : "";
        ResetBriefSummary();
        if (manual.Length > 0)
        {
            BriefSummaryBox.Text = manual;
            BriefSummaryEditor.Visibility = Visibility.Visible;
        }
        ReadIntakeFacts();
        if (intakeAutoSummary)
            StartIntakeSummary();
    }

    private void StopIntakeSummary()
    {
        intakeSummaryJob?.Cancellation.Cancel();
        intakeSummaryJob = null;
        DraftSummaryButton.IsEnabled = true;
        CancelSummaryButton.Visibility = Visibility.Collapsed;
    }

    private void StopBriefSummaryJobs()
    {
        briefSummaryRequest?.Cancel();
        intakeSummaryJob?.Cancellation.Cancel();
        foreach (var job in savedSummaryJobs.Values.ToArray())
        {
            job.Cancellation.Cancel();
        }
    }

    private void ClearBriefSummary(object sender, RoutedEventArgs e) => ResetBriefSummary();

    private void ClearTextPreview()
    {
        IntakePreview.Visibility = Visibility.Collapsed;
        IntakePreview.IsExpanded = false;
        IntakePreviewText.Clear();
    }

    private void ResetBriefSummary()
    {
        ClearTextPreview();
        StopIntakeSummary();
        intakeSuggestedDeadline = null;
        intakeAnalysis = null;
        SetAnalysisButton(IntakeAnalysisButton, null);
        generatedIntakeSummary = "";
        BriefSummaryBox.Clear();
        BriefSummaryEditor.Visibility = Visibility.Collapsed;
        BriefSummaryStatus.Text = "The summary starts automatically when you attach the brief.";
        DraftSummaryButton.Content = "_Draft brief summary";
    }

    private void OpenIntakeAnalysis(object sender, RoutedEventArgs e)
    {
        if (intakeAnalysis is { } analysis)
            new BriefAnalysisWindow(analysis, BriefText.Text, intakeAttachments.ToArray(), (_, updated) => intakeAnalysis = updated)
                { Owner = this }.ShowDialog();
    }

    private void OpenProjectAnalysis(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is not Project selected)
            return;
        var saved = store.Projects.First(item => item.Id == selected.Id);
        if (currentProjectSummary?.Analysis is BriefAnalysis draft && !ReferenceEquals(draft, saved.Analysis))
        {
            var editing = currentProjectSummary;
            new BriefAnalysisWindow(draft, saved.Brief, saved.Attachments, (_, updated) => editing.Analysis = updated)
                { Owner = this }.ShowDialog();
            return;
        }
        OpenSavedAnalysis(saved);
    }

    private void OpenAssignmentAnalysis(object sender, RoutedEventArgs e) =>
        OpenSavedAnalysis(AssignmentProject.SelectedItem as Project);

    private void OpenDesignerAnalysis(object sender, RoutedEventArgs e) =>
        OpenSavedAnalysis((DesignerGrid.SelectedItem as DesignerRow)?.Project);

    private void OpenCreativeAnalysis(object sender, RoutedEventArgs e) =>
        OpenSavedAnalysis(CreativeProjectBox.SelectedItem as Project);

    private void OpenSavedAnalysis(Project? selected)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        if (project?.Analysis is not BriefAnalysis analysis)
            return;
        new BriefAnalysisWindow(analysis, project.Brief, project.Attachments,
            account.Can(P.Brief) ? (previous, updated) =>
            {
                store.ConfirmBriefAnalysisDates(project.Id, previous, updated);
                if (projectSummaryDrafts.TryGetValue(project.Id, out var draft) && ReferenceEquals(draft.Analysis, previous))
                    draft.Analysis = updated;
            } : null) { Owner = this }.ShowDialog();
    }

    private static void SetAnalysisButton(Button button, BriefAnalysis? analysis)
    {
        button.Visibility = VisibleWhen(analysis is not null);
        button.ToolTip = analysis?.CoverageLabel;
        System.Windows.Automation.AutomationProperties.SetName(button,
            analysis == null ? "" : $"Open sources · {analysis.CoverageLabel}");
        button.Content = analysis == null ? null : new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Inlines =
            {
                new System.Windows.Documents.Run(analysis.CoverageLabel + "   ") { FontWeight = FontWeights.Normal },
                new System.Windows.Documents.Run("Open sources ↗") { TextDecorations = TextDecorations.Underline }
            }
        };
    }

    private void ShowAssignmentAnalysis(Project? project)
    {
        AssignmentContext.Text = project is null ? "" :
            $"{project.Status}  ·  {project.RouteLabel}  ·  {project.Region}  ·  Received {project.ReceivedLabel}";
        if (project is { BriefSummaryPending: true })
            AssignmentContext.Text += savedSummaryJobs.ContainsKey(project.Id)
                ? "\nBrief analysis is running. You can assign the project now."
                : "\nAnalysis incomplete. Check the originals or retry from Brief & files.";
        SetAnalysisButton(AssignmentAnalysisButton, project?.Analysis);
    }
}
