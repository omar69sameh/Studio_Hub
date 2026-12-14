namespace StudioHub;

public sealed record LegacyDesignTeam(string Lead, string[] Contributors, DateOnly? AssignedOn, DateOnly? Due);
public sealed record AssignmentPlan(string PersonId, TeamRole Stage, DateTimeOffset? AssignedAt,
    DateOnly? Start, DateOnly? End, string WorkPackage);

public sealed record CapacityAssignment(string ProjectId, string Title, string PersonId, TeamRole Stage, bool Lead,
    DateTimeOffset? AssignedAt, DateOnly? AssignedOn, DateOnly? Due, DateOnly? RemovedOn, DateOnly? SubmittedOn,
    DateOnly? HandoffOn, DateOnly? DeliveredOn, bool DesignHeld, AssignmentPlan? Plan = null)
{
    public string AssignmentRole => Stage == TeamRole.Reviewer ? "Handoff reviewer" : $"{Stage} {(Lead ? "lead" : "contributor")}";
    public DateOnly? FinishedOn => Stage == TeamRole.Design ? DeliveredOn : HandoffOn ?? DeliveredOn;
    public bool Active => RemovedOn is null && FinishedOn is null;
    public string Status => FinishedOn is not null && (RemovedOn is null || FinishedOn <= RemovedOn)
        ? Stage != TeamRole.Design && HandoffOn is not null ? "Handoff approved" : "Delivered"
        : RemovedOn is not null ? "Reassigned" : DesignHeld ? "Waiting for creative" : "Active";
    public string AssignedLabel => AssignedOn is null ? "Unknown" : Project.FormatDate(AssignedOn);
    public string DueLabel => Project.FormatDate(Due);
    public string SubmittedLabel => Project.FormatDate(SubmittedOn);
    public string HandoffLabel => Project.FormatDate(HandoffOn);
    public string DeliveredLabel => Project.FormatDate(DeliveredOn);
    public string WorkPackage => Plan?.WorkPackage ?? "";
}

public sealed record CapacityMember(TeamProfile Profile, int ActiveProjects, int AssignedProjects, int DeliveredProjects,
    int LeaveDays, int PeriodDays)
{
    public string Name => Profile.Label;
    public string Roles => Profile.Roles.ToString();
    public string CapacityStatus => !Profile.Active ? "Inactive"
        : LeaveDays == PeriodDays ? "On leave"
        : LeaveDays > 0 ? "Leave overlaps" : "No leave recorded";
}

internal sealed partial class DemoStore
{
    private sealed record TeamSnapshot(DateTimeOffset? At, DateOnly? LeadDate, string? Lead, string[] Contributors, DateOnly? Due);

    internal CapacityAssignment[] CapacityAssignments() => Projects.SelectMany(project =>
        CapacityHistory(project, TeamRole.Design, DesignSnapshots(project))
            .Concat(CapacityHistory(project, TeamRole.Creative, CreativeSnapshots(project, reviewers: false)))
            .Concat(CapacityHistory(project, TeamRole.Reviewer, CreativeSnapshots(project, reviewers: true)))).ToArray();

    private IEnumerable<TeamSnapshot> DesignSnapshots(Project project)
    {
        var history = project.DesignAssignmentHistory ?? [];
        var legacy = project.PriorDesignTeam ?? (history.Length == 0
            ? new LegacyDesignTeam(project.Lead ?? "", project.Contributors ?? [], project.AssignedOn, project.Due) : null);
        if (legacy is not null)
            yield return new(null, legacy.AssignedOn, legacy.Lead.Length == 0 ? null : DesignPersonId(legacy.Lead),
                legacy.Contributors.Select(DesignPersonId).ToArray(), legacy.Due);
        foreach (var entry in history)
            yield return new(entry.At, null, entry.LeadId, entry.ContributorIds, entry.Due);
    }

    private static IEnumerable<TeamSnapshot> CreativeSnapshots(Project project, bool reviewers)
    {
        foreach (var entry in project.RoutingHistory ?? [])
        {
            var route = entry.To;
            yield return route.Route == ProductionRoute.CreativeFirst
                ? new(entry.At, null, reviewers ? null : route.LeadId, reviewers ? route.ReviewerIds : route.ContributorIds, route.Due)
                : new(entry.At, null, null, [], null);
        }
        if (project.RoutingHistory is not { Length: > 0 } && project.Routing is { Route: ProductionRoute.CreativeFirst } routing)
            yield return new(null, null, reviewers ? null : routing.LeadId,
                reviewers ? routing.ReviewerIds : routing.ContributorIds, routing.Due);
    }

