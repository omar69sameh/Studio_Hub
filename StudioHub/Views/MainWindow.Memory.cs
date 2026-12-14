using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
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

        var versions = (project.BriefVersions ?? []).OrderByDescending(v => v.Version).ToArray();
        BriefHistoryList.ItemsSource = versions;
        BriefHistoryList.SelectedItem = selectVersionId.HasValue
            ? versions.FirstOrDefault(v => v.Id == selectVersionId.Value) ?? versions.FirstOrDefault()
            : versions.FirstOrDefault();

        BriefRevisedSummaryBox.Text = project.BriefSummary ?? project.Brief;
        MemoryItemsList.ItemsSource = (project.MemoryItems ?? []).OrderByDescending(i => i.UpdatedAt).ToArray();
    }

    private void BriefHistorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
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

        BriefDiffBox.Text = DemoStore.CompareBriefVersions(previous, current);
        ConfirmBriefVersionButton.IsEnabled = current.Status == BriefVersionStatus.Proposed;
    }

    private void ProposeBriefChange(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            return "";
        var proposed = store.ProposeBriefChange(
            project.Id,
            BriefChangeSummaryBox.Text,
            BriefRevisedSummaryBox.Text,
            BriefCitedSourceBox.Text,
            [],
            account,
            BriefAffectedOutputsBox.Text);
        BriefChangeSummaryBox.Text = "";
        BriefCitedSourceBox.Text = "";
        BriefAffectedOutputsBox.Text = "";
        ProposeBriefChangeExpander.IsExpanded = false;
        LoadAdminMemory(project, proposed.Id);
        return $"Drafted brief v{proposed.Version} (Proposed).";
    });

    private void ConfirmSelectedBriefVersion(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project || BriefHistoryList.SelectedItem is not BriefVersion version)
            return "";
        var confirmed = store.ConfirmBriefVersion(project.Id, version.Id, account);
        RefreshAssignmentProjects(project.Id);
        LoadAdminMemory(project, confirmed.Id);
        return $"Confirmed brief v{confirmed.Version} and notified assigned team.";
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
