namespace StudioHub;

public sealed record ScheduledCheckup(Guid Id, string Title, string Designer, DateOnly Due, string Expected)
{
    public string DueLabel => Project.FormatDate(Due);
    public string Label => $"{Title}  ·  {DueLabel}";
}

public sealed record CheckpointRow(ScheduledCheckup Checkpoint, string Status)
{
    public string Title => Checkpoint.Title;
    public string Designer => Checkpoint.Designer;
    public string DueLabel => Checkpoint.DueLabel;
}

public sealed record MyDayItem(string ProjectId, string ProjectTitle, string Task, DateOnly Due,
    string When, Guid? CheckpointId = null, Guid? MeetingId = null, Guid? MeetingActionId = null, TimeOnly? Time = null)
{
    public string DueLabel => Project.FormatDate(Due) + (Time is TimeOnly time ? $" · {time:HH:mm} Cairo" : "");
}

internal sealed partial class DemoStore
{
    internal ScheduledCheckup SaveCheckpoint(string projectId, Guid? checkpointId, string title,
        string? designer, DateOnly due, string expected)
    {
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (project.DeliveredOn is not null)
            throw new ArgumentException("This project has already been delivered.");
        if (designer is null || !project.IsAssignedTo(designer))
            throw new ArgumentException("Choose an assigned designer for the check-up.");
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Enter a name for the check-up.");

        var checkpoints = project.Checkpoints ?? [];
        var existing = checkpoints.FirstOrDefault(item => item.Id == checkpointId);
        if (checkpointId.HasValue && existing is null)
            throw new ArgumentException("Select a scheduled check-up.");
        if (existing is not null && LatestCheckpointSubmission(project, existing.Id) is not null && existing.Designer != designer)
            throw new ArgumentException("Keep the designer for a check-up that already has a submission.");

        var checkpoint = new ScheduledCheckup(existing?.Id ?? Guid.NewGuid(), title.Trim(), designer, due, expected.Trim());
        if (checkpoint == existing)
            return checkpoint;

        var now = DateTimeOffset.UtcNow;
        var notice = new ProjectNotice(Guid.NewGuid(),
            existing is null ? ProjectNoticeKind.CheckpointScheduled : ProjectNoticeKind.CheckpointChanged,
            designer, existing is null ? $"{checkpoint.Title} is scheduled for {checkpoint.DueLabel}."
                : $"{checkpoint.Title} was updated. Due {checkpoint.DueLabel}.",
            now, CheckpointId: checkpoint.Id);
        Replace(project with
        {
            Checkpoints = existing is null ? [.. checkpoints, checkpoint]
                : checkpoints.Select(item => item.Id == checkpoint.Id ? checkpoint : item).ToArray(),
            Notices = [.. project.Notices ?? [], notice]
        });
        return checkpoint;
    }

    internal static ProjectCheckup? LatestCheckpointSubmission(Project project, Guid id) =>
        project.Checkups?.LastOrDefault(checkup => checkup.CheckpointId == id);

    internal static bool CheckpointOpen(Project project, ScheduledCheckup checkpoint, string designer)
    {
        if (project.DeliveredOn is not null || checkpoint.Designer != designer || !project.IsDesignAvailableTo(designer))
            return false;

        var latest = LatestCheckpointSubmission(project, checkpoint.Id);
        return latest is null || latest.Decision == ReviewDecision.ChangesRequested;
    }

    internal static CheckpointRow[] CheckpointRows(Project project, DateOnly today) =>
        (project.Checkpoints ?? []).OrderBy(item => item.Due).Select(checkpoint =>
        {
            var latest = LatestCheckpointSubmission(project, checkpoint.Id);
            string status = latest?.Status ?? (project.DeliveredOn is not null ? "Project delivered"
                : checkpoint.Due < today ? "Overdue" : "Scheduled");
            return new CheckpointRow(checkpoint, status);
        }).ToArray();

    internal MyDayItem[] MyDayFor(string designer, DateOnly today)
    {
        var items = new List<MyDayItem>();
        foreach (var project in Projects.Where(item => item.DeliveredOn is null && item.IsDesignAvailableTo(designer)))
        {
            if (project.Due is DateOnly deadline)
                items.Add(new MyDayItem(project.Id, project.Title, "Final deadline", deadline, DueBucket(deadline, today)));
            foreach (var checkpoint in project.Checkpoints ?? [])
            {
                if (CheckpointOpen(project, checkpoint, designer))
                    items.Add(new MyDayItem(project.Id, project.Title, checkpoint.Title, checkpoint.Due,
                        DueBucket(checkpoint.Due, today), checkpoint.Id));
            }
        }
        string personId = DesignPersonId(designer);
        foreach (var project in Projects)
            foreach (var meeting in (project.Meetings ?? []).Where(item => item.Confirmed && !item.Cancelled))
            {
                if (meeting.Day >= today && meeting.Attendees.Contains(personId))
                    items.Add(new(project.Id, project.Title, $"Meeting · {meeting.Title}", meeting.Day,
                        DueBucket(meeting.Day, today), MeetingId: meeting.Id, Time: meeting.Time));
                items.AddRange((meeting.Actions ?? []).Where(action => action.OwnerId == personId && !action.Done)
                    .Select(action => new MyDayItem(project.Id, project.Title, action.Title, action.Due,
                        DueBucket(action.Due, today), MeetingId: meeting.Id, MeetingActionId: action.Id)));
            }
        return items.OrderBy(item => item.Due).ThenBy(item => item.Time).ThenBy(item => item.ProjectTitle, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string DueBucket(DateOnly due, DateOnly today) => (due.DayNumber - today.DayNumber) switch
    {
        < 0 => "Overdue",
        0 => "Today",
        <= 7 => "Next 7 days",
        _ => "Later"
    };

    private static IEnumerable<ProjectNotice> CheckpointReminders(Project project, string designer, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(InCairo(now).DateTime);
        foreach (var checkpoint in project.Checkpoints ?? [])
        {
            if (checkpoint.Due > today || !CheckpointOpen(project, checkpoint, designer))
                continue;

            var kind = checkpoint.Due == today ? ProjectNoticeKind.CheckpointDue : ProjectNoticeKind.CheckpointOverdue;
            if (project.Notices?.Any(notice => notice.Kind == kind && notice.Designer == designer
                && notice.CheckpointId == checkpoint.Id && notice.CheckpointDue == checkpoint.Due) == true)
                continue;

            string message = kind == ProjectNoticeKind.CheckpointDue ? $"{checkpoint.Title} is due today."
                : $"{checkpoint.Title} is overdue. It was due {checkpoint.DueLabel}.";
            yield return new ProjectNotice(Guid.NewGuid(), kind, designer, message, now,
                CheckpointId: checkpoint.Id, CheckpointDue: checkpoint.Due);
        }
    }
}
