namespace StudioHub;

public sealed record ClientFeedbackRound(Guid Id, string Title, string Designer, string Comments, DateOnly RecordedOn);

public sealed record ClientFeedbackRow(ClientFeedbackRound Round, string Status)
{
    public string Title => Round.Title;
    public string Designer => Round.Designer;
    public string RecordedLabel => Project.FormatDate(Round.RecordedOn);
}

internal sealed partial class DemoStore
{
    internal ClientFeedbackRound SendClientFeedback(string projectId, string title, string? designer, string comments)
    {
        RequireSession(P.ClientFeedback);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (designer is null || !project.IsAssignedTo(designer))
            throw new ArgumentException("Choose an assigned designer.");
        if (string.IsNullOrWhiteSpace(comments))
            throw new ArgumentException("Enter the client's comments.");

        var rounds = project.ClientFeedback ?? [];
        var now = DateTimeOffset.UtcNow;
        var round = new ClientFeedbackRound(Guid.NewGuid(),
            string.IsNullOrWhiteSpace(title) ? $"Client feedback {rounds.Length + 1}" : title.Trim(),
            designer, comments.Trim(), DateOnly.FromDateTime(InCairo(now).DateTime));
        var notice = new ProjectNotice(Guid.NewGuid(), ProjectNoticeKind.ClientFeedbackRequested, designer,
            $"Client feedback received: {round.Title}. Submit a revised version.", now,
            Comments: round.Comments, ClientFeedbackId: round.Id);
        Replace(project with { ClientFeedback = [.. rounds, round], Notices = [.. project.Notices ?? [], notice] });
        return round;
    }

    internal static ProjectCheckup? LatestClientRevision(Project project, Guid feedbackId) =>
        project.Checkups?.LastOrDefault(checkup => checkup.ClientFeedbackId == feedbackId);

    internal static bool ClientFeedbackOpen(Project project, ClientFeedbackRound feedback, string designer)
    {
        var latest = LatestClientRevision(project, feedback.Id);
        return feedback.Designer == designer && project.IsDesignAvailableTo(designer)
            && (latest is null || latest.Decision == ReviewDecision.ChangesRequested);
    }

    internal static ClientFeedbackRow[] ClientFeedbackRows(Project project) =>
        (project.ClientFeedback ?? []).Reverse().Select(round =>
            new ClientFeedbackRow(round, LatestClientRevision(project, round.Id)?.Status ?? "Awaiting revision")).ToArray();
}
