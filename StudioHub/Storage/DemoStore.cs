using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;



[JsonConverter(typeof(JsonStringEnumConverter<ReviewDecision>))]
public enum ReviewDecision
{
    Approved,
    ChangesRequested
}

internal static class ReviewStatus
{
    internal static string Label(ReviewDecision? decision, string pending) => decision switch
    {
        ReviewDecision.Approved => "Approved",
        ReviewDecision.ChangesRequested => "Changes requested",
        _ => pending
    };
}

public sealed record ReviewNoticeState(DateTimeOffset CreatedAt, bool IsRead = false);

[JsonConverter(typeof(JsonStringEnumConverter<ProjectNoticeKind>))]
public enum ProjectNoticeKind
{
    Assigned, DeadlineChanged, CheckupReminder, CheckupSubmitted, CheckupReviewed,
    CheckpointScheduled, CheckpointChanged, CheckpointDue, CheckpointOverdue, ClientFeedbackRequested,
    CreativeAssigned, CreativeScheduleChanged, CreativeSubmitted, CreativeReviewed, CreativeHandoffReleased, ProjectUpdatePosted, Meeting,
    FeesReady, BriefVersionConfirmed
}

public sealed record ProjectNotice(Guid Id, ProjectNoticeKind Kind, string? Designer, string Message,
    DateTimeOffset CreatedAt, bool IsRead = false, int? Version = null, string? Comments = null,
    Guid? CheckpointId = null, DateOnly? CheckpointDue = null, Guid? ClientFeedbackId = null,
    string? RecipientPersonId = null, string? RecipientRole = null, Guid? ProjectUpdateId = null,
    Guid? MeetingId = null, Guid? MeetingActionId = null, Guid? BriefVersionId = null);

public sealed record FinalSubmission(int Version, string Designer, DateOnly SubmittedOn, BriefAttachment[] Files,
    DateOnly? ReviewedOn = null, ReviewDecision? Decision = null, string? ReviewComment = null,
    ReviewNoticeState? AdminNotice = null, ReviewNoticeState? DesignerNotice = null, int? BriefVersion = null)
{
    public string Status => ReviewStatus.Label(Decision, ReviewedOn.HasValue ? "Reviewed" : "Pending review");
    public string BriefVersionLabel => BriefVersion.HasValue ? $"Brief v{BriefVersion.Value}" : "Legacy";
    public string Label => BriefVersion.HasValue
        ? $"Version {Version}  ·  {BriefVersionLabel}  ·  {Designer}  ·  {SubmittedOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}  ·  {Status}"
        : $"Version {Version}  ·  {Designer}  ·  {SubmittedOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}  ·  {Status}";
}

