using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace StudioHub;

public sealed record ProjectHold(DateOnly From, DateOnly Through, string Reason, string RecordedBy, DateTimeOffset RecordedAt);
public enum MonthlyReportKind { Pipeline, Team, Kpis, Intake, Delivery, Quotations, Invoices, Collections, Balances, Contracts, Outstanding, FinancialSummary }
public sealed record MonthlyReportFilter(MonthlyReportKind Kind, DateOnly Month, DateOnly Cutoff,
    string PersonId = "", string Agency = "", string Region = "", string ProjectType = "", string Status = "");
public sealed record MonthlyReportRow(string ProjectId, string[] Values, string GroupKey = "");
public sealed record ReportGroup(string Key, string Name, int[] Counts, string[] Rates)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Initial => NameBadge.Initial(Name);
    [System.Text.Json.Serialization.JsonIgnore] public string Tint => Name.Trim().ToUpperInvariant() switch
    {
        "BIGBUZZ" => "#B9EBDC", "TARGET" => "#E5DDFB", "CUBES" => "#FFDFBF",
        "DEAL" => "#D5E9FF", "TEB" => "#F8D9E6", _ => NameBadge.Tint(Name)
    };
}
public sealed record ReportOverview(string Headline, string Guide, string[] Columns, ReportGroup[] Groups);
public sealed record MonthlyReport(string[] Columns, MonthlyReportRow[] Rows, string[] Summary, string[] Definitions, ReportOverview? Overview = null);
public sealed record MonthlyReportSnapshot(Guid Id, MonthlyReportFilter Filter, MonthlyReport Report,
    DateTimeOffset GeneratedAt, string GeneratedBy, int FormulaVersion, string RevisionReason, Guid? Revises)
{
    public string Label => $"{Filter.Kind} · {Filter.Month:MMM yyyy} · {DemoStore.InCairo(GeneratedAt):dd MMM yyyy h:mm:ss tt}";
}

internal sealed partial class DemoStore
{
    private const int ReportFormulaVersion = 4;
    private string ReportsPath => filePath + ".reports.json";

