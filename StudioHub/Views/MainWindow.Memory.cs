using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private readonly ObservableCollection<BriefAttachment> revisedFiles = [];
    private string? revisionProject;
    private string revisionBase = "", generatedSummary = "";

    private static string CurrentSourceLabel(Project project)
    {
        var version = project.LatestConfirmedBriefVersion;
        if (version is not { Version: > 1 }) return project.CurrentBriefTitle;
        var source = string.IsNullOrWhiteSpace(version.CitedSource) ? "" : $" · {version.CitedSource}";
        var included = project.BriefSummary?.StartsWith(version.ChangeSummary, StringComparison.Ordinal) == true;
        return $"{project.CurrentBriefTitle}{source}" + (included ? "" : $"\n{version.ChangeSummary}");
    }

    private static int CurrentSourceIndex(Project project)
    {
        var version = project.LatestConfirmedBriefVersion;
        int index = Array.FindIndex(project.Attachments, f => f.Name == version?.CitedSource);
        if (index >= 0 || project.Attachments.Length == 0) return index;
        return version is { Version: > 1 } ? project.Attachments.Length - 1 : 0;
    }

    private void RevisedFileChanged(object sender, SelectionChangedEventArgs e) =>
        ShowTextExcerpt(RevisionNames.SelectedItem as BriefAttachment, RevisionExcerpt);

    private void CurrentFileChanged(object sender, SelectionChangedEventArgs e) =>
        ShowTextExcerpt(OriginalFiles.SelectedItem as BriefAttachment, CurrentExcerpt);

    private void UpdateRevisionSummary(object sender, TextChangedEventArgs e)
    {
        if (BriefRevisedSummaryBox == null || BriefRevisedSummaryBox.Text != generatedSummary) return;
        var change = BriefChangeSummaryBox.Text.Trim();
        generatedSummary = change.Length == 0 ? revisionBase : revisionBase.Length == 0 ? change :
            $"{change}\r\n\r\nEarlier instructions (unless changed above)\r\n{revisionBase}";
        BriefRevisedSummaryBox.Text = generatedSummary;
        generatedSummary = BriefRevisedSummaryBox.Text;
    }

    private void AttachRevision(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var picker = new OpenFileDialog { Title = "Choose revised files", Multiselect = true };
        if (picker.ShowDialog(this) != true) return "";
        var incoming = new ObservableCollection<BriefAttachment>();
        AttachFiles(incoming, picker.FileNames);
        revisedFiles.Clear();
        foreach (var file in incoming) revisedFiles.Add(file);
        RevisionNames.ItemsSource = revisedFiles;
        RevisionNames.SelectedIndex = 0;
        RevisionRow.Visibility = VisibleWhen(revisedFiles.Count > 0);
        var sameName = revisedFiles.Select(f => ReplaceSource.Items.IndexOf(f.Name)).FirstOrDefault(i => i > 0);
        if (sameName > 0) ReplaceSource.SelectedIndex = sameName;
        return "";
    });

    private void ClearRevision(object sender, RoutedEventArgs e)
    {
        revisedFiles.Clear();
        RevisionRow.Visibility = Visibility.Collapsed;
        ReplaceSource.SelectedIndex = 0;
    }

    private void OpenRevision(object sender, RoutedEventArgs e)
    {
        OpenAdminProjectTab(BriefHistoryPanel);
        ProposeBriefChangeExpander.IsExpanded = true;
        Dispatcher.InvokeAsync(() => ProposeBriefChangeExpander.BringIntoView());
    }

    private void ShowArchivedAnalysis(object sender, RoutedEventArgs e)
    {
        if (BriefHistoryList.SelectedItem is BriefVersion { ArchivedAnalysis: { } analysis } version)
            new BriefAnalysisWindow(analysis, version.SourceText ?? version.Summary, version.Attachments ?? [], null)
                { Owner = this }.ShowDialog();
    }

    private void SaveHistoryFile(object sender, RoutedEventArgs e)
    {
        if (VersionFiles.SelectedItem is BriefAttachment file) SaveAttachment(file, "Save version file");
    }

    private void LoadAdminMemory(Project? selected, Guid? selectVersionId = null)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        if (MemoryKindBox.ItemsSource is null)
        {
            MemoryKindBox.ItemsSource = Enum.GetValues<MemoryItemKind>();
            MemoryKindBox.SelectedItem = MemoryItemKind.ClientInstruction;
        }
        if (MemoryStateBox.ItemsSource is null)
        {
            MemoryStateBox.ItemsSource = Enum.GetValues<MemoryItemState>();
            MemoryStateBox.SelectedItem = MemoryItemState.Confirmed;
        }

        if (revisionProject != project?.Id)
        {
            revisionProject = project?.Id;
            ClearRevision(this, new RoutedEventArgs());
            BriefChangeSummaryBox.Clear();
            BriefCitedSourceBox.Clear();
            BriefAffectedOutputsBox.Clear();
        }
        if (project is null)
        {
            ScopeChangeReviewBanner.Visibility = Visibility.Collapsed;
            BriefHistoryList.ItemsSource = null;
            BriefDiffBox.Text = "";
            ConfirmBriefVersionButton.IsEnabled = false;
            MemoryItemsList.ItemsSource = null;
            return;
        }

        ScopeChangeReviewBanner.Visibility = VisibleWhen(project.ReviewFlaggedForScopeChange);
        ScopeChangeReviewBanner.Text = project.ReviewFlaggedForScopeChange
            ? $"Flagged for review: {project.ScopeChangeReviewReason ?? "Scope changed after prior final approval."}"
            : "";

        var previousChoice = ReplaceSource.SelectedItem;
        ReplaceSource.ItemsSource = new[] { "Add alongside current files" }.Concat(project.Attachments.Select(f => f.Name)).ToArray();
        ReplaceSource.SelectedIndex = previousChoice == null ? 0 : Math.Max(0, ReplaceSource.Items.IndexOf(previousChoice));
        CurrentVersionLabel.Text = project.CurrentBriefTitle;
        var versions = (project.BriefVersions ?? []).OrderByDescending(v => v.Version).ToArray();
        BriefHistoryList.ItemsSource = versions;
        BriefHistoryList.SelectedItem = selectVersionId.HasValue
            ? versions.FirstOrDefault(v => v.Id == selectVersionId.Value) ?? versions.FirstOrDefault()
            : versions.FirstOrDefault();

        if (string.IsNullOrWhiteSpace(BriefChangeSummaryBox.Text))
        {
            BriefRevisedSummaryBox.Text = string.IsNullOrWhiteSpace(project.BriefSummary) ? project.Brief : project.BriefSummary;
            revisionBase = generatedSummary = BriefRevisedSummaryBox.Text;
        }
        MemoryItemsList.ItemsSource = (project.MemoryItems ?? []).OrderByDescending(i => i.UpdatedAt).ToArray();
    }

    private void BriefHistorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ArchivedAnalysisButton.Visibility = VersionFileRow.Visibility = Visibility.Collapsed;
        if (ProjectsGrid.SelectedItem is not Project selected || BriefHistoryList.SelectedItem is not BriefVersion current)
        {
            BriefDiffBox.Text = "";
            ConfirmBriefVersionButton.IsEnabled = false;
            return;
        }

        var project = store.Projects.FirstOrDefault(item => item.Id == selected.Id);
        var previous = project?.BriefVersions?
            .Where(v => v.Version < current.Version)
            .OrderByDescending(v => v.Version)
            .FirstOrDefault();

        VersionFiles.ItemsSource = current.Attachments;
        VersionFiles.SelectedIndex = 0;
        VersionFileRow.Visibility = VisibleWhen(current.Attachments?.Length > 0);
        BriefDiffBox.Text = DemoStore.CompareBriefVersions(previous, current);
        ArchivedAnalysisButton.Visibility = VisibleWhen(current.ArchivedAnalysis != null);
        if (!string.IsNullOrWhiteSpace(current.SourceText) && current.SourceText != current.Summary)
            BriefDiffBox.Text += $"\n\nOriginal text\n{current.SourceText}";
        ConfirmBriefVersionButton.IsEnabled = current.Status == BriefVersionStatus.Proposed;
    }

    private void ProposeBriefChange(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            return "";
        var change = BriefChangeSummaryBox.Text.Trim();
        if (change.Length == 0 && revisedFiles.Count > 0)
            change = $"Updated {string.Join(", ", revisedFiles.Select(f => f.Name))}";
        var proposed = store.ProposeBriefChange(
            project.Id,
            change,
            string.IsNullOrWhiteSpace(BriefRevisedSummaryBox.Text) ? change : BriefRevisedSummaryBox.Text,
            BriefCitedSourceBox.Text,
            revisedFiles,
            account,
            BriefAffectedOutputsBox.Text, replacesFile: ReplaceSource.SelectedIndex > 0 ? ReplaceSource.SelectedItem as string : null);
        ClearRevision(sender, e);
        BriefChangeSummaryBox.Text = "";
        BriefCitedSourceBox.Text = "";
        BriefAffectedOutputsBox.Text = "";
        ProposeBriefChangeExpander.IsExpanded = false;
        LoadAdminMemory(project, proposed.Id);
        Dispatcher.InvokeAsync(() => ConfirmBriefVersionButton.BringIntoView());
        return $"Drafted brief v{proposed.Version} (Proposed).";
    });

    private void ConfirmSelectedBriefVersion(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project || BriefHistoryList.SelectedItem is not BriefVersion version)
            return "";
        var confirmed = store.ConfirmBriefVersion(project.Id, version.Id, account);
        projectSummaryDrafts.Remove(project.Id);
        currentProjectSummary = null;
        RefreshAssignmentProjects(project.Id);
        LoadAdminMemory(project, confirmed.Id);
        return $"Confirmed brief v{confirmed.Version}. Current files and summary updated.";
    });

    private void AddProjectMemoryItem(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            return "";
        var kind = MemoryKindBox.SelectedItem is MemoryItemKind k ? k : MemoryItemKind.ClientInstruction;
        var state = MemoryStateBox.SelectedItem is MemoryItemState s ? s : MemoryItemState.Confirmed;
        store.AddMemoryItem(project.Id, MemoryTopicBox.Text, MemoryStatementBox.Text, state, kind, null, null, account);
        MemoryTopicBox.Text = "";
        MemoryStatementBox.Text = "";
        LoadAdminMemory(project);
        return "Project memory item saved.";
    });
}
