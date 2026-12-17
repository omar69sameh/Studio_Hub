using System.Globalization;

namespace StudioHub;

public sealed record MeetingAction(Guid Id, string Title, string OwnerId, DateOnly Due, bool Done = false);
public sealed record StudioMeeting(Guid Id, string Title, string Type, string OrganizerId, string[] Attendees,
    DateOnly Day, TimeOnly Time, int Minutes, string Location, string Guests, string Agenda, bool Confirmed = false,
    bool Cancelled = false, string Notes = "", string Recap = "", string? PublishedMinutes = null, MeetingAction[]? Actions = null)
{
    public string Schedule => $"{Project.FormatDate(Day)} · {Time.ToString("h:mm tt", CultureInfo.InvariantCulture)} Cairo";
    public string Status => Cancelled ? "Cancelled" : Confirmed ? "Confirmed" : "Draft";
}
public sealed record MeetingRow(string ProjectId, string ProjectTitle, StudioMeeting Meeting)
{
    public string Title => Meeting.Title;
    public string Schedule => Meeting.Schedule;
    public string Status => Meeting.Status;
}

internal sealed partial class DemoStore
{
    internal MeetingRow[] MeetingsFor(DemoAccount actor) => Projects
        .SelectMany(project => (project.Meetings ?? []).Where(meeting => CanOpenMeeting(meeting, actor))
            .Select(meeting => new MeetingRow(project.Id, project.Title, meeting)))
        .OrderBy(row => row.Meeting.Cancelled).ThenBy(row => row.Meeting.Day).ThenBy(row => row.Meeting.Time).ToArray();

    private static bool CanOpenMeeting(StudioMeeting meeting, DemoAccount actor) => actor.Can(P.ManageMeetings)
        || actor.Can(P.Meetings) && meeting.Confirmed && (meeting.Attendees.Contains(actor.PersonId)
            || meeting.Actions?.Any(action => action.OwnerId == actor.PersonId) == true);

    internal StudioMeeting SaveMeeting(DemoAccount admin, string projectId, StudioMeeting input, bool confirm)
    {
        admin.Require(P.ManageMeetings);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Choose a project.");
        var previous = project.Meetings?.FirstOrDefault(meeting => meeting.Id == input.Id);
        if (previous is { Cancelled: true })
            throw new ArgumentException("This meeting was cancelled.");
        if (string.IsNullOrWhiteSpace(input.Title) || input.Minutes is < 1 or > 1440)
            throw new ArgumentException("Enter a title and a duration between 1 and 1,440 minutes.");
        var meeting = input with
        {
            Title = input.Title.Trim(), OrganizerId = previous?.OrganizerId ?? admin.PersonId,
            Attendees = input.Attendees.Distinct().ToArray(), Confirmed = confirm || previous?.Confirmed == true,
            Notes = previous?.Notes ?? "", Recap = previous?.Recap ?? "",
            PublishedMinutes = previous?.PublishedMinutes, Actions = previous?.Actions
        };
        string? message = !meeting.Confirmed ? null : previous?.Confirmed != true ? "Meeting confirmed"
            : previous.Day != meeting.Day || previous.Time != meeting.Time || previous.Minutes != meeting.Minutes
                || previous.Location != meeting.Location || !previous.Attendees.SequenceEqual(meeting.Attendees) ? "Meeting updated" : null;
        SaveMeetingRecord(project, meeting, message is null ? [] : MeetingNotices(meeting, meeting.Attendees, message));
        return meeting;
    }

    internal void CancelMeeting(DemoAccount admin, string projectId, Guid id)
    {
        admin.Require(P.ManageMeetings);
        var (project, meeting) = FindMeeting(projectId, id);
        if (meeting.Cancelled)
            return;
        SaveMeetingRecord(project, meeting with { Cancelled = true }, meeting.Confirmed
            ? MeetingNotices(meeting, meeting.Attendees.Concat((meeting.Actions ?? []).Select(item => item.OwnerId)), "Meeting cancelled") : []);
    }

    internal void SaveMeetingMinutes(DemoAccount admin, string projectId, Guid id, string notes, string recap, bool confirm)
    {
        admin.Require(P.ManageMeetings);
        var (project, meeting) = FindMeeting(projectId, id);
        if (!meeting.Confirmed || meeting.Cancelled)
            throw new ArgumentException("Confirm the meeting before saving minutes.");
        if (confirm && string.IsNullOrWhiteSpace(recap))
            throw new ArgumentException("Enter the minutes before confirming.");
        SaveMeetingRecord(project, meeting with { Notes = notes.Trim(), Recap = recap.Trim(),
            PublishedMinutes = confirm ? recap.Trim() : meeting.PublishedMinutes }, []);
    }

    internal void AddMeetingAction(DemoAccount admin, string projectId, Guid id, string title, string ownerId, DateOnly due)
    {
        admin.Require(P.ManageMeetings);
        var (project, meeting) = FindMeeting(projectId, id);
        if (meeting.Cancelled || string.IsNullOrWhiteSpace(meeting.PublishedMinutes))
            throw new ArgumentException("Confirm the minutes before assigning an action.");
        if (string.IsNullOrWhiteSpace(title) || !Team.Any(person => person.Active && person.Id == ownerId))
            throw new ArgumentException("Enter an action and choose an active owner.");
        var action = new MeetingAction(Guid.NewGuid(), title.Trim(), ownerId, due);
        SaveMeetingRecord(project, meeting with { Actions = [.. meeting.Actions ?? [], action] },
            MeetingNotices(meeting, [ownerId], $"Action assigned: {action.Title}", action.Id));
    }

    internal void CompleteMeetingAction(DemoAccount actor, string projectId, Guid id, Guid actionId)
    {
        var (project, meeting) = FindMeeting(projectId, id);
        var action = meeting.Actions?.FirstOrDefault(item => item.Id == actionId);
        if (meeting.Cancelled || action is null || (!actor.Can(P.ManageMeetings) && actor.PersonId != action.OwnerId))
            throw new ArgumentException("This action is unavailable.");
        SaveMeetingRecord(project, meeting with { Actions = meeting.Actions!.Select(item =>
            item.Id == actionId ? item with { Done = true } : item).ToArray() }, []);
    }

    private (Project Project, StudioMeeting Meeting) FindMeeting(string projectId, Guid id)
    {
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Choose a project.");
        var meeting = project.Meetings?.FirstOrDefault(item => item.Id == id) ?? throw new ArgumentException("Choose a meeting.");
        return (project, meeting);
    }

    private void SaveMeetingRecord(Project project, StudioMeeting meeting, IEnumerable<ProjectNotice> notices) =>
        Replace(project with
        {
            Meetings = [.. (project.Meetings ?? []).Where(item => item.Id != meeting.Id), meeting],
            Notices = [.. project.Notices ?? [], .. notices]
        });

    private static IEnumerable<ProjectNotice> MeetingNotices(StudioMeeting meeting, IEnumerable<string> people,
        string message, Guid? action = null)
    {
        var now = DateTimeOffset.UtcNow;
        return people.Where(person => person != meeting.OrganizerId).Distinct().Select(person =>
            new ProjectNotice(Guid.NewGuid(), ProjectNoticeKind.Meeting, null, $"{message} · {meeting.Title} · {meeting.Schedule}",
                now, RecipientPersonId: person, MeetingId: meeting.Id, MeetingActionId: action));
    }
}