    private static IEnumerable<CapacityAssignment> CapacityHistory(Project project, TeamRole stage, IEnumerable<TeamSnapshot> snapshots)
    {
        var open = new Dictionary<string, CapacityAssignment>();
        foreach (var snapshot in snapshots)
        {
            var members = snapshot.Contributors.Concat(snapshot.Lead is string lead ? [lead] : []).ToHashSet();
            DateOnly? changeDate = snapshot.At is DateTimeOffset time ? DateOnly.FromDateTime(InCairo(time).DateTime) : null;
            foreach (var personId in open.Keys.Where(personId => !members.Contains(personId)).ToArray())
            {
                yield return CompleteRow(open[personId] with { RemovedOn = changeDate });
                open.Remove(personId);
            }
            foreach (string personId in members)
            {
                bool isLead = snapshot.Lead == personId;
                if (open.TryGetValue(personId, out var previous))
                    open[personId] = previous with { Lead = isLead, Due = snapshot.Due };
                else
                    open[personId] = new(project.Id, project.Title, personId, stage, isLead, snapshot.At,
                        changeDate ?? (isLead ? snapshot.LeadDate : null), snapshot.Due, null,
                        stage == TeamRole.Design ? project.SubmittedOn : null, null, project.DeliveredOn,
                        stage == TeamRole.Design && !project.DesignReleased);
            }
        }
        foreach (var row in open.Values)
            yield return CompleteRow(row);

        CapacityAssignment CompleteRow(CapacityAssignment row)
        {
            var approvals = (project.CreativeHandoffs ?? []).Where(handoff =>
                (row.AssignedOn is null || handoff.ApprovedOn >= row.AssignedOn)
                && (row.RemovedOn is null || handoff.ApprovedOn <= row.RemovedOn));
            var handoff = approvals.OrderBy(item => item.ApprovedOn).FirstOrDefault();
            var direction = handoff is null ? project.CreativeDirections?.LastOrDefault() :
                project.CreativeDirections?.FirstOrDefault(item => item.Id == handoff.DirectionId);
            var plan = project.AssignmentPlans?.FirstOrDefault(item =>
                item.PersonId == row.PersonId && item.Stage == row.Stage && item.AssignedAt == row.AssignedAt);
            return row with
            {
                HandoffOn = handoff?.ApprovedOn,
                SubmittedOn = row.Stage != TeamRole.Design && direction is not null
                    && (row.AssignedOn is null || direction.SubmittedOn >= row.AssignedOn)
                    && (row.RemovedOn is null || direction.SubmittedOn <= row.RemovedOn) ? direction.SubmittedOn : row.SubmittedOn,
                Plan = plan
            };
        }
    }

    internal static CapacityMember MeasureCapacity(TeamProfile profile, IEnumerable<CapacityAssignment> assignments,
        DateOnly from, DateOnly through)
    {
        var rows = assignments.Where(row => row.PersonId == profile.Id).ToArray();
        int leaveDays = CountLeaveDays(profile.Leave ?? [], from, through);
        int CountProjects(Func<CapacityAssignment, bool> test) =>
            rows.Where(test).Select(row => row.ProjectId).Distinct().Count();
        return new(profile, CountProjects(row => row.Active), CountProjects(_ => true),
            CountProjects(row => row.DeliveredOn is not null
                && (row.RemovedOn is null || row.DeliveredOn <= row.RemovedOn || row.Stage != TeamRole.Design && row.HandoffOn is not null)),
            leaveDays, CalendarDays(from, through));
    }

    private static int CountLeaveDays(TeamLeave[] leave, DateOnly from, DateOnly through)
    {
        int count = 0;
        DateOnly? accounted = null;
        foreach (var entry in leave.Where(entry => entry.Through >= from && entry.From <= through).OrderBy(entry => entry.From))
        {
            if (accounted is DateOnly previous && previous >= entry.Through)
                continue;
            var start = Max(entry.From, from);
            if (accounted is DateOnly last && last >= start)
                start = last.AddDays(1);
            accounted = Min(entry.Through, through);
            count += CalendarDays(start, accounted.Value);
            if (accounted == through)
                break;
        }
        return count;
    }

    private static int CalendarDays(DateOnly from, DateOnly through) => Math.Max(0, through.DayNumber - from.DayNumber + 1);

    private static DateOnly Min(DateOnly left, DateOnly right) => left <= right ? left : right;
    private static DateOnly Max(DateOnly left, DateOnly right) => left >= right ? left : right;
}
