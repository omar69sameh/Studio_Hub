using System.Text.Json.Serialization;
using System.IO;

namespace StudioHub;

[JsonConverter(typeof(JsonStringEnumConverter<ProductionRoute>))]
public enum ProductionRoute { Undecided, CreativeFirst, DirectToDesigner }

public sealed record CreativeRouting(ProductionRoute Route, string? LeadId, string[] ContributorIds, DateOnly? Due,
    string[] ReviewerIds, bool ScheduleReviewRequired = false);

public sealed record RoutingChange(DateTimeOffset At, string ActorId, ProductionRoute From, CreativeRouting To);
public sealed record DesignAssignmentChange(DateTimeOffset At, string ActorId, string LeadId, string[] ContributorIds, DateOnly Due);

public sealed record CreativeDirection(Guid Id, int Version, string AuthorId, string Direction, string DesignerBrief,
    DateOnly SubmittedOn, ReviewDecision? Decision = null, string? Comments = null, string? ReviewerId = null,
    DateOnly? ReviewedOn = null, string? DesignerBriefFile = null)
{
    public string Status => Decision switch
    {
        ReviewDecision.Approved => "Approved",
        ReviewDecision.ChangesRequested => "Changes requested",
        _ => "Awaiting review"
    };
    public string Label => $"Version {Version}  ·  {Project.FormatDate(SubmittedOn)}  ·  {Status}";
}

public sealed record CreativeHandoff(Guid DirectionId, int Version, string ApprovedById, DateOnly ApprovedOn);

internal sealed partial class DemoStore
{
    internal static bool IsOnCreativeTeam(Project project, string personId) =>
        project.Routing is CreativeRouting routing && (routing.LeadId == personId || routing.ContributorIds.Contains(personId));

    internal static bool CanReviewCreative(Project project, DemoAccount actor) =>
        actor.Can(P.ReviewCreative) && (actor.Can(P.Projects) || project.Routing?.ReviewerIds.Contains(actor.PersonId) == true);

    internal static bool CanOpenCreative(Project project, DemoAccount actor) =>
        (project.EffectiveRoute == ProductionRoute.CreativeFirst || project.CreativeDirections is { Length: > 0 })
        && (actor.Can(P.Creative) && (actor.Can(P.Projects) || IsOnCreativeTeam(project, actor.PersonId) || project.Routing?.ReviewerIds.Contains(actor.PersonId) == true));

    internal void SaveCreativeRouting(string projectId, ProductionRoute route, string? leadId, IEnumerable<string> contributors,
        DateOnly? due, IEnumerable<string> reviewers, DemoAccount actor, Guid? adviceId = null, string? note = null)
    {
        if (!actor.Can(P.Assign))
            throw new ArgumentException("Only the admin can set the production route.");
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        var team = contributors.Distinct().ToArray();
        var reviewerIds = reviewers.Distinct().ToArray();
        var previous = project.Routing;
        if ((leadId is not null && leadId != previous?.LeadId && !CanSelectPerson(leadId, TeamRole.Creative))
            || team.Any(id => id == leadId || previous?.ContributorIds.Contains(id) != true && !CanSelectPerson(id, TeamRole.Creative))
            || reviewerIds.Any(id => previous?.ReviewerIds.Contains(id) != true && !CanSelectPerson(id, TeamRole.Reviewer)))
            throw new ArgumentException("Choose valid creative team members and reviewers.");
        if (route == ProductionRoute.CreativeFirst && leadId is not null && due is null)
            throw new ArgumentException("Set a creative direction deadline when assigning a creative lead.");

        bool routeChanged = project.EffectiveRoute != route;
        var routing = new CreativeRouting(route, leadId, team, due, reviewerIds,
            previous?.ScheduleReviewRequired == true || (routeChanged && project.EffectiveRoute != ProductionRoute.Undecided));
        var now = DateTimeOffset.UtcNow;
        if (!routeChanged && previous is not null && previous.LeadId == leadId && previous.Due == due
            && previous.ContributorIds.SequenceEqual(team) && previous.ReviewerIds.SequenceEqual(reviewerIds))
        {
            var recorded = RecordAdviceDecision(project, adviceId, AdviceDecisionStage.Routing, now, actor.PersonId, leadId, team, due, note);
            if (!ReferenceEquals(recorded, project))
                Replace(recorded);
            return;
        }
        var updated = ApplyCreativeRouting(project, routing, actor.PersonId, now);
        Replace(RecordAdviceDecision(updated, adviceId, AdviceDecisionStage.Routing, now, actor.PersonId, leadId, team, due, note));
    }

