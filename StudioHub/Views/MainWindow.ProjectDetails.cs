using System.Windows;

namespace StudioHub;

public partial class MainWindow
{
    private void SetProjectFocus(bool focused)
    {
        ProjectListHeader.Visibility = ProjectsGrid.Visibility = FocusButton.Visibility = VisibleWhen(!focused);
        BackToProjects.Visibility = VisibleWhen(focused);
        PageTitle.Visibility = PageDescription.Visibility = VisibleWhen(!focused);
        PageScroll.ScrollToTop();
    }

    private void FocusProject(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is Project)
            SetProjectFocus(true);
    }

    private void BackToList(object sender, RoutedEventArgs e) => SetProjectFocus(false);

    private void WriteReviewComments(object sender, RoutedEventArgs e)
    {
        OpenAdminProjectTab(AdminFinalSection);
        Dispatcher.BeginInvoke(new Action(() => AdminCommentsBox.Focus()));
    }

    private void ConfirmOverviewApproval(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is not Project project ||
            AdminVersionBox.SelectedItem is not FinalSubmission { Decision: null } version ||
            version.Version != project.FinalSubmissions?.LastOrDefault()?.Version)
            return;
        if (MessageBox.Show(this, $"Approve version {version.Version} of {project.Title} and record delivery?",
            "Approve final files", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            SaveReviewDecision(ReviewDecision.Approved);
    }

    private void LoadOverview(Project? project)
    {
        if (project == null) return;
        ProjectMeta.Text = $"{project.ClientLabel}   ·   {project.Id}";
        var latest = project.FinalSubmissions?.LastOrDefault();
        LatestSubmission.Visibility = VisibleWhen(latest != null);
        LatestSubmission.Text = latest == null ? "" :
            $"{latest.Designer} · {Project.FormatDate(latest.SubmittedOn)} · {latest.Files.Length} {(latest.Files.Length == 1 ? "file" : "files")}";
        OverviewFiles.Visibility = VisibleWhen(NextAction(project) != ProjectAction.ReviewFinal &&
            (latest != null || project.Attachments.Length > 0));
        OverviewStatus.Text = project.FinalSubmissions?.LastOrDefault() is { } final
            ? $"Version {final.Version}   ·   {final.Status}" : project.Status;
        OverviewBrief.Text = !string.IsNullOrWhiteSpace(project.BriefSummary) ? project.BriefSummary
            : string.IsNullOrWhiteSpace(project.Brief) ? "See the original files for the brief." : project.Brief;
        var contract = project.ContractId is Guid id ? store.Contracts.FirstOrDefault(item => item.Id == id) : null;
        var contractLabel = contract is null ? "" : contract.Archived ? $"\nContract    {contract.Name} (archived)" : $"\nContract    {contract.Name}";
        OverviewDetails.Text = $"Lead designer    {project.LeadLabel}\nDeadline    {project.DueLabel}\nClient    {project.ClientLabel}\nRegion    {project.Region}{contractLabel}";
        OriginalText.Text = project.Brief;
        OriginalFiles.ItemsSource = project.Attachments;
        OriginalFiles.SelectedIndex = project.Attachments.Length > 0 ? 0 : -1;
        OriginalFiles.Visibility = SaveOriginalButton.Visibility = VisibleWhen(project.Attachments.Length > 0);
        if (project.Attachments.Length == 0 && string.IsNullOrWhiteSpace(project.Brief))
            OriginalText.Text = "No original files attached.";
    }

    private void ViewProjectFiles(object sender, RoutedEventArgs e) =>
        OpenAdminProjectTab(AdminVersionBox.Items.Count > 0 ? AdminFinalSection : OriginalBriefTab);

    private void ViewProjectBrief(object sender, RoutedEventArgs e) =>
        OpenAdminProjectTab(ProjectsGrid.SelectedItem is Project p && !string.IsNullOrWhiteSpace(p.BriefSummary)
            ? ProjectSummaryPanel : OriginalBriefTab);

    private void SaveOriginalFile(object sender, RoutedEventArgs e)
    {
        if (OriginalFiles.SelectedItem is BriefAttachment file)
            SaveAttachment(file, "Save a copy of the original file");
    }
}
