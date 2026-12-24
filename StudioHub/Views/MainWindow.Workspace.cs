using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace StudioHub;

public partial class MainWindow
{
    private enum ProjectAction { None, ReviewFinal, ReviewCheckup, ReviewCreative, ReviewSchedule, AssignCreative, AssignDesign, OpenSummary }

    private void OpenNewProject(object sender, RoutedEventArgs e)
    {
        if (!account.Can(P.Intake)) return;
        IntakeNav.IsChecked = true;
        IntakeStep.IsChecked = true;
        PageScroll.ScrollToTop();
    }

    private void IntakeStepChanged(object sender, RoutedEventArgs e)
    {
        if (IntakePage is null || AssignmentPage is null)
            return;
        IntakePage.Visibility = VisibleWhen(sender == IntakeStep && account.Can(P.Intake));
        AssignmentPage.Visibility = VisibleWhen(sender == AssignmentStep && account.Can(P.Assign));
        PageScroll.ScrollToTop();
        RefreshAssignmentAnalysis(sender == AssignmentStep);
    }

    private void RefreshAssignmentAnalysis(bool active)
    {
        if (active)
        {
            LoadAdviserProject((AssignmentProject.SelectedItem as Project)?.Id);
            _ = PrefillDeadlineAsync();
        }
        else
            ClearAssignmentAnalysis();
    }

    private ProjectAction NextAction(Project project)
    {
        if (project.CompletedByAdmin) return ProjectAction.None;
        if (store.CanReviewSubmission(account, project, project.FinalSubmissions?.LastOrDefault()))
            return ProjectAction.ReviewFinal;
        if (account.Can(P.ReviewCheckups) && project.Checkups?.Any(checkup => checkup.Decision is null) == true)
            return ProjectAction.ReviewCheckup;
        if (DemoStore.CanReviewCreative(project, account) && project.EffectiveRoute == ProductionRoute.CreativeFirst && project.CreativeDirections?.LastOrDefault() is { Decision: null })
            return ProjectAction.ReviewCreative;
        if (account.Can(P.Assign) && project.Routing?.ScheduleReviewRequired == true)
            return ProjectAction.ReviewSchedule;
        if (account.Can(P.Assign) && project is { EffectiveRoute: ProductionRoute.CreativeFirst, Routing.LeadId: null, DeliveredOn: null })
            return ProjectAction.AssignCreative;
        if (account.Can(P.Assign) && project is { Lead: null, DesignReleased: true })
            return ProjectAction.AssignDesign;
        return account.Can(P.Brief) && project.BriefSummaryPending && !project.BriefIsShared ? ProjectAction.OpenSummary : ProjectAction.None;
    }

    private void UpdateProjectNextAction(Project? selected)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        ProjectNextActionPanel.Visibility = VisibleWhen(project is not null);
        if (project is null)
            return;

