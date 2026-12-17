using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;

[JsonConverter(typeof(JsonStringEnumConverter<ConceptStatus>))]
public enum ConceptStatus { Unspecified, DirectionRequired, ApprovedDirection, Conflicting }

public sealed record AssignmentRule(Guid Id, string Agency, bool FreelanceOnly, ConceptStatus Scope,
    ProductionRoute Route, string? PreferredCreativeId, bool Enabled);

public sealed record AdviceInputs(string Client, string Region, bool Freelance, string Brief, string MissingDetails,
    ConceptStatus Scope, string Complexity, DateOnly? SavedDeadline, DateOnly? DraftDeadline, DateOnly? CreativeDeadline,
    ProductionRoute SavedRoute, DateOnly? InferredDeadline = null,
    DateOnly? SavedCreativeDeadline = null, DateOnly? DesignWindowFrom = null, DateOnly? DesignWindowThrough = null,
    DateOnly? CreativeWindowThrough = null);

public sealed record AdviceCandidate(string PersonId, string Name, string? DesignKey, TeamRole Stage, string Skills, string Experience,
    int LeaveDays, int ActiveProjects,
    bool Unavailable, bool HasLeave, string[] ComparableProjects, int RelevantTerms);

public sealed record AssignmentAdvice(Guid Id, DateTimeOffset CreatedAt, AdviceInputs Inputs, string ScopeEvidence,
    AssignmentRule[] MatchedRules, ProductionRoute? Route, string RouteReason,
    AdviceCandidate[] Candidates, string? CreativeLeadId, string? DesignLeadId,
    string? CreativeReason, string? DesignReason, string[] CreativeAlternatives, string[] DesignAlternatives,
    string[] MissingInformation, AdviceDecision[]? Decisions = null, DateTimeOffset? DismissedAt = null);

[JsonConverter(typeof(JsonStringEnumConverter<AdviceDecisionStage>))]
public enum AdviceDecisionStage { Routing, Design }

public sealed record AdviceDecision(AdviceDecisionStage Stage, DateTimeOffset At, string ActorId, string Result,
    ProductionRoute Route, string? LeadId, string[] ContributorIds, DateOnly? Deadline, string? Note);

internal sealed partial class DemoStore
{
    private string AdviserRulesPath => filePath + ".adviser-rules.json";
    internal IReadOnlyList<AssignmentRule> AdviserRules { get; private set; } = [];

    private void LoadAdviserRules()
    {
        if (File.Exists(AdviserRulesPath))
        {
            using var input = File.OpenRead(AdviserRulesPath);
            AdviserRules = JsonSerializer.Deserialize<AssignmentRule[]>(input, JsonOptions) ?? [];
            return;
        }
        const string harhash = "person-harhash";
        AdviserRules =
        [
            Starter(1, "Big Buzz", false, ConceptStatus.Unspecified, ProductionRoute.DirectToDesigner),
            Starter(2, "Deal", false, ConceptStatus.Unspecified, ProductionRoute.DirectToDesigner),
            Starter(3, "TEB", false, ConceptStatus.DirectionRequired, ProductionRoute.CreativeFirst, harhash),
            Starter(4, "Cubes", false, ConceptStatus.DirectionRequired, ProductionRoute.CreativeFirst, harhash),
            Starter(5, "", true, ConceptStatus.DirectionRequired, ProductionRoute.CreativeFirst, harhash),
            Starter(6, "", true, ConceptStatus.ApprovedDirection, ProductionRoute.DirectToDesigner)
        ];

        static AssignmentRule Starter(int number, string agency, bool freelance, ConceptStatus scope,
            ProductionRoute route, string? preferredId = null) =>
            new(new Guid(number, 0, 0, new byte[8]), agency, freelance, scope, route, preferredId, true);
    }

    internal void SaveAdviserRules(IEnumerable<AssignmentRule> rules, DemoAccount admin)
    {
        admin.Require(P.Rules);
        var validated = rules.Select(rule => rule with { Agency = rule.Agency.Trim() }).ToArray();
        if (validated.Any(rule => rule.Route == ProductionRoute.Undecided || rule.Scope == ConceptStatus.Conflicting
            || rule.Agency.Length == 0 && !rule.FreelanceOnly && rule.Scope == ConceptStatus.Unspecified))
            throw new ArgumentException("Each rule needs a route and a specific agency, freelance condition, or concept status.");
        WriteData(AdviserRulesPath, validated);
        Audit("Assignment rules saved", admin.PersonId, Changes(AdviserRules, validated, "Rule"));
        AdviserRules = validated;
    }

    internal void RecordAssignmentAdvice(string projectId, AssignmentAdvice advice, DemoAccount admin)
    {
        admin.Require(P.Assign);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        Replace(project with { AdviserHistory = [.. project.AdviserHistory ?? [], advice] });
    }

    internal void DismissAssignmentAdvice(string projectId, Guid id, DemoAccount admin)
    {
        admin.Require(P.Assign);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        Replace(project with { AdviserHistory = project.AdviserHistory?.Select(item => item.Id == id
            ? item with { DismissedAt = DateTimeOffset.UtcNow } : item).ToArray() });
    }

    private static Project RecordAdviceDecision(Project project, Guid? adviceId, AdviceDecisionStage stage,
        DateTimeOffset at, string actorId, string? leadId, string[] contributors, DateOnly? due, string? note)
    {
        if (adviceId is not Guid id || project.AdviserHistory?.FirstOrDefault(item => item.Id == id) is not AssignmentAdvice advice
            || advice.DismissedAt is not null || advice.Decisions?.Any(decision => decision.Stage == stage) == true)
            return project;

        bool routing = stage == AdviceDecisionStage.Routing;
        string? suggestedLead = routing ? advice.CreativeLeadId : advice.DesignLeadId;
        bool hasSuggestion = routing ? advice.Route is not null || suggestedLead is not null : suggestedLead is not null;
        bool differs = (routing && advice.Route is ProductionRoute suggestedRoute && project.EffectiveRoute != suggestedRoute)
            || (suggestedLead is not null && leadId != suggestedLead);
        string result = !hasSuggestion ? "Manual decision" : differs ? "Overridden" : "Accepted";
        var decision = new AdviceDecision(stage, at, actorId, result, project.EffectiveRoute, leadId, contributors, due,
            string.IsNullOrWhiteSpace(note) ? null : note.Trim());
        return project with { AdviserHistory = project.AdviserHistory.Select(item => item.Id == id
            ? item with { Decisions = [.. item.Decisions ?? [], decision] } : item).ToArray() };
    }
}