public sealed partial record Project(
    string Id,
    string Title,
    string Client,
    string Region,
    string Brief,
    string MissingDetails,
    DateOnly Received,
    BriefAttachment[] Attachments,
    string? Lead = null,
    string[]? Contributors = null,
    DateOnly? Due = null,
    string? AssignmentReason = null,
    DateOnly? InitialDeadline = null,
    DateOnly? AssignedOn = null,
    DateOnly? DeliveredOn = null,
    decimal? Fee = null,
    string? FeeCurrency = null,
    bool? IsFreelance = null,
    decimal? PaidAmount = null,
    FinalSubmission[]? FinalSubmissions = null,
    ProjectNotice[]? Notices = null,
    ProjectCheckup[]? Checkups = null,
    string? BriefSummary = null,
    DateOnly? SuggestedDeadline = null,
    ScheduledCheckup[]? Checkpoints = null,
    ClientFeedbackRound[]? ClientFeedback = null,
    CreativeRouting? Routing = null,
    CreativeDirection[]? CreativeDirections = null,
    CreativeHandoff[]? CreativeHandoffs = null,
    RoutingChange[]? RoutingHistory = null,
    DesignAssignmentChange[]? DesignAssignmentHistory = null,
    bool BriefSummaryPending = false,
    ProjectUpdate[]? Updates = null,
    AssignmentPlan[]? AssignmentPlans = null,
    LegacyDesignTeam? PriorDesignTeam = null,
    AssignmentAdvice[]? AdviserHistory = null,
    BriefAnalysis? Analysis = null, StudioMeeting[]? Meetings = null,
    BriefVersion[]? BriefVersions = null,
    ProjectMemoryItem[]? MemoryItems = null,
    bool ReviewFlaggedForScopeChange = false,
    string? ScopeChangeReviewReason = null,
    ProjectFinance? Finance = null,
    ProjectHold[]? Holds = null,
    Guid? ContractId = null,
    string? FinalReviewerId = null, bool ArchivedDemo = false, Dictionary<string, string>? BoardPositions = null,
    ProjectStageChange[]? StageHistory = null, bool BriefSummaryProvisional = false, DateTimeOffset? DeletedAt = null, ProposalApproval? Approval = null)
{
    [JsonInclude] internal PreparedArabic? ArabicBrief { get; init; }
    [JsonInclude] internal PreparedArabic? ArabicHighlights { get; init; }
    [JsonIgnore] public string CurrentBriefTitle => LatestConfirmedBriefVersion is { } version
        ? $"Current brief v{version.Version} · Confirmed" : "Current brief";
    [JsonIgnore]
    public BriefVersion? LatestConfirmedBriefVersion =>
        BriefVersions?.Where(v => v.Status == BriefVersionStatus.Confirmed).MaxBy(v => v.Version);

    // The delivery day is day one. Keep history available for search, reports and billing.
    internal bool InDefaultProjectView(DateOnly today) =>
        DeliveredOn is not DateOnly delivered || today.DayNumber - delivered.DayNumber < 7;

    [JsonIgnore] public string? AgendaStage => StageHistory?.LastOrDefault()?.Lane;
    [JsonIgnore] public bool CompletedByAdmin => AgendaStage == DemoStore.CompletedLane && DeliveredOn != null;
    public string Status => DeliveredOn != null && AgendaStage != null ? DemoStore.CompletedLane : DeliveredOn is not null ? "Delivered"
        : AgendaStage is { } lane ? StageLabel(lane)
        : EffectiveRoute == ProductionRoute.CreativeFirst && !DesignReleased ? "Creative"
        : Lead is null ? "Received" : "Assigned";
    internal static string StageLabel(string lane) => lane == DemoStore.ProjectsLane ? "In progress" : lane;
    public string ClientLabel => string.IsNullOrWhiteSpace(Client) ? "—" : Client;
    public string LeadLabel => string.IsNullOrWhiteSpace(Lead) ? "Unassigned" : Lead;
    [JsonIgnore] public string LeadInitial => NameBadge.Initial(Lead);
    [JsonIgnore] public string LeadTint => NameBadge.Tint(Lead);
    public string DueLabel => Due == null && AgendaStage == DemoStore.HoldLane ? "No deadline" : FormatDate(Due);
    public string InitialDeadlineLabel => FormatDate(InitialDeadline ?? Due);
    public DateOnly? SubmittedOn => FinalSubmissions?.LastOrDefault()?.SubmittedOn;
    public string SubmittedOnLabel => FormatDate(SubmittedOn);
    public string DeliveredOnLabel => FormatDate(DeliveredOn);
    public string ReceivedLabel => FormatDate(Received);
    public decimal? RemainingAmount => EffectiveFee - EffectivePaid - EffectiveCredits;
    public string FeeLabel => FormatMoney(EffectiveFee);
    public string PaidLabel => FormatMoney(EffectiveFee is null && EffectivePaid == 0m ? null : EffectivePaid);
    public string RemainingLabel => FormatMoney(RemainingAmount);
    public string FreelanceLabel => IsFreelance switch { true => "Yes", false => "No", null => "—" };
    public string TeamLabel => Contributors is { Length: > 0 } ? string.Join(", ", Contributors) : "—";
    public string FinalReviewLabel => FinalSubmissions?.LastOrDefault()?.Status ?? "—";

    public bool IsAssignedTo(string designer) =>
        Lead == designer || Contributors?.Contains(designer) == true;

    public ProductionRoute EffectiveRoute => Routing?.Route ?? (Lead is null ? ProductionRoute.Undecided : ProductionRoute.DirectToDesigner);
    public string RouteLabel => EffectiveRoute switch
    {
        ProductionRoute.CreativeFirst => "Creative first",
        ProductionRoute.DirectToDesigner => "Direct to designer",
        _ => "Undecided"
    };
    public CreativeHandoff? ApprovedHandoff => CreativeHandoffs?.MaxBy(item => item.Version);
    public CreativeDirection? ApprovedCreativeDirection => EffectiveRoute == ProductionRoute.CreativeFirst && ApprovedHandoff is CreativeHandoff handoff
        ? CreativeDirections?.FirstOrDefault(item => item.Id == handoff.DirectionId) : null;
    public bool DesignReleased => DeliveredOn.HasValue || EffectiveRoute != ProductionRoute.CreativeFirst || ApprovedHandoff is not null;
    public bool IsDesignAvailableTo(string designer) => DesignReleased && IsAssignedTo(designer);
    [JsonIgnore]
    public bool BriefIsShared => Lead is not null || AssignedOn is not null || DeliveredOn is not null
        || DesignAssignmentHistory is { Length: > 0 } || CreativeDirections is { Length: > 0 }
        || HasCreativeRecipients(Routing) || RoutingHistory?.Any(change => HasCreativeRecipients(change.To)) == true;

    private static bool HasCreativeRecipients(CreativeRouting? routing) =>
        routing is { Route: ProductionRoute.CreativeFirst }
        && (routing.LeadId is not null || routing.ContributorIds.Length > 0 || routing.ReviewerIds.Length > 0);

    public string RoleFor(string designer) => Lead == designer ? "Lead" : "Contributor";
    public override string ToString() => $"{Id}  ·  {Title}";
    internal static string FormatDate(DateOnly? date) => date?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "—";
    private string FormatMoney(decimal? amount) => amount is decimal value
        ? $"{FeeCurrency} {value.ToString("#,0.00", CultureInfo.InvariantCulture)}" : "—";
}

public sealed record CurrencyTotals(string Currency, decimal Fees, decimal Paid, decimal Credits = 0m)
{
    public decimal Remaining => Fees - Paid - Credits;