    internal void RecordProjectHold(DemoAccount actor, string projectId, DateOnly from, DateOnly through, string reason)
    {
        if (!actor.Can(P.Holds))
            throw new ArgumentException("Only Admin can record a project hold.");
        var project = FinanceProject(projectId);
        if (from < project.Received || through < from || through > CairoToday() || string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Choose a completed hold within the project's dates and enter the reason.");
        Replace(project with { Holds = [.. project.Holds ?? [], new(from, through, reason.Trim(), actor.PersonId, DateTimeOffset.UtcNow)] });
    }

    internal static MonthlyReportKind[] ReportKinds(DemoAccount actor)
    {
        List<MonthlyReportKind> kinds = [];
        if (actor.Can(P.Reports))
            kinds.AddRange([MonthlyReportKind.Pipeline, MonthlyReportKind.Team, MonthlyReportKind.Kpis, MonthlyReportKind.Contracts]);
        if (actor.Can(P.FinanceReports))
            kinds.AddRange([MonthlyReportKind.Intake, MonthlyReportKind.Delivery, MonthlyReportKind.Quotations,
                MonthlyReportKind.Invoices, MonthlyReportKind.Collections, MonthlyReportKind.Balances,
                MonthlyReportKind.Outstanding, MonthlyReportKind.FinancialSummary]);
        return kinds.ToArray();
    }

    internal MonthlyReportSnapshot[] ReportSnapshots(DemoAccount actor) =>
        ReadReportSnapshots().Where(row => ReportKinds(actor).Contains(row.Filter.Kind)).Reverse().ToArray();

    private MonthlyReportSnapshot[] ReadReportSnapshots()
    {
        if (!File.Exists(ReportsPath))
            return [];
        using var file = File.OpenRead(ReportsPath);
        return JsonSerializer.Deserialize<MonthlyReportSnapshot[]>(file, JsonOptions) ?? [];
    }

    internal MonthlyReportSnapshot SaveReportSnapshot(DemoAccount actor, MonthlyReportFilter filter,
        MonthlyReport report, Guid? revises, string reason)
    {
        RequireReport(actor, filter);
        actor.Require(P.Snapshots);
        var all = ReadReportSnapshots();
        if (revises is Guid previous)
        {
            if (!all.Any(snapshot => snapshot.Id == previous && snapshot.Filter == filter))
                throw new ArgumentException("Choose a snapshot with matching report filters to revise.");
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Enter a reason for this revision.");
        }
        var created = new MonthlyReportSnapshot(Guid.NewGuid(), filter, report, DateTimeOffset.UtcNow,
            actor.PersonId, ReportFormulaVersion, reason.Trim(), revises);
        WriteData(ReportsPath, all.Append(created).ToArray());
        var earlier = all.FirstOrDefault(item => item.Id == revises);
        Audit($"Report saved · {filter.Kind} · {filter.Month:MMM yyyy}", actor.PersonId,
            [new("Revision reason", earlier?.RevisionReason, created.RevisionReason),
             .. Changes(earlier?.Report, created.Report, "Report")]);
        return created;
    }

    private static void RequireReport(DemoAccount actor, MonthlyReportFilter filter)
    {
        if (!ReportKinds(actor).Contains(filter.Kind))
            throw new ArgumentException("That report is unavailable for this role.");
        if (filter.Month.Day != 1 || filter.Cutoff < filter.Month || filter.Cutoff.Year != filter.Month.Year ||
            filter.Cutoff.Month != filter.Month.Month || filter.Cutoff > CairoToday())
            throw new ArgumentException("Choose a period and a cutoff in that month through today.");
    }

    internal MonthlyReport BuildMonthlyReport(DemoAccount actor, MonthlyReportFilter filter)
    {
        RequireReport(actor, filter);
        var assignments = CapacityAssignments().ToLookup(row => row.ProjectId);
        var projects = Projects.Where(project => project.Received <= filter.Cutoff &&
            (filter.Agency.Length == 0 || AgencyName(project).Equals(CanonicalAgency(filter.Agency), StringComparison.OrdinalIgnoreCase)) &&
            (filter.Region.Length == 0 || project.Region == filter.Region) &&
            (filter.ProjectType.Length == 0 || ProjectType(project) == filter.ProjectType) &&
            (filter.Status.Length == 0 || HistoricalStatus(project, assignments[project.Id], filter.Cutoff) == filter.Status) &&
            (filter.PersonId.Length == 0 || assignments[project.Id].Any(row => row.PersonId == filter.PersonId
                && (row.AssignedOn is null || row.AssignedOn <= filter.Cutoff)))).ToArray();
        return filter.Kind switch
        {
            MonthlyReportKind.Contracts => ContractReport(projects, filter),
            MonthlyReportKind.Team => WithMonthlyReviews(TeamReport(projects, assignments, filter), filter),
            MonthlyReportKind.Pipeline => WithMonthlyReviews(PipelineReport(projects, assignments, filter), filter),
            MonthlyReportKind.Kpis => PipelineReport(projects, assignments, filter),
            _ => FinanceReport(projects, filter)
        };
    }

    private MonthlyReport ContractReport(Project[] projects, MonthlyReportFilter filter)
    {
        var contractsById = Contracts.ToDictionary(contract => contract.Id);
        var items = projects.Where(project => project.DeliveredOn is null || project.DeliveredOn >= filter.Month)
            .Select(project =>
            {
                var agency = AgencyName(project);
                var contract = project.ContractId is Guid id ? contractsById.GetValueOrDefault(id) : null;
                string contractName = contract is null
                    ? project.ContractId is null ? "No contract linked" : "Contract unavailable"
                    : contract.Archived ? $"{contract.Name} (archived)" : contract.Name;
                return new
                {
                    project, agency = contract?.Agency ?? agency, contractName,
                    key = project.ContractId?.ToString() ?? $"unlinked:{agency}",
                    received = InPeriod(project.Received, filter),
                    delivered = InPeriod(project.DeliveredOn, filter),
                    open = project.DeliveredOn is null || project.DeliveredOn > filter.Cutoff
                };
            }).ToArray();
        var groups = items.GroupBy(item => item.key, StringComparer.OrdinalIgnoreCase).Select(group =>
        {
            var first = group.First();
            return new ReportGroup(group.Key, $"{first.agency} · {first.contractName}",
                [group.Count(item => item.received), group.Count(item => !item.received),
                 group.Count(item => item.delivered), group.Count(item => item.open)], []);
        }).OrderByDescending(group => group.Counts[0]).ThenBy(group => group.Name).ToArray();

        var rows = items.OrderByDescending(item => item.project.Received).Select(item =>
            new MonthlyReportRow(item.project.Id,
                [item.project.Id, item.project.Title, item.agency, item.contractName, Iso(item.project.Received),
                 Mark(item.received), Mark(!item.received), item.delivered ? Iso(item.project.DeliveredOn) : "", Mark(item.open)],
                item.key)).ToArray();
        var overview = new ReportOverview($"{items.Count(item => item.received)} new projects   ·   {items.Count(item => item.delivered)} delivered",
            "New projects are counted by received date. Use Agency / client to see all contracts for one agency.",
            ["Agency / contract", "New projects", "Carried over", "Delivered", "Still open"], groups);
        return new(["Project ID", "Project", "Agency", "Contract", "Received", "New", "Carried over", "Delivered in period", "Still open"],
            rows, groups.Select(group => $"{group.Name} · {group.Counts[0]} new · {group.Counts[1]} carried over · {group.Counts[2]} delivered · {group.Counts[3]} still open").ToArray(),
            ["Each project is counted once using its currently linked contract. Reports show contracts with work in the period.",
             "Saved snapshots preserve the contract labels and figures at the time of saving."], overview);
    }

    internal static string AgencyName(Project project) => string.IsNullOrWhiteSpace(project.Client) ? "Unspecified" : CanonicalAgency(project.Client);
    private static string ProjectType(Project project) => project.IsFreelance switch { true => "Freelance", false => "Studio", _ => "Unspecified" };
    private static bool InPeriod(DateOnly? date, MonthlyReportFilter filter) => date >= filter.Month && date <= filter.Cutoff;
    private static string Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private static string Money(decimal? amount) => amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
    private static string Mark(bool value) => value ? "Yes" : "";

    internal static IEnumerable<ProjectHold> HoldsThrough(Project project, DateOnly cutoff)
    {
        foreach (var hold in project.Holds ?? []) yield return hold;
        var history = project.StageHistory ?? [];
        for (int i = 0; i < history.Length; i++)
        {
            var change = history[i];
            if (change.Day > cutoff || change.Lane != HoldLane) continue;
            var end = i + 1 < history.Length && history[i + 1].Day <= cutoff ? history[i + 1].Day : cutoff;
            if (project.DeliveredOn is DateOnly delivery && delivery < end) end = delivery;
            if (end >= change.Day)
                yield return new ProjectHold(change.Day, end, "Agenda hold", change.Actor, change.At);
        }
    }

    private static string HistoricalStatus(Project project, IEnumerable<CapacityAssignment> assignments, DateOnly cutoff) =>
        project.StageHistory?.LastOrDefault(change => change.Day <= cutoff)?.Lane == CompletedLane ? CompletedLane
        : project.DeliveredOn <= cutoff ? project.AgendaStage == null ? "Delivered" : CompletedLane
        : project.StageHistory?.LastOrDefault(change => change.Day <= cutoff)?.Lane is string lane ? Project.StageLabel(lane)
        : assignments.Any(row => row.Stage == TeamRole.Design && row.AssignedOn <= cutoff && (row.RemovedOn is null || row.RemovedOn > cutoff)) ? "Assigned"
        : assignments.Any(row => row.Stage == TeamRole.Creative && row.AssignedOn <= cutoff && (row.RemovedOn is null || row.RemovedOn > cutoff)) ? "Creative"
        : "Received";

    private static MonthlyReport PipelineReport(Project[] projects, ILookup<string, CapacityAssignment> assignments, MonthlyReportFilter filter)
    {
        var month = filter.Month;
        var cutoff = filter.Cutoff;
        var items = projects.Where(project => project.DeliveredOn is null || project.DeliveredOn >= month).Select(project =>
        {
            bool delivered = InPeriod(project.DeliveredOn, filter);
            bool opening = project.Received < month;
            bool active = project.DeliveredOn is null || project.DeliveredOn > cutoff;
            var end = delivered ? project.DeliveredOn!.Value : cutoff;
            var history = (project.DesignAssignmentHistory ?? []).Where(change =>
                DateOnly.FromDateTime(InCairo(change.At).DateTime) <= end).LastOrDefault();
            var original = project.InitialDeadline ?? project.PriorDesignTeam?.Due;
            var agreed = history is not null ? history.Due : project.DesignAssignmentHistory is { Length: > 0 }
                ? project.PriorDesignTeam?.Due : project.Due;
            var holds = HoldsThrough(project, end).Where(hold => hold.From <= end && hold.Through >= project.Received).ToArray();
            int holdDays = holds.SelectMany(hold => Enumerable.Range(Math.Max(project.Received.DayNumber, hold.From.DayNumber),
                Math.Min(end.DayNumber, hold.Through.DayNumber) - Math.Max(project.Received.DayNumber, hold.From.DayNumber) + 1)).Distinct().Count();
            int elapsed = end.DayNumber - project.Received.DayNumber;
            return new
            {
                project, opening, active, delivered, original, agreed, holds, holdDays, elapsed,
                status = HistoricalStatus(project, assignments[project.Id], cutoff),
                revisions = (project.FinalSubmissions ?? []).Count(row => row.Decision == ReviewDecision.ChangesRequested && InPeriod(row.ReviewedOn, filter))
                    + (project.Checkups ?? []).Count(row => row.Decision == ReviewDecision.ChangesRequested && InPeriod(row.ReviewedOn, filter))
                    + (project.CreativeDirections ?? []).Count(row => row.Decision == ReviewDecision.ChangesRequested && InPeriod(row.ReviewedOn, filter))
            };
        }).ToArray();
        var deliveries = items.Where(row => row.delivered).ToArray();
        var summary = new List<string>
        {
            $"Studio · {items.Count(row => row.opening)} opening · {items.Count(row => !row.opening)} received · {deliveries.Length} delivered · {items.Count(row => row.active)} closing",
            deliveries.Length == 0 ? "Average turnaround · N/A (no deliveries)" : $"Average turnaround · {deliveries.Average(row => row.elapsed):0.0} elapsed days · {deliveries.Average(row => Math.Max(0, row.elapsed - row.holdDays)):0.0} active days",
            $"Changes-requested review cycles · {items.Sum(row => row.revisions)}"
        };
        var agencies = items.GroupBy(row => AgencyName(row.project), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count(row => !row.opening)).ThenBy(group => group.Key).ToArray();
        bool timing = filter.Kind == MonthlyReportKind.Kpis;
        var groups = agencies.Select(group =>
        {
            var completed = group.Where(row => row.delivered).ToArray();
            return timing
                ? new ReportGroup(group.Key, group.Key, [completed.Length, group.Sum(row => row.revisions)],
                    [completed.Length == 0 ? "—" : $"{completed.Average(row => Math.Max(0, row.elapsed - row.holdDays)):0.0}"])
                : new ReportGroup(group.Key, group.Key, [group.Count(row => !row.opening), group.Count(row => row.opening),
                    completed.Length, group.Count(row => row.active)], []);
        }).ToArray();
        var overview = timing
            ? new ReportOverview($"{deliveries.Length} delivered   ·   {items.Sum(row => row.revisions)} change requests",
                "Average active days exclude holds.",
                ["Agency / client", "Delivered", "Change requests", "Avg. active days"], groups)
            : new ReportOverview($"{items.Count(row => !row.opening)} new projects   ·   {deliveries.Length} delivered   ·   {items.Count(row => row.active)} open",
                "New counts projects received this month. Carried over counts earlier work still open at the start of the month.",
                ["Agency / client", "New projects", "Carried over", "Delivered", "Still open"], groups);
        summary.AddRange(agencies
            .Select(group => $"{group.Key} · {group.Count(row => row.opening)} opening · {group.Count(row => !row.opening)} received · {group.Count(row => row.delivered)} delivered · {group.Count(row => row.active)} closing"));
        return new(["Project ID", "Project", "Agency", "Region", "Type", "Status at cutoff", "Received", "Opening", "New", "Delivered in period",
            "Closing", "Original deadline", "Deadline at cutoff or delivery", "Hold days", "Recorded holds", "Review cycles", "Elapsed days", "Active days"],
            items.Select(row => new MonthlyReportRow(row.project.Id, [row.project.Id, row.project.Title, row.project.ClientLabel, row.project.Region,
                ProjectType(row.project), row.status, Iso(row.project.Received), Mark(row.opening), Mark(!row.opening),
                row.delivered ? Iso(row.project.DeliveredOn) : "", Mark(row.active), Iso(row.original), Iso(row.agreed),
                row.holdDays.ToString(), string.Join(" | ", row.holds.Select(hold => $"{Iso(hold.From)} to {Iso(hold.Through)} {hold.Reason}")),
                row.revisions.ToString(), row.elapsed.ToString(), Math.Max(0, row.elapsed - row.holdDays).ToString()], AgencyName(row.project))).ToArray(),
            summary.ToArray(),
            ["Each project counts once. Opening work was received before the month and was open at month start.",
             "Active turnaround excludes recorded hold days.",
             "Cancellation counts require a recorded cancellation workflow. Project holds here are dated reporting records."], overview);
    }

    private MonthlyReport TeamReport(Project[] projects, ILookup<string, CapacityAssignment> assignments, MonthlyReportFilter filter)
    {
        var rows = projects.SelectMany(project => assignments[project.Id]
            .Where(row => (filter.PersonId.Length == 0 || row.PersonId == filter.PersonId) &&
                (row.AssignedOn is null || row.AssignedOn <= filter.Cutoff) &&
                (row.RemovedOn is null || row.RemovedOn >= filter.Month) &&
                (row.FinishedOn is null || row.FinishedOn >= filter.Month))
            .Select(row => new
            {
                project, row, name = Team.FirstOrDefault(person => person.Id == row.PersonId)?.Name ?? DemoAccount.PersonName(row.PersonId),
                active = (row.RemovedOn is null || row.RemovedOn > filter.Cutoff) && (row.FinishedOn is null || row.FinishedOn > filter.Cutoff),
                leadDelivered = row.Stage == TeamRole.Design && InPeriod(row.DeliveredOn, filter)
                    && row.PersonId == DesignLeadAtDelivery(project)
                    && (row.RemovedOn is null || row.RemovedOn > row.DeliveredOn)
            })).ToArray();
        var groups = rows.GroupBy(item => (item.row.PersonId, item.name)).OrderBy(group => group.Key.name).Select(group =>
        {
            var leads = group.Where(item => item.leadDelivered).DistinctBy(item => item.project.Id).ToArray();
            return new ReportGroup(group.Key.PersonId, group.Key.name,
                [group.DistinctBy(item => item.project.Id).Count(),
                 group.Where(item => InPeriod(item.row.AssignedOn, filter)).DistinctBy(item => item.project.Id).Count(),
                 group.Where(item => item.active).DistinctBy(item => item.project.Id).Count(),
                 group.Where(item => item.row.Stage != TeamRole.Design && InPeriod(item.row.HandoffOn, filter)
                     && (item.row.RemovedOn is null || item.row.RemovedOn > item.row.HandoffOn)).DistinctBy(item => item.project.Id).Count(),
                 leads.Length],
                []);
        }).ToArray();
        var overview = new ReportOverview($"{groups.Length} team members   ·   {rows.DistinctBy(item => item.project.Id).Count()} distinct projects",
            "Shared work counts once per person. Handoffs include creative staff and reviewers.",
            ["Team member", "Projects", "New assignments", "Active", "Handoffs", "Lead deliveries"], groups);
        return new(["Person", "Project ID", "Project", "Agency", "Role", "Assigned", "Original deadline", "Assignment deadline", "Submitted",
            "Handoff", "Delivered", "Reassigned", "Active at cutoff", "Lead delivery", "Package", "Review and client context"],
            rows.Select(item => new MonthlyReportRow(item.project.Id, [item.name, item.project.Id, item.project.Title, item.project.ClientLabel,
                item.row.AssignmentRole, Iso(item.row.AssignedOn), Iso(item.project.InitialDeadline), Iso(item.row.Due),
                InPeriod(item.row.SubmittedOn, filter) ? Iso(item.row.SubmittedOn) : "", InPeriod(item.row.HandoffOn, filter) ? Iso(item.row.HandoffOn) : "",
                InPeriod(item.row.DeliveredOn, filter) ? Iso(item.row.DeliveredOn) : "", InPeriod(item.row.RemovedOn, filter) ? Iso(item.row.RemovedOn) : "",
                Mark(item.active), Mark(item.leadDelivered), item.row.WorkPackage,
                string.Join(" | ", (item.project.FinalSubmissions ?? []).Where(row => InPeriod(row.ReviewedOn, filter))
                    .Select(row => $"Final v{row.Version} {row.Status} {row.ReviewComment}")
                    .Concat((item.project.ClientFeedback ?? []).Where(row => InPeriod(row.RecordedOn, filter)).Select(row => $"Client {row.Title} · {row.Comments}"))
                    .Concat((item.project.Updates ?? []).Where(row => InPeriod(DateOnly.FromDateTime(InCairo(row.PostedAt).DateTime), filter)).Select(row => $"Scope change {row.Title}"))
                    .Concat(HoldsThrough(item.project, filter.Cutoff).Where(hold => hold.From <= filter.Cutoff && hold.Through >= filter.Month).Select(hold => hold.Reason)))], item.row.PersonId)).ToArray(),
            groups.Select(group => $"{group.Name} · {group.Counts[0]} participated · {group.Counts[1]} newly assigned · " +
                $"{group.Counts[2]} active · {group.Counts[3]} handoffs · {group.Counts[4]} lead deliveries").ToArray(),
            ["Participation counts distinct projects per person. Lead delivery is credited to the design lead on the delivery record.",
             "Blank dates reflect unavailable history or events outside the period. Agency totals deduplicate shared projects."], overview);
    }

    private string? DesignLeadAtDelivery(Project project)
    {
        if (project.DeliveredOn is not DateOnly delivery)
            return null;
        var history = project.DesignAssignmentHistory ?? [];
        var assignment = history.LastOrDefault(change => DateOnly.FromDateTime(InCairo(change.At).DateTime) <= delivery);
        if (assignment is not null)
            return assignment.LeadId;
        string? lead = history.Length == 0 ? project.Lead : project.PriorDesignTeam?.Lead;
        return string.IsNullOrEmpty(lead) ? null : DesignPersonId(lead);
    }

    private sealed record FinanceReportItem(Project Project, DateOnly? Date, string Type, string Reference,
        string Currency, decimal? Total, decimal? Paid, decimal? Credit, decimal? Balance, string Status);

    private static MonthlyReport FinanceReport(Project[] projects, MonthlyReportFilter filter)
    {
        if (filter.Kind == MonthlyReportKind.FinancialSummary)
            return FinancialSummary(projects, filter);
        var rows = projects.SelectMany(project => FinanceReportItems(project, filter)).ToArray();
        var totals = rows.GroupBy(row => (row.Currency, Kind: filter.Kind == MonthlyReportKind.Quotations ? row.Type : ""))
            .OrderBy(group => group.Key.Currency).ThenBy(group => group.Key.Kind).Select(group =>
        {
            string Sum(Func<FinanceReportItem, decimal?> select) => group.Any(row => select(row).HasValue) ? Money(group.Sum(select)) : "—";
            string label = group.Key.Kind.Length == 0 ? group.Key.Currency : $"{group.Key.Currency} {group.Key.Kind}";
            return $"{label} · {group.Count()} rows · amount {Sum(row => row.Total)} · cash {Sum(row => row.Paid)} · credits {Sum(row => row.Credit)} · balance {Sum(row => row.Balance)}";
        }).ToArray();
        return new(["Project ID", "Project", "Agency", "Date", "Record", "Reference", "Currency", "Amount", "Cash", "Credits", "Balance", "Status"],
            rows.Select(row => new MonthlyReportRow(row.Project.Id, [row.Project.Id, row.Project.Title, row.Project.ClientLabel, Iso(row.Date),
                row.Type, row.Reference, row.Currency, Money(row.Total), Money(row.Paid), Money(row.Credit), Money(row.Balance), row.Status])).ToArray(),
            totals, ["Quotation totals use the latest eligible version per project, or the accepted version if one was active at cutoff.",
                "Collections use transaction dates. Undated opening balances appear in project balances and never in collections.",
                "Credits reduce the balance and leave cash totals unchanged. Voids are recorded with their actual correction date."]);
    }

    private static MonthlyReport FinancialSummary(Project[] projects, MonthlyReportFilter filter)
    {
        var rows = projects.Where(p => p.EffectiveCurrency != null).GroupBy(p => p.EffectiveCurrency!)
            .OrderBy(g => g.Key).Select(group =>
            {
                FinanceReportItem[] Items(MonthlyReportKind kind) =>
                    group.SelectMany(p => FinanceReportItems(p, filter with { Kind = kind })).ToArray();
                var invoices = Items(MonthlyReportKind.Invoices);
                var collections = Items(MonthlyReportKind.Collections);
                var balances = Items(MonthlyReportKind.Balances);
                return new MonthlyReportRow("", [group.Key, Money(invoices.Sum(r => r.Total)),
                    Money(collections.Sum(r => r.Paid)), Money(collections.Sum(r => r.Credit)),
                    Money(balances.Where(r => r.Balance > 0).Sum(r => r.Balance)),
                    balances.Count(r => r.Total == null).ToString(CultureInfo.InvariantCulture)]);
            }).ToArray();
        return new(["Currency", "Invoiced", "Cash", "Credits", "Outstanding", "Missing fees"], rows, [],
            ["Invoiced, cash and credits cover the selected period. Outstanding includes positive project balances through the cutoff. Projects with an unknown fee are counted separately."]);
    }

    private static IEnumerable<FinanceReportItem> FinanceReportItems(Project project, MonthlyReportFilter filter)
    {
        var finance = project.Finance;
        var cutoff = filter.Cutoff;
        string currency = project.EffectiveCurrency ?? "—";
        if ((filter.Kind == MonthlyReportKind.Intake && InPeriod(project.Received, filter)) ||
            (filter.Kind == MonthlyReportKind.Delivery && InPeriod(project.DeliveredOn, filter)) ||
            (filter.Kind is MonthlyReportKind.Balances or MonthlyReportKind.Outstanding && project.EffectiveCurrency is not null))
        {
            var (fee, paid, credits) = project.FinanceTotalsThrough(cutoff);
            if (filter.Kind == MonthlyReportKind.Outstanding && !(fee - paid - credits > 0)) yield break;
            decimal opening = finance?.OpeningPaid ?? project.PaidAmount ?? 0m;
            yield return new(project, filter.Kind == MonthlyReportKind.Delivery ? project.DeliveredOn : project.Received,
                filter.Kind.ToString(), opening == 0m ? "" : $"Undated opening payment {Money(opening)}", currency, fee, paid, credits, fee - paid - credits,
                fee.HasValue ? "Recorded" : "Fee missing");
        }
        if (finance is null)
            yield break;
        if (filter.Kind == MonthlyReportKind.Quotations)
        {
            var candidates = finance.Quotations.Where(quote => quote.Date <= cutoff).ToArray();
            var accepted = candidates.LastOrDefault(quote => quote.StatusThrough(cutoff) == QuotationStatus.Accepted);
            var issued = candidates.Where(quote => quote.History.Any(change => change.Status == QuotationStatus.Issued && InPeriod(change.Date, filter)))
                .OrderBy(quote => quote.History.Last(change => change.Status == QuotationStatus.Issued).Date)
                .ThenBy(quote => quote.History.Last(change => change.Status == QuotationStatus.Issued).RecordedAt)
                .ThenBy(quote => quote.Version).LastOrDefault();
            if (issued is not null)
                yield return new(project, issued.History.Last(change => change.Status == QuotationStatus.Issued).Date, "Issued quotation",
                    $"{issued.Number} v{issued.Version}", currency, issued.Total, null, null, null, issued.StatusThrough(cutoff)?.ToString() ?? "");
            if (accepted?.History.LastOrDefault(change => change.Status == QuotationStatus.Accepted) is { } acceptedChange && InPeriod(acceptedChange.Date, filter))
                yield return new(project, acceptedChange.Date, "Accepted work", $"{accepted.Number} v{accepted.Version}",
                    currency, accepted.Total, null, null, null, "Accepted");
        }
        if (filter.Kind == MonthlyReportKind.Invoices)
            foreach (var invoice in finance.Invoices.Where(invoice => InPeriod(invoice.Date, filter)))
            {
                var applied = finance.Payments.Where(entry => entry.InvoiceId == invoice.Id && entry.Date <= cutoff
                    && (entry.Void is null || entry.Void.Date > cutoff)).ToArray();
                decimal paid = applied.Sum(entry => entry.Cash);
                decimal credits = applied.Sum(entry => entry.Credit);
                if (invoice.Share != null)
                    (_, paid, credits) = project.FinanceTotalsThrough(cutoff);
                bool voided = invoice.Void?.Date <= cutoff;
                yield return new(project, invoice.Date, "Invoice", invoice.Number, currency, voided ? null : invoice.Amount,
                    voided ? null : paid, voided ? null : credits, voided ? null : invoice.Amount - paid - credits,
                    voided ? $"Voided {Iso(invoice.Void!.Date)}" : paid + credits >= invoice.Amount ? "Settled" :
                        invoice.Due < cutoff ? "Overdue" : "Open");
            }
        if (filter.Kind == MonthlyReportKind.Collections)
            foreach (var payment in finance.Payments)
            {
                if (InPeriod(payment.Date, filter))
                    yield return new(project, payment.Date, payment.Kind.ToString(), payment.Reference, currency, null,
                        payment.Cash, payment.Credit, null, payment.Void?.Date <= cutoff ? "Corrected" : "Recorded");
                if (payment.Void is { } correction && InPeriod(correction.Date, filter))
                    yield return new(project, correction.Date, "Correction", payment.Reference, currency, null,
                        -payment.Cash, -payment.Credit, null, correction.Reason);
            }
    }

    internal static void WriteMonthlyReportCsv(string path, MonthlyReportFilter filter, MonthlyReport report)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        void Write(IEnumerable<string> fields) => writer.WriteLine(string.Join(",", fields.Select(AccountingCsv.Text)));
        Write([filter.Kind.ToString(), "Month", Iso(filter.Month), "Cutoff", Iso(filter.Cutoff)]);
        Write(["Person ID", filter.PersonId, "Agency", filter.Agency, "Region", filter.Region,
            "Project type", filter.ProjectType, "Status", filter.Status]);
        if (report.Overview is { } overview)
        {
            Write(overview.Columns);
            foreach (var group in overview.Groups)
                Write([group.Name, .. group.Counts.Select(count => count.ToString(CultureInfo.InvariantCulture)), .. group.Rates]);
            writer.WriteLine();
        }
        Write(report.Columns);
        var numeric = new HashSet<string>(["Invoiced", "Outstanding", "Missing fees", "Amount", "Cash", "Credits", "Balance", "Hold days", "Review cycles", "Elapsed days", "Active days"]);
        foreach (var row in report.Rows)
            writer.WriteLine(string.Join(",", row.Values.Select((value, index) =>
                numeric.Contains(report.Columns[index]) && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var amount)
                    ? amount.ToString(CultureInfo.InvariantCulture) : AccountingCsv.Text(value))));
        writer.WriteLine();
        foreach (var line in report.Summary.Concat(report.Definitions))
            Write([line]);
    }
}
