using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private sealed record RouteChoice(ProductionRoute Route, string Label);

    private static readonly RouteChoice[] RouteChoices =
    [
        new(ProductionRoute.Undecided, "Undecided"), new(ProductionRoute.CreativeFirst, "Creative first"),
        new(ProductionRoute.DirectToDesigner, "Direct to designer")
    ];

    private sealed class DirectionDraft
    {
        public string Direction { get; set; } = "";
        public string DesignerBrief { get; set; } = "";
        public string? BriefPath { get; set; }
        public ObservableCollection<CheckupSource> Sources { get; } = [];
    }

    private readonly Dictionary<string, DirectionDraft> creativeDrafts = [];

    private void LoadRoutingControls(Project? project)
    {
        CreativeRoutingPanel.IsEnabled = project is not null;
        var routing = project?.Routing;
        ProductionRouteBox.SelectedItem = RouteChoices.Single(choice => choice.Route == (project?.EffectiveRoute ?? ProductionRoute.Undecided));
        var leads = store.RoutingChoices(TeamRole.Creative, routing?.LeadId is string lead ? [lead] : []);
        CreativeLeadBox.ItemsSource = leads;
        CreativeLeadBox.SelectedItem = leads.FirstOrDefault(person => person.Id == routing?.LeadId);
        SetRoutingChoices(CreativeContributorsBox, TeamRole.Creative, routing?.ContributorIds ?? []);
        SetRoutingChoices(CreativeReviewersBox, TeamRole.Reviewer, routing?.ReviewerIds ?? []);
        CreativeDueBox.Date = routing?.Due;
        var messages = new List<string>();
        if (project is { DesignReleased: false })
            messages.Add("Design assignments are held until a creative version is approved.");
        if (routing?.ScheduleReviewRequired == true)
            messages.Add("Route changed. Review the design deadline and scheduled check-ups.");
        CreativeRouteStatus.Text = string.Join(" ", messages);
        ConfirmCreativeScheduleButton.Visibility = VisibleWhen(routing?.ScheduleReviewRequired == true);
    }

    private void SetRoutingChoices(ListBox list, TeamRole role, string[] selected)
    {
        var choices = store.RoutingChoices(role, selected);
        list.ItemsSource = choices;
        foreach (var person in choices.Where(person => selected.Contains(person.Id)))
            list.SelectedItems.Add(person);
    }

    private void ProductionRouteChanged(object sender, SelectionChangedEventArgs e) =>
        CreativeRoutingFields.Visibility = VisibleWhen(ProductionRouteBox.SelectedItem is RouteChoice { Route: ProductionRoute.CreativeFirst });

    private void ClearCreativeDeadline(object sender, RoutedEventArgs e) => CreativeDueBox.Date = null;

    private void SaveCreativeRoute(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = AssignmentProject.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var choice = ProductionRouteBox.SelectedItem as RouteChoice ?? throw new ArgumentException("Choose a production route.");
        var designLead = LeadBox.SelectedValue as string;
        var designTeam = ContributorBox.SelectedItems.OfType<DemoPerson>().Select(person => person.Id).ToArray();
        var designDeadline = DeadlineBox.Date;
        var suggestedDesignDate = unconfirmedDeadline;
        store.SaveCreativeRouting(project.Id, choice.Route, (CreativeLeadBox.SelectedItem as DemoPerson)?.Id,
            CreativeContributorsBox.SelectedItems.OfType<DemoPerson>().Select(person => person.Id),
            CreativeDueBox.Date, CreativeReviewersBox.SelectedItems.OfType<DemoPerson>().Select(person => person.Id), account,
            choice.Route == ProductionRoute.Undecided ? null : currentAdvice?.Id, AdviserNoteBox.Text);
        AdviserNoteBox.Clear();
        RefreshAssignmentProjects(project.Id);
        LeadBox.SelectedValue = designLead;
        SetContributorChoices(designTeam);
        if (designDeadline is not null)
            SetAssignmentDeadline(suggestedDesignDate is null ? designDeadline : null, suggestedDesignDate);
        LoadNotifications();
        return "Production routing saved.";
    });

    private void ConfirmCreativeSchedule(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var project = AssignmentProject.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        store.ConfirmCreativeSchedule(project.Id, account);
        RefreshAssignmentProjects(project.Id);
        return "Schedule review recorded.";
    });

    private void LoadCreativeWorkspace(string? projectId = null, int? version = null)
    {
        projectId ??= (CreativeProjectBox.SelectedItem as Project)?.Id;
        var projects = store.Projects.Where(project => DemoStore.CanOpenCreative(project, account))
            .OrderBy(project => !CreativeNeedsAttention(project))
            .ThenBy(project => project.Routing?.Due ?? DateOnly.MaxValue)
            .ToArray();
        CreativeProjectBox.ItemsSource = projects;
        CreativeProjectBox.SelectedItem = projects.FirstOrDefault(project => project.Id == projectId) ?? projects.FirstOrDefault();
        CreativeWorkspace.Visibility = VisibleWhen(projects.Length > 0);
        CreativeEmpty.Visibility = VisibleWhen(projects.Length == 0);
        if (version is int number)
            CreativeVersionBox.SelectedItem = CreativeVersionBox.Items.OfType<CreativeDirection>().FirstOrDefault(item => item.Version == number);
    }

    private bool CreativeNeedsAttention(Project project)
    {
        if (project.EffectiveRoute != ProductionRoute.CreativeFirst)
            return false;
        var latest = project.CreativeDirections?.LastOrDefault();
        return account.Role == DemoRole.Creative
            ? latest is null or { Decision: ReviewDecision.ChangesRequested }
            : latest is { Decision: null };
    }

    private void CreativeProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        var project = CreativeProjectBox.SelectedItem as Project;
        if (CreativeChat)
            SelectDesignerBriefChat(project);
        ShowProjectUpdates(CreativeUpdatesPanel, CreativeUpdateFeed, project);
        var routing = project?.Routing;
        CreativeProjectMeta.Text = project is null ? "" :
            $"{project.RouteLabel}  ·  Creative lead: {store.PersonName(routing?.LeadId)}  ·  Creative due: {Project.FormatDate(routing?.Due)}  ·  Design due: {project.DueLabel}";
        CreativeOriginalBrief.Text = project?.Brief is { Length: > 0 } brief ? brief : "Read the attached brief and references.";
        CreativeConfirmedSummary.Text = project?.BriefSummary is { Length: > 0 } summary ? $"Saved brief summary\n{summary}" : "";
        SetAnalysisButton(CreativeAnalysisButton, project?.Analysis);
        CreativeOriginalsBox.ItemsSource = project?.Attachments;
        CreativeOriginalsBox.SelectedIndex = project?.Attachments.Length is > 0 ? 0 : -1;
        var versions = project?.CreativeDirections?.Reverse().ToArray() ?? [];
        CreativeVersionDetails.Visibility = VisibleWhen(versions.Length > 0);
        CreativeNoVersions.Visibility = VisibleWhen(versions.Length == 0);
        CreativeVersionBox.ItemsSource = versions;
        CreativeVersionBox.SelectedIndex = versions.Length > 0 ? 0 : -1;
        bool canDraft = account.Role == DemoRole.Creative && project?.EffectiveRoute == ProductionRoute.CreativeFirst
            && DemoStore.IsOnCreativeTeam(project, account.PersonId);
        CreativeDraftEditor.Visibility = VisibleWhen(canDraft);
        DirectionDraft? draft = null;
        if (canDraft && project is not null && !creativeDrafts.TryGetValue(project.Id, out draft))
        {
            draft = new DirectionDraft();
            creativeDrafts.Add(project.Id, draft);
        }
        CreativeDraftEditor.DataContext = draft;
        CreativeDraftSources.ItemsSource = draft?.Sources;
        ShowCreativeBriefFile(draft);
        CreativeHistory.Text = CreativeHistoryText(project);
    }

    private string CreativeHistoryText(Project? project)
    {
        if (project is null)
            return "";
        var creativeEvents = (project.RoutingHistory ?? []).Select(item => (
            item.At, Text: $"{DemoStore.InCairo(item.At):dd MMM yyyy} · {store.PersonName(item.ActorId)} set the route to " +
            $"{RouteChoices.Single(choice => choice.Route == item.To.Route).Label}. Creative lead: {store.PersonName(item.To.LeadId)}. " +
            $"Contributors: {FormatPeople(item.To.ContributorIds)}. Creative due: {Project.FormatDate(item.To.Due)}."));
        var designEvents = (project.DesignAssignmentHistory ?? []).Select(item => (
            item.At, Text: $"{DemoStore.InCairo(item.At):dd MMM yyyy} · {store.PersonName(item.ActorId)} assigned design. " +
            $"Lead: {store.PersonName(item.LeadId)}. Contributors: {FormatPeople(item.ContributorIds)}. Design due: {Project.FormatDate(item.Due)}."));
        var history = creativeEvents.Concat(designEvents).OrderByDescending(item => item.At).Select(item => item.Text).ToArray();
        return history.Length == 0 ? "No routing or assignment changes recorded." : string.Join(Environment.NewLine, history);
    }

    private string FormatPeople(string[] people) =>
        people.Length == 0 ? "—" : string.Join(", ", people.Select(store.PersonName));

    private void CreativeVersionChanged(object sender, SelectionChangedEventArgs e)
    {
        var project = CreativeProjectBox.SelectedItem as Project;
        var version = CreativeVersionBox.SelectedItem as CreativeDirection;
        CreativeVersionMeta.Text = version is null ? "" : $"Submitted by {store.PersonName(version.AuthorId)}"
            + (version.ReviewedOn is null ? "" : $"  ·  Reviewed {Project.FormatDate(version.ReviewedOn)} by {store.PersonName(version.ReviewerId)}");
        CreativeVersionDirection.Text = version is null ? "" : $"Direction\n{version.Direction}";
        CreativeVersionDesignerBrief.Text = version is null ? "" : FormatCreativeBrief(version);
        SaveReviewedBriefFileButton.Visibility = VisibleWhen(version?.DesignerBriefFile is not null);
        CreativeVersionFeedback.Text = version?.Comments is { Length: > 0 } comments ? $"Review comments\n{comments}" : "";
        CreativeReviewCommentsBox.Clear();
        CreativeDecisionActions.Visibility = VisibleWhen(project is not null && project.EffectiveRoute == ProductionRoute.CreativeFirst
            && DemoStore.CanReviewCreative(project, account) && version is { Decision: null } && version == project.CreativeDirections?.LastOrDefault());
    }

    private void AddCreativeFiles(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Select direction files", Multiselect = true };
        if (picker.ShowDialog(this) == true)
            AddCreativeSources(picker.FileNames.Select(path => new CheckupSource(path, IsFolder: false)));
    }

    private void AttachCreativeDesignerBrief(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Upload designer brief",
            Filter = "PDF or PowerPoint|*.pdf;*.ppt;*.pptx", CheckFileExists = true };
        if (picker.ShowDialog(this) == true)
            TryAction(() =>
            {
                SetCreativeBriefFile(picker.FileName);
                return "";
            });
    }

    private void SetCreativeBriefFile(string path)
    {
        if (CreativeDraftEditor.DataContext is not DirectionDraft draft)
            return;
        if (!DemoStore.IsDesignerBriefFile(path) || !File.Exists(path))
            throw new ArgumentException("Choose a PDF, PPT, or PPTX file.");
        draft.BriefPath = path;
        ShowCreativeBriefFile(draft);
    }

    private void RemoveCreativeDesignerBrief(object sender, RoutedEventArgs e)
    {
        if (CreativeDraftEditor.DataContext is DirectionDraft draft)
        {
            draft.BriefPath = null;
            ShowCreativeBriefFile(draft);
        }
    }

    private void ShowCreativeBriefFile(DirectionDraft? draft)
    {
        var path = draft?.BriefPath;
        CreativeBriefFileLabel.Text = path is not null ? Path.GetFileName(path) : "PDF, PPT, or PPTX";
        RemoveDesignerBriefButton.Visibility = VisibleWhen(path is not null);
    }

    private void AddCreativeFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Select a direction folder" };
        if (picker.ShowDialog(this) == true)
            AddCreativeSources([new CheckupSource(picker.FolderName, IsFolder: true)]);
    }

    private void AddCreativeSources(IEnumerable<CheckupSource> sources)
    {
        if (CreativeDraftEditor.DataContext is not DirectionDraft draft)
            return;
        foreach (var source in sources.Where(source => !draft.Sources.Any(file => string.Equals(file.Path, source.Path, StringComparison.OrdinalIgnoreCase))))
            draft.Sources.Add(source);
    }

    private void RemoveCreativeFile(object sender, RoutedEventArgs e)
    {
        if (CreativeDraftEditor.DataContext is DirectionDraft draft && CreativeDraftSources.SelectedItem is CheckupSource source)
            draft.Sources.Remove(source);
    }

    private async void SubmitCreativeDirection(object sender, RoutedEventArgs e)
    {
        if (CreativeProjectBox.SelectedItem is not Project project || CreativeDraftEditor.DataContext is not DirectionDraft draft)
            return;
        string direction = CreativeDirectionBox.Text;
        string brief = CreativeDesignerBriefBox.Text;
        string? briefPath = draft.BriefPath;
        var sources = draft.Sources.ToArray();
        await RunPackageOperation("Packaging creative direction…", () =>
            store.SubmitCreativeDirection(project.Id, account, direction, brief, sources, briefPath), submission =>
        {
            creativeDrafts.Remove(project.Id);
            LoadCreativeWorkspace(project.Id, submission.Version);
            StatusText.Text = $"Creative direction version {submission.Version} sent for review.";
        });
    }

    private void ApproveCreativeDirection(object sender, RoutedEventArgs e) => DecideCreativeDirection(ReviewDecision.Approved);

    private void ReturnCreativeDirection(object sender, RoutedEventArgs e) => DecideCreativeDirection(ReviewDecision.ChangesRequested);

    private void DecideCreativeDirection(ReviewDecision decision) => TryAction(() =>
    {
        var project = CreativeProjectBox.SelectedItem as Project ?? throw new ArgumentException("Select a project.");
        var version = CreativeVersionBox.SelectedItem as CreativeDirection ?? throw new ArgumentException("Select a version.");
        store.DecideCreativeDirection(project.Id, version.Version, account, decision, CreativeReviewCommentsBox.Text);
        LoadCreativeWorkspace(project.Id, version.Version);
        if (account.Role == DemoRole.Admin)
            RefreshAssignmentProjects(project.Id);
        return decision == ReviewDecision.Approved ? $"Creative handoff version {version.Version} approved."
            : $"Creative direction version {version.Version} returned with comments.";
    });

    private void SaveCreativeReference(object sender, RoutedEventArgs e)
    {
        if (CreativeOriginalsBox.SelectedItem is BriefAttachment attachment)
            SaveAttachment(attachment, "Save a copy of the project reference");
    }

    private async void SaveCreativeVersionPackage(object sender, RoutedEventArgs e)
    {
        if (CreativeProjectBox.SelectedItem is Project project && CreativeVersionBox.SelectedItem is CreativeDirection direction)
            await SaveSourcePackage(direction.Id, $"{project.Id}-Creative-{direction.Version}.zip", "Save creative direction package");
    }

    private void LoadDesignerCreativeHandoff(Project? project)
    {
        var direction = project?.ApprovedCreativeDirection;
        DesignerCreativePanel.Visibility = VisibleWhen(direction is not null);
        DesignerCreativeTitle.Text = direction is null ? "" : $"Creative handoff · approved version {direction.Version}";
        DesignerCreativeDirection.Text = direction?.Direction ?? "";
        DesignerCreativeBrief.Text = direction is null ? "" : FormatCreativeBrief(direction);
        SaveDesignerBriefFileButton.Visibility = VisibleWhen(direction?.DesignerBriefFile is not null);
    }

    private async void SaveDesignerCreativePackage(object sender, RoutedEventArgs e)
    {
        if (DesignerGrid.SelectedItem is DesignerRow row && row.Project.ApprovedCreativeDirection is CreativeDirection direction)
            await SaveSourcePackage(direction.Id, $"{row.Id}-Creative-{direction.Version}.zip", "Save approved creative package");
    }

    private static string FormatCreativeBrief(CreativeDirection direction) =>
        string.Join("\n", new[] { direction.DesignerBriefFile, direction.DesignerBrief }.Where(item => !string.IsNullOrWhiteSpace(item)));

    private async void SaveReviewedDesignerBrief(object sender, RoutedEventArgs e)
    {
        if (CreativeProjectBox.SelectedItem is Project project && DemoStore.CanOpenCreative(project, account)
            && CreativeVersionBox.SelectedItem is CreativeDirection direction)
            await SaveCreativeBriefFile(direction);
    }

    private async void SaveApprovedDesignerBrief(object sender, RoutedEventArgs e)
    {
        if (DesignerGrid.SelectedItem is DesignerRow row && row.Project.IsDesignAvailableTo(account.Name)
            && row.Project.ApprovedCreativeDirection is CreativeDirection direction)
            await SaveCreativeBriefFile(direction);
    }

    private async Task SaveCreativeBriefFile(CreativeDirection direction)
    {
        if (direction.DesignerBriefFile is not string name || Path.GetFileName(name) != name || !DemoStore.IsDesignerBriefFile(name))
            return;
        var picker = new SaveFileDialog { FileName = name, Title = "Save designer brief" };
        if (picker.ShowDialog(this) != true)
            return;
        await RunPackageOperation("Saving designer brief…", () =>
        {
            using var zip = ZipFile.OpenRead(store.PackagePath(direction.Id));
            var entry = zip.GetEntry(name) ?? throw new IOException("The designer brief is missing from this version.");
            var staged = picker.FileName + $".{Guid.NewGuid():N}.tmp";
            try
            {
                entry.ExtractToFile(staged);
                File.Move(staged, picker.FileName, overwrite: true);
            }
            finally
            {
                File.Delete(staged);
            }
            return picker.SafeFileName;
        }, saved => StatusText.Text = $"Saved {saved}.");
    }
}