    internal static IEnumerable<CurrencyTotals> Calculate(IEnumerable<Project> projects) =>
        projects.Where(project => project.EffectiveFee.HasValue || project.EffectivePaid != 0m || project.EffectiveCredits != 0m)
            .GroupBy(project => project.EffectiveCurrency ?? "—")
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new CurrencyTotals(group.Key, group.Sum(project => project.EffectiveFee.GetValueOrDefault()),
                group.Sum(project => project.EffectivePaid), group.Sum(project => project.EffectiveCredits)));
}

internal sealed partial class DemoStore : IDisposable
{
    internal static readonly string[] Regions = ["Egypt", "KSA", "Qatar", "UAE", "Other"];
    internal const int AttachmentLimit = 10 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");
    private readonly string filePath;
    private readonly FileStream lockFile;
    private readonly JsonSerializerOptions projectJsonOptions;

    internal static string DefaultPath => Environment.GetEnvironmentVariable("STUDIO_HUB_DEMO_DATA") is { Length: > 0 } overridePath
        ? Path.GetFullPath(overridePath)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StudioHubDemo", "projects.json");

    internal IReadOnlyList<Project> Projects { get; private set; }

    internal DemoStore(string filePath)
    {
        this.filePath = filePath;
        projectJsonOptions = new JsonSerializerOptions(JsonOptions);
        projectJsonOptions.Converters.Add(new BriefAttachmentJsonConverter(new AttachmentBlobStore(filePath)));
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        lockFile = File.Open(filePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(filePath))
            {
                using var data = File.OpenRead(filePath);
                Projects = JsonSerializer.Deserialize<List<Project>>(data, projectJsonOptions)
                    ?? throw new InvalidDataException("The demo data file is empty.");
            }
            else
            {
                Projects = SampleProjects();
            }
            archived = Projects.Where(p => p.ArchivedDemo || p.DeletedAt != null).ToArray();
            Projects = Projects.Where(p => !p.ArchivedDemo && p.DeletedAt == null).Select(RecoverSharedSummary).ToArray();
            LoadSettings();
            LoadAccess();
            LoadTeam();
            if (!File.Exists(filePath))
                Projects = Projects.Select(project => project.Lead != null && !IsActiveDesigner(project.Lead)
                    ? project with { Lead = null, Contributors = [], AssignedOn = null, AssignmentReason = null }
                    : project).ToArray();
            LoadAdviserRules();
            LoadAttendance();
            Audit("Workspace opened");
        }
        catch
        {
            lockFile.Dispose();
            throw;
        }
    }

    internal sealed record IntakeAssignment(string Lead, DateOnly? Due, string? Reviewer);

    internal Project Create(string title, string client, string region, bool? isFreelance, string brief, string missingDetails,
        IReadOnlyList<BriefAttachment> attachments, string? summary, DateOnly? suggestedDeadline, bool summaryPending = false,
        BriefAnalysis? analysis = null, Guid? contractId = null, string actorId = DemoAccount.AdminId,
        IntakeAssignment? assignment = null, bool provisionalSummary = false, IntakeStage? stage = null)
    {
        RequireSession(P.Intake);
        if (assignment != null) RequireSession(P.Assign);
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Enter a project name.");
        if (string.IsNullOrWhiteSpace(client))
            throw new ArgumentException("Enter the client or agency name.");
        if (isFreelance is null)
            throw new ArgumentException("Choose Yes or No for freelance.");
        if (string.IsNullOrWhiteSpace(brief) && attachments.Count == 0)
            throw new ArgumentException("Paste brief text or attach an original file.");
        if (!Regions.Contains(region))
            throw new ArgumentException("Select a region.");
        if (!Connected && attachments.Sum(file => file.Length) > AttachmentLimit)
            throw new ArgumentException("The demo supports up to 10 MB of originals per project.");

        client = CanonicalAgency(client);
        ValidateContract(contractId, client);
        int nextNumber = Connected ? (intakeNumber??=Send(c=>c.ReserveProjectNumber())) :
            Projects.Concat(archived).Select(project => int.Parse(project.Id.AsSpan(3), CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0).Max() + 1;
        var project = new Project($"SH-{nextNumber:000}", title.Trim(), client.Trim(), region, brief.Trim(),
            missingDetails.Trim(), CairoToday(), attachments.ToArray(), IsFreelance: isFreelance,
            BriefSummary: string.IsNullOrWhiteSpace(summary) ? null : summary.Trim(), SuggestedDeadline: suggestedDeadline,
            BriefSummaryPending: summaryPending, Analysis: analysis, ContractId: contractId,
            BriefSummaryProvisional: provisionalSummary && summaryPending);
        if (stage != null)
        {
            var actor = Accounts.FirstOrDefault(a => a.PersonId == actorId) ?? throw new ArgumentException("Sign in again.");
            if (sessionId != null && actorId != sessionId) throw new ArgumentException("Sign in again.");
            if (stage.Lane != HoldLane && assignment == null)
                throw new ArgumentException("Choose a designer for this project.");
            if (stage.Lane == HoldLane) actor.Require(P.Holds);
            else if (stage.Lane == CompletedLane)
            {
                actor.Require(P.ReviewFinal);
                actor.Require(P.Assign);
                if (actor.Role != DemoRole.Admin)
                    throw new ArgumentException("Only an admin can record completed work.");
                project = project with { DeliveredOn = project.Received };
            }
            else if (!InProgress(stage.Lane)) throw new ArgumentException("Choose a starting status.");
            var due = assignment?.Due ?? stage.Due;
            project = project with { Due = due, InitialDeadline = due,
                StageHistory = [new(stage.Lane, actorId, DateTimeOffset.UtcNow, project.Received)] };

        }
        project = EnsureInitialBriefVersion(project, actorId);
        if (project.DeliveredOn == null) project = ApplyAgencyRouting(project, actorId);
        if (assignment != null)
            project = BuildAssignment(project, assignment.Lead, [], assignment.Due ?? project.Due, null, null, actorId, assignment.Reviewer);
        if (stage != null && InProgress(stage.Lane))
            project = StartProduction(project, Accounts.Single(a => a.PersonId == actorId), stage.Terms);
        Save([project, .. Projects]);
        intakeNumber=null;
        return project;
    }

    internal void SaveBriefSummary(string projectId, string summary, DateOnly? suggestedDeadline, BriefAnalysis? analysis = null)
    {
        RequireSession(P.Brief);
        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");
        if (project.BriefIsShared)
            throw new ArgumentException("The shared brief is read-only. Post a project update for the team.");
        var updated = project with
        {
            BriefSummary = string.IsNullOrWhiteSpace(summary) ? null : summary.Trim(),
            SuggestedDeadline = suggestedDeadline,
            BriefSummaryPending = project.BriefSummaryPending && (analysis == null || analysis.InferenceInterrupted),
            BriefSummaryProvisional = false,
            Analysis = analysis?.KeepConfirmedDates(project.Analysis) ?? project.Analysis
        };
        Replace(EnsureInitialBriefVersion(updated, DemoAccount.AdminId));
    }

    // Older builds saved findings without filling an already assigned project's empty summary.
    private static Project RecoverSharedSummary(Project project)
    {
        if (!project.BriefIsShared || project.BriefSummaryPending || !string.IsNullOrWhiteSpace(project.BriefSummary)
            || project.LatestConfirmedBriefVersion is { Version: > 1 } || project.Analysis is not { Findings.Length: > 0 } analysis)
            return project;
        var text = OllamaBriefSummary.FormatSummary(analysis);
        return text.Length == 0 ? project : project with { BriefSummary = text };
    }

    internal static bool CanResumeSummary(Project project, DemoAccount actor) =>
        project.BriefSummaryPending && (actor.Can(P.Brief) || actor.Can(P.Intake) ||
            actor.Can(P.Work) && project.IsDesignAvailableTo(actor.Name) && project.LatestConfirmedBriefVersion is not { Version: > 1 });

    internal void SavePreparedArabic(string id,string source,PreparedArabic? full,PreparedArabic? highlights)
    {
        var project=Projects.FirstOrDefault(p=>p.Id==id);
        if (project==null || project.BriefSummary!=source || project.BriefSummaryPending ||
            project.BriefSummaryProvisional || project.DeletedAt!=null) return;
        if (full!=null && full.Key!=ArabicPreparation.Key(source)) return;
        if (highlights!=null && (OllamaBriefSummary.DesignerHighlights(project) is not {} current ||
            highlights.Key!=ArabicPreparation.Key(current))) return;
        var updated=project with { ArabicBrief=full??project.ArabicBrief, ArabicHighlights=highlights??project.ArabicHighlights };
        if (updated!=project) Replace(updated);
    }

    internal void SaveBriefAnalysis(string projectId, BriefDraft draft, bool publishSummary)
    {
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (!publishSummary || !AllAccounts.Any(item => item.PersonId == sessionId && CanResumeSummary(project, item)))
            RequireSession(P.Brief);
        if (publishSummary && !project.BriefSummaryPending) return;
        bool usable = draft.Analysis.HasEvidence;
        bool retry = draft.Analysis.InferenceInterrupted && project.LatestConfirmedBriefVersion is not { Version: > 1 };
        // Retain a retryable job without replacing a successful report with an outage.
        if (!usable && project.Analysis is { HasEvidence: true })
        {
            if (!retry && project.BriefSummaryPending)
                Replace(project with { BriefSummaryPending = false });
            return;
        }
        bool fill = (publishSummary || project.BriefIsShared) && project.LatestConfirmedBriefVersion is not { Version: > 1 }
            && (string.IsNullOrWhiteSpace(project.BriefSummary) || project.BriefSummaryProvisional)
            && usable && !string.IsNullOrWhiteSpace(draft.Text);
        Replace(project with
        {
            Analysis = usable || project.Analysis is null ? draft.Analysis.KeepConfirmedDates(project.Analysis) : project.Analysis,
            BriefSummary = fill ? draft.Text : project.BriefSummary,
            BriefSummaryProvisional = fill ? retry : project.BriefSummaryProvisional,
            SuggestedDeadline = usable ? draft.SuggestedDeadline : project.SuggestedDeadline,
            BriefSummaryPending = retry
        });
    }

    internal void ConfirmBriefAnalysisDates(string projectId, BriefAnalysis previous, BriefAnalysis updated)
    {
        RequireSession(P.Brief);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (!ReferenceEquals(previous, project.Analysis))
            throw new ArgumentException("The analysis has changed. Reopen it to review the latest dates.");
        Replace(project with { Analysis = updated });
    }

    internal Project Assign(string projectId, string? lead, IEnumerable<string> contributors,
        DateOnly? due, Guid? adviceId = null, string? note = null, string actorId = DemoAccount.AdminId,
        string? reviewerId = null)
    {
        RequireSession(P.Assign);
        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");
        var updated = BuildAssignment(project, lead, contributors, due, adviceId, note, actorId, reviewerId);
        Replace(updated);
        return updated;
    }

    private Project BuildAssignment(Project project, string? lead, IEnumerable<string> contributors,
        DateOnly? due, Guid? adviceId, string? note, string actorId, string? reviewerId)
    {
        if (lead is null || lead != project.Lead && !IsActiveDesigner(lead))
            throw new ArgumentException("Select a lead designer.");
        if (due is null && project.AgendaStage != HoldLane && project.DeliveredOn == null)
            throw new ArgumentException("Set a deadline.");

        reviewerId ??= project.FinalReviewerId;
        if (!string.IsNullOrEmpty(reviewerId) && !FinalReviewers.Any(a => a.PersonId == reviewerId))
            throw new ArgumentException("Choose an available final reviewer.");
        var team = contributors.Distinct().ToArray();
        if (!string.IsNullOrEmpty(reviewerId) && team.Prepend(lead).Any(name => DesignPersonId(name) == reviewerId))
            throw new ArgumentException("Choose a final reviewer outside the assigned design team.");
        if (team.Any(person => person == lead || project.Contributors?.Contains(person) != true && !IsActiveDesigner(person)))
            throw new ArgumentException("Choose contributors other than the lead.");

        var updated = project with
        {
            Lead = lead,
            FinalReviewerId = string.IsNullOrEmpty(reviewerId) ? null : reviewerId,
            Contributors = team,
            Due = due,
            InitialDeadline = project.InitialDeadline ?? project.Due ?? due,
            AssignedOn = project.Lead == lead ? project.AssignedOn : CairoToday(),
            PriorDesignTeam = project.PriorDesignTeam ?? (project.Lead is not null && project.DesignAssignmentHistory is not { Length: > 0 }
                ? new LegacyDesignTeam(project.Lead, project.Contributors ?? [], project.AssignedOn, project.Due) : null)
        };
        var notices = new List<ProjectNotice>();
        var now = DateTimeOffset.UtcNow;
        if (project.EffectiveRoute == ProductionRoute.Undecided)
        {
            var routing = (project.Routing ?? new CreativeRouting(ProductionRoute.Undecided, null, [], null, []))
                with { Route = ProductionRoute.DirectToDesigner };
            updated = updated with { Routing = routing, RoutingHistory =
                [.. project.RoutingHistory ?? [], new RoutingChange(now, actorId, ProductionRoute.Undecided, routing)] };
        }
        if (project.Lead != lead || project.Due != due || !(project.Contributors ?? []).SequenceEqual(team))
            updated = updated with { DesignAssignmentHistory = [.. project.DesignAssignmentHistory ?? [],
                new DesignAssignmentChange(now, actorId, DesignPersonId(lead),
                    team.Select(DesignPersonId).ToArray(), due)] };

        foreach (var designer in updated.DesignReleased && updated.DeliveredOn == null ? team.Prepend(lead) : [])
        {
            if (!project.IsAssignedTo(designer))
                notices.Add(new ProjectNotice(Guid.NewGuid(), ProjectNoticeKind.Assigned, designer,
                    $"You were assigned as {updated.RoleFor(designer).ToLowerInvariant()}. Deadline: {updated.DueLabel}.", now));
            else if (project.Due != due)
                notices.Add(new ProjectNotice(Guid.NewGuid(), ProjectNoticeKind.DeadlineChanged, designer,
                    $"Deadline changed from {project.DueLabel} to {updated.DueLabel}.", now));
        }
        if (updated.FinalReviewerId != project.FinalReviewerId && project.FinalSubmissions?.LastOrDefault() is { Decision: null } pending)
            updated = updated with { FinalSubmissions = [.. project.FinalSubmissions[..^1], pending with { AdminNotice = new(now) }] };
        if (notices.Count > 0)
            updated = updated with { Notices = [.. project.Notices ?? [], .. notices] };
        if (updated.EffectiveRoute == ProductionRoute.DirectToDesigner)
            updated = RecordAdviceDecision(updated, adviceId, AdviceDecisionStage.Routing, now, actorId, null, [], null, null);
        updated = RecordAdviceDecision(updated, adviceId, AdviceDecisionStage.Design, now,
            actorId, DesignPersonId(lead), team.Select(DesignPersonId).ToArray(), due, note);
        return updated;
    }

    internal Project UpdateAccounting(string projectId, decimal? fee, string currency, decimal? paidAmount)
    {
        RequireSession(P.Fees);
        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");

        currency = currency.Trim().ToUpperInvariant();
        if (currency.Length == 0)
            currency = RegionalCurrency(project.Region) ?? "";
        if (fee is < 0 || (fee is decimal amount && decimal.Round(amount, 2) != amount))
            throw new ArgumentException("Enter a non-negative total fee with up to two decimal places.");
        if (paidAmount is < 0 || (paidAmount is decimal paid && decimal.Round(paid, 2) != paid))
            throw new ArgumentException("Enter a non-negative paid amount with up to two decimal places.");
        if (paidAmount is not null && fee is null)
            throw new ArgumentException("Enter the total fee before entering the paid amount.");
        if (fee is not null && (currency.Length != 3 || currency.Any(ch => ch is < 'A' or > 'Z')))
            throw new ArgumentException("Enter a three-letter currency code for the fee, such as EGP.");
        if (project.Approval != null && (fee != project.Approval.Fee || currency != project.Approval.Currency))
            throw new ArgumentException("The admin approved this proposal. Change its fee in project details.");
        if (project.Finance is { } ledger)
        {
            if (currency != ledger.Currency || paidAmount != null || fee == null || !project.CanSetAgreedFee)
                throw new ArgumentException("Use the dated records to manage currency, payments and accepted quotations.");
            var revised = project with { Finance = ledger with { OpeningFee = fee } };
            Replace(revised);
            return revised;
        }
        var updated = project with { Fee = fee, FeeCurrency = fee is null ? null : currency, PaidAmount = paidAmount };
        Replace(updated);
        return updated;
    }

    internal FinalSubmission SubmitFinal(string projectId, string designer, IReadOnlyList<BriefAttachment> files)
    {
        RequireSession(P.Deliver);
        var project = Projects.FirstOrDefault(item => item.Id == projectId && item.IsDesignAvailableTo(designer))
            ?? throw new ArgumentException("Select a project assigned to you.");
        if (project.CompletedByAdmin) throw new ArgumentException("Reopen the project before submitting files.");
        if (files.Count == 0)
            throw new ArgumentException("Add final files or a folder before submitting.");
        if (!Connected && files.Sum(file => file.Length) > AttachmentLimit)
            throw new ArgumentException("The demo supports up to 10 MB per submission.");

        var versions = project.FinalSubmissions ?? [];
        if (versions.LastOrDefault()?.Decision == ReviewDecision.Approved)
            throw new ArgumentException("The final submission for this project has already been approved.");
        int version = (versions.LastOrDefault()?.Version ?? 0) + 1;
        var submittedAt = DateTimeOffset.UtcNow;
        var submission = new FinalSubmission(version, designer, DateOnly.FromDateTime(InCairo(submittedAt).DateTime),
            files.ToArray(), AdminNotice: new ReviewNoticeState(submittedAt),
            BriefVersion: project.LatestConfirmedBriefVersion?.Version);
        Replace(project with { FinalSubmissions = [.. versions, submission], ReviewFlaggedForScopeChange = false });
        return submission;
    }

    internal void DecideFinal(string projectId, int version, ReviewDecision decision, string comments)
    {

        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");
        if (project.CompletedByAdmin) throw new ArgumentException("Reopen the project before reviewing files.");
        if (decision == ReviewDecision.Approved && string.IsNullOrWhiteSpace(project.Lead))
            throw new ArgumentException("Assign the designer who finished this project before approval.");
        if (sessionId != null && !Accounts.Any(a => a.PersonId == sessionId && CanDecideFinal(a, project)))
            throw new ArgumentException("Only the designated reviewer can decide this submission.");
        if (!project.DesignReleased)
            throw new ArgumentException("Approve the creative handoff before deciding on the final design.");
        var versions = project.FinalSubmissions ?? [];
        if (versions.LastOrDefault() is not FinalSubmission submission || submission.Version != version || submission.Decision is not null)
            throw new ArgumentException("Choose the latest submission that is awaiting a decision.");
        comments = comments.Trim();
        if (decision == ReviewDecision.ChangesRequested && string.IsNullOrWhiteSpace(comments))
            throw new ArgumentException("Enter comments before sending the submission back.");

        var decidedAt = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(InCairo(decidedAt).DateTime);
        var reviewed = submission with
        {
            ReviewedOn = today, Decision = decision, ReviewComment = comments.Length > 0 ? comments : null,
            AdminNotice = submission.AdminNotice is { } request ? request with { IsRead = true } : null,
            DesignerNotice = new ReviewNoticeState(decidedAt)
        };
        var reviewedVersions = versions.Select(v => v.AdminNotice == null ? v : v with { AdminNotice = v.AdminNotice with { IsRead = true } }).ToArray();
        reviewedVersions[^1] = reviewed;
        var updated = project with { FinalSubmissions = reviewedVersions };
        if (decision == ReviewDecision.Approved)
        {
            updated = updated with { DeliveredOn = today, InitialDeadline = project.InitialDeadline ?? project.Due };
        }
        Replace(updated);
    }

    internal IReadOnlyList<ReviewNotification> NotificationsFor(DemoAccount account)
    {
        if (!account.Can(P.Notifications)) return [];
        var notifications = new List<ReviewNotification>();
        foreach (var project in Projects)
        {
            foreach (var notice in project.Notices ?? [])
            {
                if (!CanSeeNotice(account, project, notice))
                    continue;
                notifications.Add(new ReviewNotification(project.Id, project.Title, notice.Version, notice.CreatedAt,
                    notice.IsRead, notice.Message, notice.Comments, notice.Id, notice.Kind, notice.CheckpointId, notice.ClientFeedbackId,
                    notice.ProjectUpdateId, MeetingId: notice.MeetingId, MeetingActionId: notice.MeetingActionId));
            }
            foreach (var submission in !CanDecideFinal(account, project) && (!account.Can(P.Work) || !project.DesignReleased) ? [] : project.FinalSubmissions ?? [])
            {
                var notice = NoticeFor(account, project, submission);
                if (notice is null)
                    continue;

                string message = CanDecideFinal(account, project)
                    ? $"{submission.Designer} submitted version {submission.Version}."
                    : $"Version {submission.Version} was {(submission.Decision == ReviewDecision.Approved ? "approved" : "sent back")}.";
                notifications.Add(new ReviewNotification(project.Id, project.Title, submission.Version, notice.CreatedAt,
                    notice.IsRead, message, account.Role == DemoRole.Designer ? submission.ReviewComment : null));
            }
        }
        return notifications.Concat(account.Can(P.Leave) ? LeaveNotices(account) : []).OrderByDescending(notice => notice.CreatedAt).ToArray();
    }

    private static bool CanSeeNotice(DemoAccount account, Project project, ProjectNotice notice)
    {
        if (!account.Can(P.Checkups) && notice.Designer != null &&
            (notice.CheckpointId != null || notice.ClientFeedbackId != null || notice.Kind == ProjectNoticeKind.CheckupReviewed))
            return false;
        if (notice.Kind == ProjectNoticeKind.FeesReady)
            return account.Role == DemoRole.Accountant && account.Can(P.Finance) && project.Approval?.NoticeId == notice.Id;
        if (notice.MeetingId is Guid meetingId)
            return notice.RecipientPersonId == account.PersonId
                && project.Meetings?.Any(meeting => meeting.Id == meetingId && CanOpenMeeting(meeting, account)) == true;
        if (notice.RecipientPersonId is not null)
        {
            if (account.Can(P.Projects) && notice.RecipientRole == nameof(DemoRole.Admin))
                return true;
            return account.PersonId == notice.RecipientPersonId && account.Role.ToString() == notice.RecipientRole
                && (account.Can(P.Projects) || account.Can(P.Work) && project.IsDesignAvailableTo(account.Name)
                    || CanOpenCreative(project, account));
        }
        return account.Role switch
        {
            DemoRole.Admin => account.Can(P.Projects) && notice.Designer is null,
            DemoRole.Designer when account.Can(P.Work) && account.Name == notice.Designer && project.DesignReleased => notice.Kind switch
            {
                ProjectNoticeKind.CheckupReminder => false,
                ProjectNoticeKind.CheckpointDue or ProjectNoticeKind.CheckpointOverdue =>
                    project.Checkpoints?.Any(checkpoint => checkpoint.Id == notice.CheckpointId
                        && checkpoint.Due == notice.CheckpointDue && CheckpointOpen(project, checkpoint, account.Name)) == true,
                _ => true
            },
            _ => false
        };
    }

    internal void MarkNotificationRead(DemoAccount account, ReviewNotification notification)
    {
        if (notification.LeaveRequestId is Guid requestId)
        {
            MarkLeaveNoticeRead(account, requestId);
            return;
        }
        var project = Projects.FirstOrDefault(item => item.Id == notification.ProjectId);
        if (project is null)
            return;
        if (notification.NoticeId is Guid id)
        {
            var notices = project.Notices ?? [];
            if (notices.Any(notice => notice.Id == id && !notice.IsRead && CanSeeNotice(account, project, notice)))
                Replace(project with { Notices = notices.Select(notice => notice.Id == id ? notice with { IsRead = true } : notice).ToArray() });
            return;
        }
        var versions = project?.FinalSubmissions;
        var submission = versions?.FirstOrDefault(item => item.Version == notification.Version);
        if (project is null || versions is null || submission is null || NoticeFor(account, project, submission) is not { IsRead: false } notice)
            return;

        var read = notice with { IsRead = true };
        var updated = CanDecideFinal(account, project) ? submission with { AdminNotice = read } : submission with { DesignerNotice = read };
        Replace(project with { FinalSubmissions = versions.Select(item => item.Version == submission.Version ? updated : item).ToArray() });
    }

    internal IEnumerable<DemoAccount> FinalReviewers => Accounts.Where(a =>
        a.Can(P.ReviewFinal) || a.Can(P.AssignedFinalReview));

    internal string ReviewerName(Project project) =>
        FinalReviewers.FirstOrDefault(a => a.PersonId == project.FinalReviewerId)?.Name ?? "Admin team";

    internal bool CanReviewSubmission(DemoAccount actor, Project? project, FinalSubmission? submission) =>
        project is { DesignReleased: true, CompletedByAdmin: false } && submission is { Decision: null } &&
        project.FinalSubmissions?.LastOrDefault() == submission && CanDecideFinal(actor, project);

    internal bool CanDecideFinal(DemoAccount actor, Project project)
    {
        var appointed = FinalReviewers.FirstOrDefault(a => a.PersonId == project.FinalReviewerId);
        return appointed == null ? actor.Can(P.ReviewFinal) :
            actor.PersonId == appointed.PersonId && (actor.Can(P.ReviewFinal) || actor.Can(P.AssignedFinalReview));
    }

    private ReviewNoticeState? NoticeFor(DemoAccount account, Project project, FinalSubmission submission) =>
        CanDecideFinal(account, project) ? submission.AdminNotice :
        account.Role == DemoRole.Designer && account.Name == submission.Designer ? submission.DesignerNotice : null;

    internal static string? RegionalCurrency(string region) => region switch
    {
        "Egypt" => "EGP",
        "KSA" => "SAR",
        "Qatar" => "QAR",
        "UAE" => "AED",
        _ => null
    };

    private void Replace(Project project, [System.Runtime.CompilerServices.CallerMemberName] string action = "")
    {
        Save(Projects.Select(item => item.Id == project.Id ? project : item).ToArray(), action);
    }

    private void Save(IReadOnlyList<Project> projects, [System.Runtime.CompilerServices.CallerMemberName] string action = "")
    {
        var previous = Projects.ToDictionary(item => item.Id);
        projects=projects.Select(p=>previous.TryGetValue(p.Id,out var prior) && p.BriefSummary!=prior.BriefSummary
            ? p with { ArabicBrief=null, ArabicHighlights=null } : p).ToArray();
        var edits = projects.Where(item => !ReferenceEquals(item, previous.GetValueOrDefault(item.Id)))
            .Select(item => (Project: item, Fields: Changes(previous.GetValueOrDefault(item.Id), item))).ToArray();
        WriteData(filePath, projects.Concat(archived).ToArray(), projectJsonOptions);
        Projects = projects;
        var automated = action is nameof(EnsureCheckupReminders) or nameof(SaveBriefAnalysis) or nameof(SavePreparedArabic);
        foreach (var edit in edits)
            Audit($"{ActionLabel(action)} · {edit.Project.Id} · {edit.Project.Title}", automated ? "system" : null, edit.Fields);
    }

    private void WriteData<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        if(Connected && path==filePath){PublishData(path,value);return;}
        string tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var data = File.Create(tempPath))
                JsonSerializer.Serialize(data, value, options ?? JsonOptions);
            PublishData(path,value);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static Project[] SampleProjects()
    {
        var today = CairoToday();
        return
        [
            new("SH-003", "Marina showroom launch", "Northline", "UAE",
                "Prepare two reception concepts and a mood board for the showroom launch.",
                "Floor plan and client review date", today.AddDays(-1), []),
            new("SH-002", "Cairo retail pop-up", "Fieldwork", "Egypt",
                "Develop an entrance concept, two still renders, and a presentation for a short-term retail installation.",
                "Final signage copy", today.AddDays(-3),
                [new("Original brief.txt", System.Text.Encoding.UTF8.GetBytes(
                    "Fieldwork — Cairo retail pop-up\r\nDeliver two entrance renders and a presentation. Signage copy will follow."))],
                "Mariam", ["Omar"], today.AddDays(4), "Mariam leads spatial design and Omar handles visualization.",
                AssignedOn: today.AddDays(-2), Fee: 18000m, FeeCurrency: "EGP", PaidAmount: 6000m),
            new("SH-001", "Riyadh exhibition kiosk", "Forma", "KSA",
                "Design a modular booth and produce a dimensioned arrangement and two perspective renders.",
                "", today.AddDays(-5), [], "Nour", [], today.AddDays(7), "Nour leads exhibition design.",
                AssignedOn: today.AddDays(-4), DeliveredOn: today.AddDays(-1), Fee: 7500m, FeeCurrency: "SAR", PaidAmount: 7500m)
        ];
    }

    internal static DateTimeOffset InCairo(DateTimeOffset date) => TimeZoneInfo.ConvertTime(date, Cairo);

    internal static DateOnly CairoToday() => DateOnly.FromDateTime(InCairo(DateTimeOffset.UtcNow).DateTime);

    public void Dispose(){lockFile.Dispose();DisposeSession();}
}

