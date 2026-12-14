using System.Text.RegularExpressions;

namespace StudioHub;

internal static class AssignmentAdviser
{
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex CreativeScope = new(
        @"\b(?:creative[\s-]first|(?:needs?|requires?)\s+(?:a\s+)?(?:new\s+)?creative direction|creative direction (?:is )?required|start (?:with|in) creative|develop (?:a\s+)?new concept)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ApprovedScope = new(
        @"\b(?:direct[\s-]to[\s-]design(?:er)?|go directly to design|approved (?:design )?(?:concept|direction) (?:is )?(?:provided|available|ready)|use (?:the\s+)?(?:existing\s+)?approved (?:concept|direction)|no (?:new\s+)?creative direction (?:is )?(?:needed|required))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Negated = new(@"\b(?:no|not|never|without)\b[^.!?\r\n]{0,18}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Unapproved = new(@"\b(?:no (?:final|approved) (?:concept|direction)|(?:concept|direction) (?:is )?not (?:yet )?approved)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "about", "after", "also", "and", "are", "brief", "client", "design", "deliver", "for", "from", "into",
        "project", "requirements", "should", "that", "the", "their", "this", "use", "with", "will", "work"
    };

    internal static AssignmentAdvice Recommend(Project project, AdviceInputs inputs, AssignmentRule[] rules,
        TeamProfile[] team, Project[] projects, CapacityAssignment[] history, DateOnly today, CancellationToken cancellation)
    {
        var scope = inputs.Scope;
        string evidence;
        if (scope != ConceptStatus.Unspecified)
            evidence = "Concept status selected by the admin";
        else
        {
            var update = project.Updates?.Reverse().FirstOrDefault(note => DetectScope(note.Details) != ConceptStatus.Unspecified);
            scope = DetectScope(update?.Details ?? (project.Brief == inputs.Brief ? inputs.Brief : project.Brief + "\n" + inputs.Brief));
            evidence = scope == ConceptStatus.Unspecified ? "Concept status is unconfirmed"
                : update is not null ? $"Direction stated in update “{update.Title}”" : "Direction stated in the brief";
        }
        var applicable = rules.Where(rule => rule.Enabled && (!rule.FreelanceOnly || inputs.Freelance)
            && (rule.Scope == ConceptStatus.Unspecified || rule.Scope == scope)
            && (rule.Agency.Length == 0 || Normalize(rule.Agency) == Normalize(inputs.Client)))
            .OrderByDescending(Specificity).ToArray();
        var proposedRoutes = StrongestRules(applicable).Select(rule => rule.Route).Distinct().ToArray();
        ProductionRoute? route = scope switch
        {
            ConceptStatus.DirectionRequired => ProductionRoute.CreativeFirst,
            ConceptStatus.ApprovedDirection => ProductionRoute.DirectToDesigner,
            ConceptStatus.Conflicting => null,
            _ when inputs.SavedRoute != ProductionRoute.Undecided => inputs.SavedRoute,
            _ when proposedRoutes.Length == 1 => proposedRoutes[0],
            _ => null
        };
        string routeReason = scope switch
        {
            ConceptStatus.DirectionRequired => $"{evidence}. The project needs new creative direction.",
            ConceptStatus.ApprovedDirection => $"{evidence}. The approved direction is ready for design.",
            ConceptStatus.Conflicting => $"{evidence}. Choose the production route before assignment.",
            _ when inputs.SavedRoute != ProductionRoute.Undecided => "The project already has a saved production route.",
            _ when proposedRoutes.Length > 1 => "Matching studio rules disagree. Choose the production route.",
            _ when route is not null => $"Enabled studio rule for {applicable[0].Agency}. Confirm that the brief fits this route.",
            _ => "There is no clear concept status or matching route rule. Choose the route manually."
        };

        var missing = new List<string>();
        if (scope == ConceptStatus.Unspecified)
            missing.Add("Concept status is unconfirmed.");
        if (string.IsNullOrWhiteSpace(inputs.Brief))
            missing.Add("Readable brief and deliverables are unavailable.");
        if (!string.IsNullOrWhiteSpace(inputs.MissingDetails))
            missing.Add($"Open brief items: {inputs.MissingDetails}");
        if (inputs.Complexity.Length == 0)
            missing.Add("Complexity is unrecorded.");
        if (inputs.SavedDeadline is null)
            missing.Add(inputs.DraftDeadline is null ? "No confirmed design deadline." : "The design deadline in the picker is unconfirmed.");
        if (route == ProductionRoute.CreativeFirst)
        {
            if (inputs.CreativeDeadline is null)
                missing.Add("Choose a creative deadline before saving the creative lead.");
        }

        var designThrough = Horizon(inputs.DraftDeadline ?? inputs.SavedDeadline);
        var creativeThrough = Horizon(inputs.CreativeDeadline ?? inputs.DraftDeadline ?? inputs.SavedDeadline);
        var designFrom = today;
        if (route == ProductionRoute.CreativeFirst && project.ApprovedHandoff is null)
        {
            if (inputs.CreativeDeadline is DateOnly creativeDue && creativeDue >= today && creativeDue < DateOnly.MaxValue)
            {
                designFrom = creativeDue.AddDays(1);
                if (designFrom > designThrough)
                    missing.Add("The design window starts after its deadline. Review both dates.");
            }
            else
                missing.Add("The design capacity window is provisional until a creative handoff date is known.");
        }
        inputs = inputs with { DesignWindowFrom = designFrom, DesignWindowThrough = designThrough,
            CreativeWindowThrough = route == ProductionRoute.CreativeFirst ? creativeThrough : null };
        var creativeRules = applicable.Where(rule => rule.Route == ProductionRoute.CreativeFirst && rule.PreferredCreativeId is not null).ToArray();
        var preferences = StrongestRules(creativeRules).Select(rule => rule.PreferredCreativeId!).Distinct().ToArray();
        string? preferred = preferences.Length == 1 ? preferences[0] : null;
        if (route == ProductionRoute.CreativeFirst && preferences.Length > 1)
            missing.Add("Matching studio rules prefer different creative leads.");
        var terms = Terms(inputs.Brief + " " + string.Join(" ", (project.Updates ?? []).TakeLast(3).Select(note => note.Title + " " + note.Details)));
        var projectsById = projects.ToDictionary(item => item.Id);
        var candidates = BuildCandidates(TeamRole.Design, designFrom, designThrough)
            .Concat(route == ProductionRoute.CreativeFirst ? BuildCandidates(TeamRole.Creative, today, creativeThrough) : []).ToArray();
        var creative = route == ProductionRoute.CreativeFirst ? Rank(TeamRole.Creative, preferred) : [];
        var creativeLead = creative.FirstOrDefault();
        var design = Rank(TeamRole.Design, null, creativeLead?.PersonId);
        var designLead = design.FirstOrDefault();
        string? creativeReason = Explain(creativeLead, preferred);
        if (preferred is not null && route == ProductionRoute.CreativeFirst && creativeLead?.PersonId != preferred)
        {
            string label = team.FirstOrDefault(person => person.Id == preferred)?.Name ?? preferred;
            var candidate = candidates.FirstOrDefault(person => person.Stage == TeamRole.Creative && person.PersonId == preferred);
            string why = candidate is null ? "is inactive or lacks the creative role"
                : candidate.Unavailable ? "has no availability in the review window"
                : "was ranked below another candidate";
            creativeReason = $"{label}, the rule preference, {why}. {creativeReason}".Trim();
        }
        if (designLead is null)
            missing.Add("No eligible designer is available in the review window.");
        if (route == ProductionRoute.CreativeFirst && creativeLead is null)
            missing.Add("No eligible creative lead is available in the review window.");
        if (creativeLead is not null && designLead?.PersonId == creativeLead.PersonId)
            missing.Add("One person would lead both stages. Check the combined workload and dates before confirming.");

        return new AssignmentAdvice(Guid.NewGuid(), DateTimeOffset.UtcNow, inputs, evidence, applicable, route, routeReason, candidates,
            creativeLead?.PersonId, designLead?.PersonId, creativeReason, Explain(designLead, null),
            creative.Skip(1).Take(3).Select(item => item.PersonId).ToArray(),
            design.Skip(1).Take(3).Select(item => item.PersonId).ToArray(), missing.ToArray());

        DateOnly Horizon(DateOnly? due) => due is DateOnly deadline && deadline >= today ? deadline : today.AddDays(7);

        IEnumerable<AdviceCandidate> BuildCandidates(TeamRole stage, DateOnly from, DateOnly through)
        {
            if (from > through)
                yield break;
            foreach (var person in team.Where(item => item.Active && item.Roles.HasFlag(stage)
                && (stage != TeamRole.Design || item.DesignKey is not null)))
            {
                cancellation.ThrowIfCancellationRequested();
                var capacity = DemoStore.MeasureCapacity(person, history, from, through);
                bool unavailable = capacity.LeaveDays == capacity.PeriodDays;
                var comparisons = history.Where(row => row.PersonId == person.Id && row.Stage == stage && row.FinishedOn is not null
                        && row.Status != "Reassigned" && projectsById.ContainsKey(row.ProjectId))
                    .Select(row => projectsById[row.ProjectId]).DistinctBy(item => item.Id)
                    .Select(item => (item.Title, Score: Terms(item.Title + " " + (item.BriefSummary ?? item.Brief)).Count(terms.Contains)))
                    .Where(item => item.Score > 0).OrderByDescending(item => item.Score).Take(3).ToArray();
                int relevance = Terms(person.Skills + " " + person.Experience).Count(terms.Contains)
                    + comparisons.Select(item => item.Score).DefaultIfEmpty(0).Max();
                yield return new(person.Id, person.Name, person.DesignKey, stage, person.Skills, person.Experience,
                    capacity.LeaveDays,
                    capacity.ActiveProjects, unavailable, capacity.LeaveDays > 0, comparisons.Select(item => item.Title).ToArray(), relevance);
            }
        }

        AdviceCandidate[] Rank(TeamRole stage, string? preferredId, string? otherStageLead = null) =>
            candidates.Where(item => item.Stage == stage && !item.Unavailable)
                .OrderBy(item => item.PersonId == otherStageLead)
                .ThenByDescending(item => item.PersonId == preferredId)
                .ThenByDescending(item => inputs.Complexity == "Complex" && item.ComparableProjects.Length > 0)
                .ThenByDescending(item => item.RelevantTerms)
                .ThenBy(item => item.HasLeave)
                .ThenBy(item => item.ActiveProjects)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string? Explain(AdviceCandidate? person, string? preferredId)
    {
        if (person is null)
            return null;
        var reasons = new List<string>();
        if (person.PersonId == preferredId)
            reasons.Add("Matches the creative preference in an enabled rule.");
        if (person.RelevantTerms > 0)
            reasons.Add("Recorded skills or completed work match terms in this brief.");
        if (person.ComparableProjects.Length > 0)
            reasons.Add($"Comparable work: {string.Join(", ", person.ComparableProjects)}.");
        if (person.HasLeave)
            reasons.Add("Leave overlaps part of the review window.");
        reasons.Add($"{person.ActiveProjects} other active projects.");
        return string.Join(" ", reasons);
    }

    private static IEnumerable<AssignmentRule> StrongestRules(AssignmentRule[] rules) =>
        rules.Length == 0 ? [] : rules.TakeWhile(rule => Specificity(rule) == Specificity(rules[0]));

    private static int Specificity(AssignmentRule rule) =>
        (rule.Agency.Length > 0 ? 4 : 0) + (rule.Scope != ConceptStatus.Unspecified ? 2 : 0) + (rule.FreelanceOnly ? 1 : 0);

    private static string Normalize(string value) => string.Join(" ", Word.Matches(value).Select(word => word.Value.ToUpperInvariant()));

    private static HashSet<string> Terms(string value) => Word.Matches(value)
        .Select(word => word.Value).Where(word => word.Length > 2 && !CommonWords.Contains(word))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static ConceptStatus DetectScope(string text)
    {
        bool creative = HasAffirmative(CreativeScope);
        bool approved = HasAffirmative(ApprovedScope);
        if (!creative && Unapproved.IsMatch(text))
            return ConceptStatus.Conflicting;
        return (creative, approved) switch
        {
            (true, true) => ConceptStatus.Conflicting,
            (true, false) => ConceptStatus.DirectionRequired,
            (false, true) => ConceptStatus.ApprovedDirection,
            _ => ConceptStatus.Unspecified
        };

        bool HasAffirmative(Regex pattern) => pattern.Matches(text).Any(match =>
        {
            int start = Math.Max(0, match.Index - 24);
            return !Negated.IsMatch(text[start..match.Index]);
        });
    }

}
