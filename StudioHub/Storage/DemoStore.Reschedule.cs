namespace StudioHub;

internal sealed partial class DemoStore
{
    internal static bool CanReschedule(DemoAccount actor, MyDayItem item) =>
        actor.Can(P.Agenda) && (item.Activity switch
        {
            "Meeting" or "Meeting action" => actor.Can(P.ManageMeetings),
            "Deadline" or "Creative handoff" => actor.Can(P.Assign),
            "Checkpoint" => actor.Can(P.ScheduleCheckups),
            _ => false
        });

    internal static bool ValidAgendaSlot(MyDayItem item, DateOnly date, TimeOnly? time)
    {
        var now = InCairo(DateTimeOffset.UtcNow).DateTime;
        var today = DateOnly.FromDateTime(now);
        // A date-only move can restore an earlier meeting or checkpoint today without changing its clock time.
        return date > today || date == today && (time == null || time > TimeOnly.FromDateTime(now)
            || (item.Activity is "Meeting" or "Checkpoint") && time == item.Time);
    }

    internal void Reschedule(DemoAccount actor, MyDayItem item, DateOnly date, TimeOnly? time)
    {
        if (!CanReschedule(actor, item) || sessionId != null && sessionId != actor.PersonId)
            throw new ArgumentException("You cannot reschedule this item.");
        var today = CairoToday();
        var visible = actor.Can(P.StudioAgenda) ? StudioAgenda(today, viewer: actor, includeBoardCompletions: true) : MyDayFor(actor, today);
        if (!visible.Any(i => i.ProjectId == item.ProjectId && i.Activity == item.Activity &&
            i.MeetingId == item.MeetingId && i.MeetingActionId == item.MeetingActionId &&
            i.CheckpointId == item.CheckpointId && i.Due == item.Due && i.Time == item.Time &&
            i.Task == item.Task && i.PersonName == item.PersonName))
            throw new ArgumentException("The schedule changed. Reopen the agenda and try again.");
        if (!ValidAgendaSlot(item, date, time))
            throw new ArgumentException("Choose a future date or time.");
        if (item.Activity == "Meeting" && time == null)
            throw new ArgumentException("Choose a meeting time.");
        if (date == item.Due && time == item.Time) return;
        var project = Projects.First(p => p.Id == item.ProjectId);
        switch (item.Activity)
        {
            case "Deadline":
                if (project.DeliveredOn != null) throw new ArgumentException("This project is already completed.");
                if (project.AgendaStage == null && project.Due == null)
                    project = project with { StageHistory = [.. project.StageHistory ?? [], new(HoldLane, actor.PersonId, DateTimeOffset.UtcNow, today)] };
                if (project.Lead == null)
                    Replace(project with { Due = date, InitialDeadline = project.InitialDeadline ?? date });
                else Assign(project.Id, project.Lead, project.Contributors ?? [], date, actorId: actor.PersonId);
                break;
            case "Creative handoff":
                RequireSession(P.Assign);
                var r = project.Routing!;
                SaveCreativeRouting(project.Id, r.Route, r.LeadId, r.ContributorIds, date, r.ReviewerIds, actor);
                break;
            case "Checkpoint":
                var c = project.Checkpoints!.First(x => x.Id == item.CheckpointId);
                SaveCheckpoint(project.Id, c.Id, c.Title, c.Designer, date, c.Expected, time);
                break;
            case "Meeting":
            case "Meeting action":
                RequireSession(P.ManageMeetings);
                var meeting = project.Meetings!.First(x => x.Id == item.MeetingId);
                if (item.MeetingActionId is not Guid id)
                {
                    SaveMeeting(actor, project.Id, meeting with { Day = date, Time = time!.Value }, true);
                    break;
                }
                var action = meeting.Actions!.First(x => x.Id == id);
                var actions = meeting.Actions!.Select(x => x.Id == id ? x with { Due = date } : x).ToArray();
                SaveMeetingRecord(project, meeting with { Actions = actions },
                    MeetingNotices(meeting, [action.OwnerId], $"{action.Title} now due {Project.FormatDate(date)}", id));
                break;
        }
    }
}
