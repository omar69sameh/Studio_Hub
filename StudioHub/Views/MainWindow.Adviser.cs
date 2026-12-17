using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private sealed record AdviceHistoryRow(AssignmentAdvice Advice)
    {
        public string Label => $"{DemoStore.InCairo(Advice.CreatedAt):dd MMM yyyy, h:mm:ss tt} · "
            + (Advice.DismissedAt is not null ? "Dismissed" : Advice.Decisions is { Length: > 0 } ? "Decision recorded" : "Suggested");
    }

    private CancellationTokenSource? adviserRequest;
    private AssignmentAdvice? currentAdvice;
    private string? adviceInputProject;

    private void EditAdviserRules(object sender, RoutedEventArgs e)
    {
        var window = new AssignmentRulesWindow(store, account) { Owner = this };
        if (window.ShowDialog() == true)
            LeadSuggestionStatus.Text = "Rules saved. Run the adviser again to use the new rules.";
    }

    private async void SuggestLead(object sender, RoutedEventArgs e)
    {
        if (AssignmentProject.SelectedItem is not Project row || adviserRequest is not null)
            return;
        var project = store.Projects.First(item => item.Id == row.Id);
        AdviceInputs inputs;
        try
        {
            inputs = new(project.Client, project.Region, project.IsFreelance == true, project.BriefSummary ?? project.Brief, project.MissingDetails,
                AdviserScope.SelectedValue is ConceptStatus scope ? scope : ConceptStatus.Unspecified,
                AdviserComplexity.SelectedItem as string ?? "", project.Due, DeadlineBox.Date, CreativeDueBox.Date,
                project.EffectiveRoute, project.SuggestedDeadline ?? inferredDeadlines.GetValueOrDefault(project.Id), project.Routing?.Due);
        }
        catch (ArgumentException error)
        {
            LeadSuggestionStatus.Text = error.Message;
            return;
        }

        using var request = new CancellationTokenSource();
        adviserRequest = request;
        SuggestLeadButton.IsEnabled = false;
        SetAdviserResult(null);
        LeadSuggestionStatus.Text = "Reading the brief and comparing team capacity…";
        try
        {
            var projects = store.Projects.ToArray();
            var history = store.CapacityAssignments().Where(item => item.ProjectId != project.Id).ToArray();
            var people = store.Team.ToArray();
            var rules = store.AdviserRules.ToArray();
            var today = DemoStore.CairoToday();
            var advice = await Task.Run(() =>
            {
                var brief = inputs.Brief;
                if (string.IsNullOrWhiteSpace(brief) && project.Attachments.Length > 0)
                    brief = string.Join("\n", BriefSourceReader.Read(project.Brief, project.Attachments, [], request.Token, includePictures: false)
                        .Select(source => source.Text));
                if (brief.Length > 10000)
                    brief = brief[..(char.IsHighSurrogate(brief[9999]) ? 9999 : 10000)];
                return AssignmentAdviser.Recommend(project, inputs with { Brief = brief }, rules, people, projects, history, today, request.Token);
            }, request.Token);
            if (!ReferenceEquals(adviserRequest, request) || request.IsCancellationRequested)
                return;
            store.RecordAssignmentAdvice(project.Id, advice, account);
            AdviserNoteBox.Clear();
            SetAdviserResult(advice);
            LeadSuggestionStatus.Text = "Review the route and team, then use the suggestion or edit the assignment fields.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (ReferenceEquals(adviserRequest, request))
            {
                LoadAdviserProject(project.Id);
                LeadSuggestionStatus.Text = $"Could not save a recommendation. {error.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(adviserRequest, request))
            {
                adviserRequest = null;
                SuggestLeadButton.IsEnabled = true;
            }
        }
    }

    private void LoadAdviserProject(string? projectId)
    {
        var latest = store.Projects.FirstOrDefault(item => item.Id == projectId)?.AdviserHistory?.LastOrDefault();
        if (adviceInputProject != projectId)
        {
            AdviserScope.SelectedValue = latest?.Inputs.Scope ?? ConceptStatus.Unspecified;
            AdviserComplexity.SelectedItem = latest?.Inputs.Complexity ?? "";
            AdviserNoteBox.Clear();
            adviceInputProject = projectId;
        }
        SetAdviserResult(latest is { DismissedAt: null } && latest.Decisions?.Length != 2 ? latest : null);
    }

    private void SetAdviserResult(AssignmentAdvice? advice)
    {
        currentAdvice = advice;
        AdviserResult.Visibility = DismissAdviceButton.Visibility = VisibleWhen(advice is not null);
        bool hasRoute = advice?.Route is not null && NeedsDecision(advice, AdviceDecisionStage.Routing);
        bool hasDesign = advice?.DesignLeadId is not null && NeedsDecision(advice, AdviceDecisionStage.Design);
        UseLeadSuggestionButton.Visibility = VisibleWhen(hasRoute || hasDesign);
        if (advice is null)
            return;
        AdviserRouteText.Text = RouteName(advice.Route) + "\n" + advice.RouteReason;
        AdviserTeamText.Text = TeamAdviceText(advice);
        AdviserMissingText.Text = string.Join("\n", DeadlineEvidence(advice.Inputs), string.Join("\n", advice.MissingInformation));
    }

    private void UseLeadSuggestion(object sender, RoutedEventArgs e)
    {
        if (currentAdvice is not AssignmentAdvice advice)
            return;
        if (NeedsDecision(advice, AdviceDecisionStage.Routing) && advice.Route is ProductionRoute route)
        {
            ProductionRouteBox.SelectedItem = RouteChoices.First(choice => choice.Route == route);
            if (advice.CreativeLeadId is not null && CreativeLeadBox.Items.OfType<DemoPerson>()
                    .FirstOrDefault(person => person.Id == advice.CreativeLeadId) is DemoPerson creative)
                CreativeLeadBox.SelectedItem = creative;
            CreativeRoutingPanel.IsExpanded = true;
        }
        if (NeedsDecision(advice, AdviceDecisionStage.Design)
            && advice.Candidates.FirstOrDefault(person => person.Stage == TeamRole.Design && person.PersonId == advice.DesignLeadId)?.DesignKey is string key
            && LeadBox.Items.OfType<DemoPerson>().Any(person => person.Id == key))
            LeadBox.SelectedValue = key;
        LeadSuggestionStatus.Text = "Draft choices filled in. Edit any field, then save routing and assignment as needed.";
    }

    private void DismissAdvice(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (currentAdvice is not AssignmentAdvice advice || AssignmentProject.SelectedItem is not Project project)
            return "";
        store.DismissAssignmentAdvice(project.Id, advice.Id, account);
        AdviserNoteBox.Clear();
        SetAdviserResult(null);
        LeadSuggestionStatus.Text = "Suggestion dismissed. Any draft selections are still editable.";
        return "";
    });

    private void LoadAdviceHistory(Project? selected)
    {
        var project = store.Projects.FirstOrDefault(item => item.Id == selected?.Id);
        var prior = (AdviceHistoryBox.SelectedItem as AdviceHistoryRow)?.Advice.Id;
        var history = (project?.AdviserHistory ?? []).Reverse().Select(advice => new AdviceHistoryRow(advice)).ToArray();
        AdviceHistoryEmpty.Visibility = VisibleWhen(history.Length == 0);
        AdviceHistoryBox.Visibility = AdviceHistoryDetail.Visibility = VisibleWhen(history.Length > 0);
        AdviceHistoryBox.ItemsSource = history;
        AdviceHistoryBox.SelectedItem = history.FirstOrDefault(item => item.Advice.Id == prior) ?? history.FirstOrDefault();
        AdviceAssignmentChanges.Text = CreativeHistoryText(project);
    }

    private void AdviceHistoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AdviceHistoryBox.SelectedItem is not AdviceHistoryRow entry)
        {
            AdviceHistoryDetail.Clear();
            return;
        }
        var advice = entry.Advice;
        var project = store.Projects.FirstOrDefault(item => item.Id == (ProjectsGrid.SelectedItem as Project)?.Id);
        var decisions = (advice.Decisions ?? []).Select(decision =>
            $"{DemoStore.InCairo(decision.At):dd MMM yyyy} · {store.PersonName(decision.ActorId)} · {decision.Stage} · {decision.Result} · {RouteName(decision.Route)}"
            + $"\nLead {store.PersonName(decision.LeadId)} · Contributors {FormatPeople(decision.ContributorIds)} · Deadline {Project.FormatDate(decision.Deadline)}"
            + (decision.Note is string note ? $"\nNote: {note}" : ""));
        string outcome = project is null ? "" : $"Current outcome: {project.Status} · Creative approval {Project.FormatDate(project.ApprovedHandoff?.ApprovedOn)}"
            + $" · Final submitted {project.SubmittedOnLabel} · Final delivered {project.DeliveredOnLabel}";
        AdviceHistoryDetail.Text = string.Join("\n\n", RouteName(advice.Route) + "\n" + advice.RouteReason, TeamAdviceText(advice),
            $"{advice.Inputs.Client} · {advice.Inputs.Region} · Freelance {(advice.Inputs.Freelance ? "yes" : "no")}\n{DeadlineEvidence(advice.Inputs)}",
            string.Join("\n", advice.MissingInformation),
            advice.Decisions is { Length: > 0 } ? string.Join("\n\n", decisions) : "No confirmation recorded.",
            outcome);
    }

    private string TeamAdviceText(AssignmentAdvice advice)
    {
        var sections = new List<string>();
        if (advice.Route == ProductionRoute.CreativeFirst)
            sections.Add(StageText("Creative lead", advice.CreativeLeadId, advice.CreativeReason, advice.CreativeAlternatives));
        sections.Add(StageText("Design lead", advice.DesignLeadId, advice.DesignReason, advice.DesignAlternatives));
        return string.Join("\n\n", sections);

        string StageText(string label, string? id, string? reason, string[] alternatives) =>
            $"{label} · {(id is null ? "Choose manually" : store.PersonName(id))}"
            + (string.IsNullOrWhiteSpace(reason) ? "" : $"\n{reason}")
            + (alternatives.Length == 0 ? "" : $"\nAlternatives · {FormatPeople(alternatives)}");
    }

    private static string DeadlineEvidence(AdviceInputs input) =>
        $"Saved design deadline {Project.FormatDate(input.SavedDeadline)} · Inferred from brief {Project.FormatDate(input.InferredDeadline)}"
        + (input.DraftDeadline == input.SavedDeadline ? "" : $" · Date in picker {Project.FormatDate(input.DraftDeadline)} (unconfirmed)")
        + (input.SavedCreativeDeadline is DateOnly saved ? $"\nSaved creative deadline {Project.FormatDate(saved)}" : "")
        + (input.CreativeDeadline is DateOnly draft && draft != input.SavedCreativeDeadline
            ? $"\nCreative date in picker {Project.FormatDate(draft)} (unconfirmed)" : "")
        + (input.DesignWindowFrom is not null
            ? $"\nDesign capacity checked {Project.FormatDate(input.DesignWindowFrom)} through {Project.FormatDate(input.DesignWindowThrough)}" : "")
        + (input.CreativeWindowThrough is not null ? $" · Creative capacity checked through {Project.FormatDate(input.CreativeWindowThrough)}" : "");

    private static bool NeedsDecision(AssignmentAdvice advice, AdviceDecisionStage stage) =>
        advice.Decisions?.Any(decision => decision.Stage == stage) != true;

    private static string RouteName(ProductionRoute? route) => route switch
    {
        ProductionRoute.CreativeFirst => "Creative First",
        ProductionRoute.DirectToDesigner => "Direct to Designer",
        _ => "Choose route manually"
    };
}