    private static Project ApplyCreativeRouting(Project project, CreativeRouting routing, string actorId, DateTimeOffset now)
    {
        var previous = project.Routing;
        var updated = project with
        {
            Routing = routing,
            RoutingHistory = [.. project.RoutingHistory ?? [], new RoutingChange(now, actorId, project.EffectiveRoute, routing)]
        };
        var notices = new List<ProjectNotice>();
        if (routing.Route == ProductionRoute.CreativeFirst)
        {
            foreach (string member in routing.ContributorIds.Concat(routing.LeadId is string lead ? [lead] : []))
            {
                if (project.EffectiveRoute != routing.Route || !IsOnCreativeTeam(project, member))
                    notices.Add(CreativeNotice(ProjectNoticeKind.CreativeAssigned, member, DemoRole.Creative,
                        routing.Due is DateOnly due ? $"You were assigned creative direction. Due: {Project.FormatDate(due)}."
                            : "You were assigned creative direction.", now));
                else if (previous?.Due != routing.Due)
                    notices.Add(CreativeNotice(ProjectNoticeKind.CreativeScheduleChanged, member, DemoRole.Creative,
                        $"The creative direction deadline changed to {Project.FormatDate(routing.Due)}.", now));
            }
        }
        if (!project.DesignReleased && updated.DesignReleased)
            AddDesignReleaseNotices(updated, notices, "Design is ready to start after a routing change.", now);
        if (project.EffectiveRoute != routing.Route && routing.ScheduleReviewRequired)
            notices.Add(CreativeNotice(ProjectNoticeKind.CreativeScheduleChanged, DemoAccount.AdminId, DemoRole.Admin,
                "The production route changed. Review the project schedule.", now));

        return updated with { Notices = [.. project.Notices ?? [], .. notices] };
    }

    internal void ConfirmCreativeSchedule(string projectId, DemoAccount actor)
    {
        if (!actor.Can(P.Assign))
            throw new ArgumentException("Only the admin can confirm the project schedule.");
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (project.Routing is CreativeRouting routing && routing.ScheduleReviewRequired)
            Replace(project with { Routing = routing with { ScheduleReviewRequired = false } });
    }