        var action = NextAction(project);
        SelectedProjectTitle.Text = project.Title;
        EditDeadlineButton.Visibility = VisibleWhen(action is not (ProjectAction.AssignCreative or ProjectAction.AssignDesign));
        ProjectNextStatus.Text = DescribeNextAction(project, action);
        ProjectNextActionButton.Content = action switch
        {
            ProjectAction.ReviewFinal => "_Review final files",
            ProjectAction.ReviewCheckup => "_Review checkpoint or revision",
            ProjectAction.ReviewCreative => "_Review creative handoff",
            ProjectAction.ReviewSchedule => "_Review schedule",
            ProjectAction.AssignCreative => "_Assign creative lead",
            ProjectAction.AssignDesign => "_Assign a designer",
            ProjectAction.OpenSummary => "Open brief _summary",
            _ => null
        };
        ProjectNextActionButton.Visibility = VisibleWhen(action != ProjectAction.None);
    }

    private string DescribeNextAction(Project project, ProjectAction action) =>
        action switch
        {
            _ when project.CompletedByAdmin => "Completed by admin without final approval.",
            ProjectAction.ReviewFinal => "Final files are ready for review.",
            ProjectAction.ReviewCheckup => "A checkpoint or client revision is ready for review.",
            ProjectAction.ReviewCreative => "Creative direction is ready for review.",
            ProjectAction.ReviewSchedule => "The production route changed. Review the schedule.",
            ProjectAction.AssignCreative => "This project needs a creative lead.",
            ProjectAction.AssignDesign => savedSummaryJobs.ContainsKey(project.Id)
                ? "Ready to assign. The brief summary is being prepared." : "This project needs a design lead.",
            ProjectAction.OpenSummary when savedSummaryJobs.ContainsKey(project.Id) => "Preparing the brief summary…",
            ProjectAction.OpenSummary => "The automatic summary is still pending. Open the brief summary to retry.",
            _ when project.EffectiveRoute == ProductionRoute.CreativeFirst && !project.DesignReleased =>
                $"Waiting for creative direction from {store.PersonName(project.Routing?.LeadId)}.",
            _ => $"{project.Status} · Lead {project.LeadLabel} · Deadline {project.DueLabel}"
        };

    private void OpenProjectNextAction(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is not Project selected)
            return;
        var project = store.Projects.First(item => item.Id == selected.Id);
        switch (NextAction(project))
        {
            case ProjectAction.ReviewFinal:
                if (!account.Can(P.ReviewFinal))
                {
                    ShowSubmission(project, project.FinalSubmissions![^1].Version);
                    break;
                }
                AdminVersionBox.SelectedIndex = 0;
                OpenAdminProjectTab(AdminFinalSection);
                break;
            case ProjectAction.ReviewCheckup:
                AdminCheckupBox.SelectedItem = AdminCheckupBox.Items.OfType<ProjectCheckup>().FirstOrDefault(item => item.Decision is null);
                OpenAdminProjectTab(AdminCheckupSection);
                break;
            case ProjectAction.ReviewCreative:
                CreativeNav.IsChecked = true;
                LoadCreativeWorkspace(project.Id);
                Dispatcher.BeginInvoke(new Action(() => CreativeVersionDetails.BringIntoView()));
                break;
            case ProjectAction.ReviewSchedule:
            case ProjectAction.AssignCreative:
                ShowAssignment(selected);
                OpenProjectSection(CreativeRoutingPanel);
                break;
            case ProjectAction.AssignDesign:
                ShowAssignment(selected);
                break;
            case ProjectAction.OpenSummary:
                OpenAdminProjectTab(ProjectSummaryPanel);
                break;
        }
    }

    private void OpenUploadMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void ProjectSectionExpanded(object sender, RoutedEventArgs e)
    {
        // Nested editors also raise Expanded. Only collapse siblings of the section itself.
        if (sender != e.OriginalSource || sender is not Expander { Parent: StackPanel group } section) return;
        foreach (var sibling in group.Children.OfType<Expander>())
            if (sibling != section) sibling.IsExpanded = false;
        if (section.IsVisible)
            Dispatcher.InvokeAsync(() => section.BringIntoView(new Rect(0, 0, section.ActualWidth, 44)));
    }

    private void OpenAdminProjectTab(Expander section)
    {
        if (section.Visibility != Visibility.Visible) return;
        for (var parent = LogicalTreeHelper.GetParent(section); parent != null; parent = LogicalTreeHelper.GetParent(parent))
            if (parent is TabItem group) group.IsSelected = true;
        section.IsExpanded = true;
        Dispatcher.InvokeAsync(() => section.BringIntoView(new Rect(0, 0, section.ActualWidth, 44)));
    }

    private void OpenProjectSection(Expander section)
    {
        section.IsExpanded = true;
        Dispatcher.BeginInvoke(new Action(() => section.BringIntoView()));
    }

    private void OpenDesignerFinal(object sender, RoutedEventArgs e) => DesignerFinalPanel.BringIntoView();

    private void OpenDesignerCheckup(object sender, RoutedEventArgs e) => DesignerCheckupPanel.BringIntoView();

    private void OpenCreativeDraft(object sender, RoutedEventArgs e)
    {
        AttachDesignerBriefButton.Focus();
        CreativeDraftEditor.BringIntoView();
    }

    private void OpenMyDayRow(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(MyDayGrid, e.OriginalSource as DependencyObject) is DataGridRow)
            OpenMyDayProject(sender, e);
    }

    private void OpenAccountingRow(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(AccountingGrid, e.OriginalSource as DependencyObject) is DataGridRow)
        {
            if (BillingTabs.IsVisible && !FeeBox.IsReadOnly) FeeBox.Focus();
            else FinanceRecordsButton.Focus();
            AccountingEditor.BringIntoView();
        }
    }
}
