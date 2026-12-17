namespace StudioHub;

public sealed record LeaveRequest(Guid Id, DateOnly From, DateOnly Through, string Note, BriefAttachment? Evidence,
    DateTimeOffset SentAt, bool AdminRead = false, bool? Approved = null, DateTimeOffset? DecidedAt = null,
    string? DecisionNote = null, bool MemberRead = false)
{
    public string Period => $"{Project.FormatDate(From)} – {Project.FormatDate(Through)}";
    public string Status => Approved is true ? "Approved" : Approved is false ? "Declined" : "Pending";
}

public sealed record LeaveRequestRow(string PersonId, string Name, LeaveRequest Request)
{
    public string Period => Request.Period;
    public string Status => Request.Status;
    public string EvidenceName => Request.Evidence?.Name ?? "";
}

internal sealed partial class DemoStore
{
    internal LeaveRequestRow[] LeaveRequestsFor(DemoAccount actor) => Team
        .Where(person => actor.Can(P.Leave) && (actor.Can(P.ApproveLeave) || person.Id == actor.PersonId))
        .SelectMany(person => (person.LeaveRequests ?? []).Select(request => new LeaveRequestRow(person.Id, person.Name, request)))
        .OrderBy(row => row.Request.DecidedAt.HasValue).ThenByDescending(row => row.Request.SentAt).ToArray();

    internal LeaveRequest RequestLeave(DemoAccount actor, DateOnly from, DateOnly through, string note, BriefAttachment? evidence)
    {
        actor.Require(P.Leave);
        var person = Team.FirstOrDefault(item => item.Id == actor.PersonId && item.Active)
            ?? throw new ArgumentException("An active team profile is required to request days off.");
        if (through < from)
            throw new ArgumentException("The last day off must be on or after the first.");
        if (evidence is not null && (evidence.Content.Length == 0 || evidence.Content.Length > AttachmentLimit))
            throw new ArgumentException("Attach a reason file up to 10 MB.");
        if (person.LeaveRequests?.Any(item => item.Approved != false && item.From <= through && item.Through >= from) == true)
            throw new ArgumentException("These dates overlap a pending or approved request.");
        var request = new LeaveRequest(Guid.NewGuid(), from, through, note.Trim(), evidence, DateTimeOffset.UtcNow);
        SaveTeam(person with { LeaveRequests = [.. person.LeaveRequests ?? [], request] });
        return request;
    }

    internal void DecideLeave(DemoAccount actor, Guid id, bool approve, string note)
    {
        actor.Require(P.ApproveLeave);
        var row = LeaveRequestsFor(actor).FirstOrDefault(item => item.Request.Id == id && item.Request.DecidedAt is null)
            ?? throw new ArgumentException("Select a pending request.");
        var person = Team.First(item => item.Id == row.PersonId);
        var decision = row.Request with { Approved = approve, DecidedAt = DateTimeOffset.UtcNow, DecisionNote = note.Trim(), AdminRead = true };
        SaveTeam(person with
        {
            LeaveRequests = person.LeaveRequests!.Select(item => item.Id == id ? decision : item).ToArray(),
            Leave = approve ? [.. person.Leave ?? [], new TeamLeave(id, decision.From, decision.Through, "Approved days off")] : person.Leave
        });
    }

    private IEnumerable<ReviewNotification> LeaveNotices(DemoAccount actor)
    {
        foreach (var row in LeaveRequestsFor(actor))
        {
            var request = row.Request;
            if (actor.Can(P.ApproveLeave))
                yield return new("", "Days off", null, request.SentAt, request.AdminRead,
                    $"{row.Name} requested days off · {request.Period}", null, request.Id, LeaveRequestId: request.Id);
            else if (request.DecidedAt is DateTimeOffset decided)
                yield return new("", "Days off", null, decided, request.MemberRead,
                    $"Your days-off request was {request.Status.ToLowerInvariant()} · {request.Period}", null,
                    request.Id, LeaveRequestId: request.Id);
        }
    }

    private void MarkLeaveNoticeRead(DemoAccount actor, Guid id)
    {
        bool admin = actor.Can(P.ApproveLeave);
        var row = LeaveRequestsFor(actor).FirstOrDefault(item => item.Request.Id == id
            && (admin ? !item.Request.AdminRead : item.Request.DecidedAt.HasValue && !item.Request.MemberRead));
        if (row is null)
            return;
        var person = Team.First(item => item.Id == row.PersonId);
        var read = admin ? row.Request with { AdminRead = true } : row.Request with { MemberRead = true };
        SaveTeam(person with { LeaveRequests = person.LeaveRequests!.Select(item => item.Id == id ? read : item).ToArray() });
    }
}