    internal CreativeDirection SubmitCreativeDirection(string projectId, DemoAccount actor, string direction,
        string designerBrief, IReadOnlyList<CheckupSource> sources, string? designerBriefPath = null)
    {
        var project = Projects.FirstOrDefault(item => item.Id == projectId && item.EffectiveRoute == ProductionRoute.CreativeFirst
            && actor.Can(P.SubmitCreative) && IsOnCreativeTeam(item, actor.PersonId))
            ?? throw new ArgumentException("Select a Creative First project assigned to you.");
        if (designerBriefPath is not null)
        {
            var info = new FileInfo(designerBriefPath);
            if (!IsDesignerBriefFile(info.Name) || !info.Exists || info.Length == 0)
                throw new ArgumentException("Choose a nonempty PDF, PPT, or PPTX for the designer brief.");
            sources = [new CheckupSource(info.FullName, false), .. sources.Where(source =>
                !string.Equals(source.Path, info.FullName, StringComparison.OrdinalIgnoreCase))];
        }
        else if (string.IsNullOrWhiteSpace(designerBrief) || sources.Count == 0)
            throw new ArgumentException("Upload a designer brief as PDF, PPT, or PPTX, or add a written brief with supporting files.");

        var versions = project.CreativeDirections ?? [];
        Guid packageId = Guid.NewGuid();
        return SaveSubmissionPackage(packageId, sources, () =>
        {
            var now = DateTimeOffset.UtcNow;
            int version = (versions.LastOrDefault()?.Version ?? 0) + 1;
            var submission = new CreativeDirection(packageId, version, actor.PersonId, direction.Trim(), designerBrief.Trim(),
                DateOnly.FromDateTime(InCairo(now).DateTime), DesignerBriefFile: designerBriefPath is null ? null : Path.GetFileName(designerBriefPath));
            string message = $"{actor.Name} submitted creative direction version {version}.";
            var notices = (project.Routing?.ReviewerIds ?? []).Select(id =>
                CreativeNotice(ProjectNoticeKind.CreativeSubmitted, id, DemoRole.Reviewer, message, now, version))
                .Prepend(CreativeNotice(ProjectNoticeKind.CreativeSubmitted, DemoAccount.AdminId, DemoRole.Admin, message, now, version));
            Replace(project with { CreativeDirections = [.. versions, submission], Notices = [.. project.Notices ?? [], .. notices] });
            return submission;
        });
    }

    internal static bool IsDesignerBriefFile(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".pdf" or ".ppt" or ".pptx";

    internal void DecideCreativeDirection(string projectId, int version, DemoAccount actor, ReviewDecision decision, string comments)
    {
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (project.EffectiveRoute != ProductionRoute.CreativeFirst || !CanReviewCreative(project, actor))
            throw new ArgumentException("Only Ziad or a configured reviewer can decide on this handoff.");
        var versions = project.CreativeDirections ?? [];
        if (versions.LastOrDefault() is not CreativeDirection submission || submission.Version != version || submission.Decision is not null)
            throw new ArgumentException("Choose the latest creative version awaiting a decision.");
        comments = comments.Trim();
        if (decision == ReviewDecision.ChangesRequested && comments.Length == 0)
            throw new ArgumentException("Enter comments before returning the direction.");

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(InCairo(now).DateTime);
        var revisedVersions = versions.ToArray();
        revisedVersions[^1] = submission with { Decision = decision, ReviewerId = actor.PersonId, ReviewedOn = today, Comments = comments };
        bool approved = decision == ReviewDecision.Approved;
        var notices = new List<ProjectNotice>
        {
            CreativeNotice(ProjectNoticeKind.CreativeReviewed, submission.AuthorId, DemoRole.Creative,
                $"Creative direction version {version} was {(approved ? "approved" : "returned for changes")}.", now, version, comments)
        };
        var updated = project with { CreativeDirections = revisedVersions };
        if (approved)
        {
            updated = updated with { CreativeHandoffs = [.. project.CreativeHandoffs ?? [],
                new CreativeHandoff(submission.Id, version, actor.PersonId, today)] };
            AddDesignReleaseNotices(updated, notices, $"Creative handoff version {version} is approved and available.", now);
        }
        Replace(updated with { Notices = [.. project.Notices ?? [], .. notices] });
    }

    private static ProjectNotice CreativeNotice(ProjectNoticeKind kind, string personId, DemoRole role, string message,
        DateTimeOffset now, int? version = null, string? comments = null) =>
        new(Guid.NewGuid(), kind, null, message, now, Version: version, Comments: comments,
            RecipientPersonId: personId, RecipientRole: role.ToString());

    private static void AddDesignReleaseNotices(Project project, ICollection<ProjectNotice> notices, string message, DateTimeOffset now)
    {
        foreach (var name in (project.Contributors ?? []).Concat(project.Lead is null ? [] : [project.Lead]))
            notices.Add(CreativeNotice(ProjectNoticeKind.CreativeHandoffReleased, DemoAccount.DesignerId(name), DemoRole.Designer, message, now));
    }
}
