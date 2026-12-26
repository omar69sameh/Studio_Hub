using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StudioHub;

public partial class MainWindow
{
    private static void PopulateDesignerChoices(ComboBox picker, Project? project, string? selected = null)
    {
        picker.ItemsSource = DemoStore.AssignedDesignNames(project).ToArray();
        picker.SelectedItem = selected ?? project?.Lead;
    }

    private void ShowProjectPeople(ContentControl host, Project project)
    {
        static string Initial(string name) => string.IsNullOrWhiteSpace(name) ? "–" :
            System.Globalization.StringInfo.GetNextTextElement(name.Trim()).ToUpperInvariant();
        var designer = project.LeadLabel;
        var creative = project.Routing?.LeadId;
        var other = creative == null ? store.ReviewerName(project) : store.PersonName(creative);
        host.Content = new { Designer = designer, Initial = Initial(designer), Other = other,
            OtherInitial = Initial(other), Role = creative == null ? "Final reviewer" : "Creative lead" };
    }

    private void JumpDetail(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FrameworkElement section }) return;
        if (section is Expander expander) expander.IsExpanded = true;
        Dispatcher.BeginInvoke(new Action(() => section.BringIntoView()));
    }

    private void LeaderRequestClick(object sender, RoutedEventArgs e)
    {
        if (DesignerGrid.SelectedItem is DesignerRow row && CanRequestFor(row.Project))
            RequestCheckpoint(row.Project);
    }

    private void RecordProjectPayment(object sender, RoutedEventArgs e)
    {
        if (!account.Can(P.Finance) || !account.Can(P.Payments) || AccountingGrid.SelectedItem is not Project project) return;
        EditTransaction(this, project);
        if (store.Projects.FirstOrDefault(p => p.Id == project.Id)?.Finance != project.Finance)
            LoadAccountingProjects(project.Id);
    }

    private void DeleteProject(object sender, RoutedEventArgs e)
    {
        if (!store.CanDeleteProjects || ProjectsGrid.SelectedItem is not Project project) return;
        if (MessageBox.Show(this, $"Delete {project.Title} ({project.Id})?\n\n" +
            "This removes the project from assignments, the agenda, reports and financial totals. " +
            "Files and history are kept. Restore it from Projects → Deleted projects.",
            "Delete project", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            ChangeProjectVisibility(project, deleted: true);
    }

    private void ShowDeletedProjects(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = DeletedProjectsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var project in store.DeletedProjects())
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"Restore {project.Title} · {project.Id}" } };
            System.Windows.Automation.AutomationProperties.SetAutomationId(item, "Restore-" + project.Id);
            item.Click += (_, _) => ChangeProjectVisibility(project, deleted: false);
            menu.Items.Add(item);
        }
        menu.IsOpen = menu.HasItems;
    }

    private void ChangeProjectVisibility(Project project, bool deleted) => TryAction(() =>
    {
        store.SetProjectDeleted(project.Id, deleted);
        if (deleted && savedSummaryJobs.Remove(project.Id, out var job)) job.Cancellation.Cancel();
        SetProjectFocus(false);
        RefreshAssignmentProjects(deleted ? null : project.Id);
        if (account.CanViewFinance) RefreshAccountingMonths();
        if (account.Can(P.Work)) LoadDesignerProjects();
        if (account.Can(P.Notifications)) LoadNotifications();
        if (!deleted) ResumeSavedBriefSummaries();
        return $"{project.Title} {(deleted ? "deleted" : "restored")}.";
    });

    private void SetProjectFocus(bool focused)
    {
        var today = DemoStore.CairoToday();
        if (!focused && account.Can(P.Projects) && ProjectSearch.Text.Trim().Length == 0 &&
            matches.Any(p => !p.InDefaultProjectView(today)))
            ApplyCatalog((ProjectsGrid.SelectedItem as Project)?.Id, false);
        var list = ListMode.IsChecked == true;
        ProjectListHeader.Visibility = BrowserTools.Visibility = VisibleWhen(!focused);
        ProjectsGrid.Visibility = VisibleWhen(!focused && list);
        ExtraColumns.Visibility = VisibleWhen(list);
        GalleryCards.Visibility = VisibleWhen(!list);
        AdminProjectWorkspace.Visibility = VisibleWhen(focused && ProjectsGrid.SelectedItem != null);
        DrawGallery();
        BackToProjects.Visibility = VisibleWhen(focused);
        ProjectLinks.Visibility = VisibleWhen(!focused);
        PageTitle.Visibility = VisibleWhen(!focused);
        PageDescription.Visibility = VisibleWhen(!focused && list);
        PageHeading.Margin = focused ? new Thickness(0, 0, 8, 4) : new Thickness(0, 0, 8, 14);
        PageScroll.ScrollToTop();
    }

    private void OpenClickedProject(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(ProjectsGrid, source) is not DataGridRow { Item: Project project })
            return;

        e.Handled = true;
        ProjectsGrid.SelectedItem = project;
        ProjectDetailsSection.IsSelected = true;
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
            !account.Can(P.ReviewFinal) || !store.CanReviewSubmission(account, project, version))
            return;
        if (MessageBox.Show(this, $"Approve version {version.Version} of {project.Title} and record delivery?",
            "Approve final files", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            SaveReviewDecision(ReviewDecision.Approved);
    }

    private void ShowOverviewBrief(Project project)
    {
        OverviewBrief.Text = !string.IsNullOrWhiteSpace(project.BriefSummary) ? project.BriefSummary
            : string.IsNullOrWhiteSpace(project.Brief) ? "See the original files for the brief." : project.Brief;
        OriginalText.Text = !string.IsNullOrWhiteSpace(project.BriefSummary) && project.BriefSummary != project.Brief
            ? $"{project.BriefSummary}\n\n{project.Brief}".Trim() : project.Brief;
    }

    private void LoadOverview(Project? project)
    {
        if (project == null) return;
        ProjectMeta.Text = $"{project.ClientLabel}   ·   {project.Region}   ·   {project.Id}";
        var latest = project.FinalSubmissions?.LastOrDefault();
        PaintCover(ProjectCover, project, 1440);
        ShowProgress(project);
        LatestSubmission.Visibility = VisibleWhen(latest != null);
        LatestSubmission.Text = latest == null ? "" :
            $"{latest.Designer} · {Project.FormatDate(latest.SubmittedOn)} · {latest.Files.Length} {(latest.Files.Length == 1 ? "file" : "files")}";
        // With no submission, Open brief already takes the user to the source files.
        OverviewFiles.Visibility = VisibleWhen(latest != null && NextAction(project) != ProjectAction.ReviewFinal);
        OverviewStatus.Text = project.AgendaStage != null ? project.Status : project.FinalSubmissions?.LastOrDefault() is { } final
            ? $"Version {final.Version}   ·   {final.Status}" : project.Status;
        ShowOverviewBrief(project);
        var contract = project.ContractId is Guid id ? store.Contracts.FirstOrDefault(item => item.Id == id) : null;
        var contractLabel = contract is null ? "" : contract.Archived ? $"\nContract    {contract.Name} (archived)" : $"\nContract    {contract.Name}";
        OverviewDeadline.Text = project.Due.HasValue ? $"Due {project.DueLabel}" : "No deadline";
        DetailCheckpoint.Visibility = VisibleWhen(CanRequestFor(project));
        ShowProjectPeople(AdminPeople, project);
        LatestSubmission.Text = latest == null ? "" : $"v{latest.Version} · {LatestSubmission.Text} · Reviewer: {store.ReviewerName(project)}";
        OverviewBriefTitle.Text = project.CurrentBriefTitle;
        ProposalButton.Visibility = VisibleWhen(account.Role == DemoRole.Admin && account.Can(P.Assign) &&
            (project.DeliveredOn != null || project.Approval != null || project.Due != null && project.AgendaStage != DemoStore.HoldLane) &&
            project.Finance?.Invoices.Any(i => i.Void == null) != true);
        ProposalButton.Content = project.Approval is { } approval
            ? $"Approved fee · {approval.Currency} {approval.Fee:N2}" : "Confirm approved fee…";
        OverviewDetails.Text = contractLabel.Trim();
        OverviewDetails.Visibility = VisibleWhen(contract != null);
        OverviewFeedback.Text = latest?.ReviewComment ?? "";
        FeedbackStrip.Visibility = VisibleWhen(!string.IsNullOrWhiteSpace(OverviewFeedback.Text));
        RecentUpdate.Text = project.Updates?.LastOrDefault()?.Title ?? "";
        RecentUpdate.Visibility = VisibleWhen(RecentUpdate.Text.Length > 0);
        CurrentSource.Text = CurrentSourceLabel(project);
        OriginalFiles.ItemsSource = project.Attachments;
        OriginalFiles.SelectedIndex = CurrentSourceIndex(project);
        OriginalFiles.Visibility = SaveOriginalButton.Visibility = VisibleWhen(project.Attachments.Length > 0);
        if (project.Attachments.Length == 0 && string.IsNullOrWhiteSpace(OriginalText.Text))
            OriginalText.Text = "No original files attached.";
    }

    private void ViewProjectFiles(object sender, RoutedEventArgs e) =>
        OpenAdminProjectTab(AdminVersionBox.Items.Count > 0 ? AdminFinalSection : OriginalBriefTab);

    private void ViewProjectBrief(object sender, RoutedEventArgs e) =>
        OpenAdminProjectTab(ProjectsGrid.SelectedItem is Project p && p.Attachments.Length == 0 && !string.IsNullOrWhiteSpace(p.BriefSummary)
            ? ProjectSummaryPanel : OriginalBriefTab);

    private void SaveOriginalFile(object sender, RoutedEventArgs e)
    {
        if (OriginalFiles.SelectedItem is BriefAttachment file)
            SaveAttachment(file, "Save a copy of the original file");
    }
}
