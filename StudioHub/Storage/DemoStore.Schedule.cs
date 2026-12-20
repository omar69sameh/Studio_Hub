namespace StudioHub;

public sealed record ScheduledCheckup(Guid Id, string Title, string Designer, DateOnly Due, string Expected, string? RequestedById = null, TimeOnly? DueTime = null)
{
    public string DueLabel => Project.FormatDate(Due) + (DueTime is TimeOnly time ? $" · {time.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)} Cairo" : "");
    public string Label => $"{Title}  ·  {DueLabel}";
}

public sealed record CheckpointRow(ScheduledCheckup Checkpoint, string Status)
{
    public string Title => Checkpoint.Title;
    public string Designer => Checkpoint.Designer;
    public string DueLabel => Checkpoint.DueLabel;
}

public sealed record MyDayItem(string ProjectId, string ProjectTitle, string Task, DateOnly Due,
    string When, Guid? CheckpointId = null, Guid? MeetingId = null, Guid? MeetingActionId = null, TimeOnly? Time = null,
    string PersonName = "", string Agency = "", string Activity = "Task", string? PersonId = null,
    int? CreativeVersion = null, int? FinalVersion = null, int? CheckupVersion = null, string[]? AttendeeNames = null)
{
    public string DueLabel => Project.FormatDate(Due) + (Time is TimeOnly time ? $" · {time.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)} Cairo" : "");
    internal IEnumerable<string> FilterPeople => AttendeeNames is { Length: > 0 } ? AttendeeNames : [PersonName];
}

internal sealed partial class DemoStore
{
    internal ScheduledCheckup SaveCheckpoint(string projectId, Guid? checkpointId, string title,
        string? designer, DateOnly due, string expected, TimeOnly? time = null) =>
        SaveCheckpoint(projectId, checkpointId, title, designer, due, expected, null, time);