public sealed record ReviewNotification(string ProjectId, string ProjectTitle, int? Version, DateTimeOffset CreatedAt,
    bool IsRead, string Message, string? Comments, Guid? NoticeId = null, ProjectNoticeKind? Kind = null,
    Guid? CheckpointId = null, Guid? ClientFeedbackId = null, Guid? ProjectUpdateId = null, Guid? LeaveRequestId = null,
    Guid? MeetingId = null, Guid? MeetingActionId = null)
{
    public string StatusLabel => IsRead ? "Read" : "New";
    public string TimeLabel => DemoStore.InCairo(CreatedAt).ToString("dd MMM yyyy, h:mm tt", CultureInfo.InvariantCulture);
}

internal static class NameBadge
{
    internal static string Initial(string? label) => string.IsNullOrWhiteSpace(label) ? "–" :
        System.Globalization.StringInfo.GetNextTextElement(label.TrimStart()).ToUpperInvariant();
    internal static string Tint(string? label) => label?.Trim().ToUpperInvariant() switch
    {
        null or "" => "#EAEDEC",
        "BASSEL" => "#B8EEDF", "RUBA" => "#E8E0FC", "ALIAA" => "#FFDFC0",
        "BASSEM" => "#D7EAFF", "DOMDOM" => "#FADAE3",
        var name => new[] { "#B8EEDF", "#E8E0FC", "#FFDFC0", "#D7EAFF", "#FADAE3" }
            [name.Aggregate(0, (n,c) => (31*n+c)%5)]
    };
}