    private ScheduledCheckup SaveCheckpoint(string projectId, Guid? checkpointId, string title,
        string? designer, DateOnly due, string expected, string? requestedById, TimeOnly? time)
    {
        RequireSession(requestedById == null ? P.ScheduleCheckups : P.RequestCheckups);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        if (project.DeliveredOn is not null)
            throw new ArgumentException("This project has already been delivered.");
        if (designer is null || !project.IsAssignedTo(designer))
            throw new ArgumentException("Choose an assigned designer for the checkpoint.");
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Enter a name for the checkpoint.");

        var checkpoints = project.Checkpoints ?? [];
        var existing = checkpoints.FirstOrDefault(item => item.Id == checkpointId);
        if (checkpointId.HasValue && existing is null)
            throw new ArgumentException("Select a scheduled checkpoint.");
        if (existing is not null && LatestCheckpointSubmission(project, existing.Id) is not null && existing.Designer != designer)
            throw new ArgumentException("Keep the designer for a checkpoint that already has a submission.");

        var checkpoint = new ScheduledCheckup(existing?.Id ?? Guid.NewGuid(), title.Trim(), designer, due, expected.Trim(), existing?.RequestedById ?? requestedById ?? sessionId, time);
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
                : checkpoint.Due < today || (checkpoint.Due == today && today == CairoToday() && checkpoint.DueTime is TimeOnly at && at < TimeOnly.FromDateTime(InCairo(DateTimeOffset.UtcNow).DateTime)) ? "Overdue" : "Scheduled");
            return new CheckpointRow(checkpoint, status);
        }).ToArray();

    internal MyDayItem[] MyDayFor(string designer, DateOnly today)
    {
        var items = new List<MyDayItem>();
        string personId = DesignPersonId(designer);
        foreach (var project in Projects.Where(item => item.DeliveredOn is null && item.IsDesignAvailableTo(designer)))
        {
            if (project.Due is DateOnly deadline)
                items.Add(new MyDayItem(project.Id, project.Title, "Final deadline", deadline, DueBucket(deadline, today),
                    PersonName: designer, Agency: project.ClientLabel, Activity: "Deadline", PersonId: personId));
            foreach (var checkpoint in project.Checkpoints ?? [])
            {
                if (CheckpointOpen(project, checkpoint, designer))
                    items.Add(new MyDayItem(project.Id, project.Title, checkpoint.Title, checkpoint.Due,
                        DueBucket(checkpoint.Due, today), checkpoint.Id, Time: checkpoint.DueTime,
                        PersonName: designer, Agency: project.ClientLabel, Activity: "Checkpoint", PersonId: personId));
            }
        }
        AddMeetingItems(items, personId, designer, today);
        return OrderAgenda(items);
    }

    internal MyDayItem[] MyDayFor(DemoAccount actor, DateOnly today)
    {
        if (!actor.Can(P.Agenda)) return [];

        if (actor.Can(P.StudioAgenda))
            return StudioAgenda(today, viewer: actor);

        var items = new List<MyDayItem>();
        if (actor.Can(P.Work))
            items.AddRange(MyDayFor(actor.Name, today).Where(item => item.MeetingId == null &&
                (item.CheckpointId == null || actor.Can(P.Checkups))));
        if (actor.Can(P.SubmitCreative))
        {
            foreach (var project in Projects.Where(p => p.DeliveredOn is null && p.EffectiveRoute == ProductionRoute.CreativeFirst
                && IsOnCreativeTeam(p, actor.PersonId) && p.ApprovedHandoff is null))
            {
                if (project.Routing?.Due is DateOnly creativeDue)
                    items.Add(new MyDayItem(project.Id, project.Title, "Creative handoff", creativeDue,
                        DueBucket(creativeDue, today), PersonName: actor.Name, Agency: project.ClientLabel,
                        Activity: "Creative handoff", PersonId: actor.PersonId));
            }
        }

        if (actor.Can(P.ReviewCreative))
        {
            foreach (var project in Projects.Where(p => p.DeliveredOn is null && CanReviewCreative(p, actor)
                && p.CreativeDirections?.LastOrDefault() is { Decision: null }))
            {
                var due = project.Routing?.Due ?? project.Due ?? today;
                items.Add(new MyDayItem(project.Id, project.Title, "Review creative handoff", due,
                    DueBucket(due, today), PersonName: actor.Name, Agency: project.ClientLabel,
                    Activity: "Review", PersonId: actor.PersonId, CreativeVersion: project.CreativeDirections!.Last().Version));
            }
        }

        if (actor.Can(P.Meetings)) AddMeetingItems(items, actor.PersonId, actor.Name, today);
        return OrderAgenda(items);
    }

    internal MyDayItem[] StudioAgenda(DateOnly today, string? personFilter = null, string? projectFilter = null,
        string? agencyFilter = null, string? activityFilter = null, DemoAccount? viewer = null)
    {
        var items = new List<MyDayItem>();
        if (viewer != null && !viewer.Can(P.StudioAgenda)) return [];
        var admin = viewer is { Role: DemoRole.Admin } ? viewer : Accounts.FirstOrDefault(member => member.Role == DemoRole.Admin);
        foreach (var project in Projects.Where(p => p.DeliveredOn is null))
        {
            if (project.EffectiveRoute == ProductionRoute.CreativeFirst && project.ApprovedHandoff is null
                && project.Routing?.Due is DateOnly creativeDue)
            {
                string ownerName = PersonName(project.Routing.LeadId);
                items.Add(new MyDayItem(project.Id, project.Title, "Creative handoff", creativeDue,
                    DueBucket(creativeDue, today), PersonName: ownerName, Agency: project.ClientLabel,
                    Activity: "Creative handoff", PersonId: project.Routing.LeadId));
            }

            if (project.CreativeDirections?.LastOrDefault() is { Decision: null } pendingCreative)
            {
                var due = project.Routing?.Due ?? today;
                items.Add(new MyDayItem(project.Id, project.Title, $"Review creative v{pendingCreative.Version}", due,
                    DueBucket(due, today), PersonName: admin?.Name ?? "Admin",
                    Agency: project.ClientLabel, Activity: "Review", PersonId: admin?.PersonId,
                    CreativeVersion: pendingCreative.Version));
            }

            if (project.Lead is string lead && project.Due is DateOnly deadline)
            {
                items.Add(new MyDayItem(project.Id, project.Title, "Final deadline", deadline,
                    DueBucket(deadline, today), PersonName: lead, Agency: project.ClientLabel,
                    Activity: "Deadline", PersonId: DesignPersonId(lead)));
            }

            foreach (var checkpoint in project.Checkpoints ?? [])
            {
                if (CheckpointOpen(project, checkpoint, checkpoint.Designer))
                    items.Add(new MyDayItem(project.Id, project.Title, checkpoint.Title, checkpoint.Due,
                        DueBucket(checkpoint.Due, today), checkpoint.Id, Time: checkpoint.DueTime, PersonName: checkpoint.Designer,
                        Agency: project.ClientLabel, Activity: "Checkpoint", PersonId: DesignPersonId(checkpoint.Designer)));
                else if (LatestCheckpointSubmission(project, checkpoint.Id) is { Decision: null } submission)
                    items.Add(new MyDayItem(project.Id, project.Title, $"Review {checkpoint.Title} · v{submission.Version}",
                        checkpoint.Due, DueBucket(checkpoint.Due, today), checkpoint.Id,
                        PersonName: admin?.Name ?? "Admin", Agency: project.ClientLabel,
                        Activity: "Review", PersonId: admin?.PersonId, CheckupVersion: submission.Version));
            }

            if (project.FinalSubmissions?.LastOrDefault() is { Decision: null } pendingFinal)
            {
                items.Add(new MyDayItem(project.Id, project.Title, $"Review final v{pendingFinal.Version}",
                    pendingFinal.SubmittedOn, DueBucket(pendingFinal.SubmittedOn, today),
                    PersonName: admin?.Name ?? "Admin", Agency: project.ClientLabel,
                    Activity: "Review", PersonId: admin?.PersonId, FinalVersion: pendingFinal.Version));
            }
        }

        foreach (var project in Projects)
        {
            foreach (var meeting in (project.Meetings ?? []).Where(m => m.Confirmed && !m.Cancelled
                && (viewer is null || CanOpenMeeting(m, viewer))))
            {
                if (meeting.Day >= today)
                {
                    var attendeeNames = meeting.Attendees.Select(PersonName).ToArray();
                    items.Add(new MyDayItem(project.Id, project.Title, $"Meeting · {meeting.Title}", meeting.Day,
                        DueBucket(meeting.Day, today), MeetingId: meeting.Id, Time: meeting.Time,
                        PersonName: attendeeNames.Length == 0 ? "Studio" : string.Join(", ", attendeeNames),
                        Agency: project.ClientLabel, Activity: "Meeting", AttendeeNames: attendeeNames));
                }
                foreach (var action in (meeting.Actions ?? []).Where(a => !a.Done
                    && (viewer is not { Role: DemoRole.Accountant } || a.OwnerId == viewer.PersonId)))
                {
                    items.Add(new MyDayItem(project.Id, project.Title, action.Title, action.Due,
                        DueBucket(action.Due, today), MeetingId: meeting.Id, MeetingActionId: action.Id,
                        PersonName: PersonName(action.OwnerId), Agency: project.ClientLabel,
                        Activity: "Meeting action", PersonId: action.OwnerId));
                }
            }
        }

        var filtered = items.Where(item =>
            (string.IsNullOrWhiteSpace(personFilter) || item.FilterPeople.Contains(personFilter, StringComparer.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(projectFilter) || item.ProjectTitle.Equals(projectFilter, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(agencyFilter) || item.Agency.Equals(agencyFilter, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(activityFilter) || item.Activity.Equals(activityFilter, StringComparison.OrdinalIgnoreCase)));

        return OrderAgenda(filtered);
    }

    private void AddMeetingItems(List<MyDayItem> items, string personId, string personName, DateOnly today)
    {
        foreach (var project in Projects)
            foreach (var meeting in (project.Meetings ?? []).Where(item => item.Confirmed && !item.Cancelled))
            {
                if (meeting.Day >= today && meeting.Attendees.Contains(personId))
                    items.Add(new(project.Id, project.Title, $"Meeting · {meeting.Title}", meeting.Day,
                        DueBucket(meeting.Day, today), MeetingId: meeting.Id, Time: meeting.Time,
                        PersonName: personName, Agency: project.ClientLabel, Activity: "Meeting", PersonId: personId));
                items.AddRange((meeting.Actions ?? []).Where(action => action.OwnerId == personId && !action.Done)
                    .Select(action => new MyDayItem(project.Id, project.Title, action.Title, action.Due,
                        DueBucket(action.Due, today), MeetingId: meeting.Id, MeetingActionId: action.Id,
                        PersonName: personName, Agency: project.ClientLabel, Activity: "Meeting action", PersonId: personId)));
            }
    }

    private static MyDayItem[] OrderAgenda(IEnumerable<MyDayItem> items) =>
        items.OrderBy(item => item.Due)
            .ThenBy(item => item.Time)
            .ThenBy(item => item.ProjectTitle, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string DueBucket(DateOnly due, DateOnly today) => (due.DayNumber - today.DayNumber) switch
    {
        < 0 => "Overdue",
        0 => "Today",
        <= 7 => "This week",
        _ => "Upcoming"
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
