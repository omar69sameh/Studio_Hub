using Xunit;
namespace StudioHub.Tests;

public class AgendaMoveTests : TemporaryStoreTest
{
    [Fact]
    public void TimedCheckpointCanReturnToTodayByDragOrUndo()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var today = DemoStore.CairoToday();
        var tomorrow = today.AddDays(1);
        var id = store.Create("Checkpoint return", "Agency", "Egypt", false, "Stand", "", [], "Brief", null).Id;
        store.Assign(id, "Mariam", [], tomorrow.AddDays(1));
        var checkpoint = store.SaveCheckpoint(id, null, "Draft", "Mariam", today, "Show layout", TimeOnly.MinValue);
        MyDayItem Read() => store.StudioAgenda(today, viewer: admin).Single(i => i.CheckpointId == checkpoint.Id);
        foreach (bool undo in new[] { false, true })
        {
            var original = Read();
            store.Reschedule(admin, original, tomorrow, original.Time);
            Assert.Equal(tomorrow, Read().Due);
            Assert.True(DemoStore.ValidAgendaSlot(original, today, original.Time));
            var moved = undo ? original with { Due = tomorrow } : Read();
            Assert.Throws<ArgumentException>(() => store.Reschedule(admin, moved, today.AddDays(-1), moved.Time));
            store.Reschedule(admin, moved, today, moved.Time);
            Assert.Equal(today, Read().Due);
            Assert.Equal(TimeOnly.MinValue, Read().Time);
        }
    }

    [Fact]
    public void MeetingCanReturnToEarlierTodayAtOriginalTime()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var today = DemoStore.CairoToday();
        var id = store.Create("Meeting return", "Agency", "Egypt", false, "Stand", "", [], "Brief", null).Id;
        var meeting = store.SaveMeeting(admin,id,new StudioMeeting(Guid.NewGuid(),"Morning","Other",admin.PersonId,
            [admin.PersonId],today,TimeOnly.MinValue,30,"Studio","","Agenda"),true);
        MyDayItem Read() => store.StudioAgenda(today,viewer:admin).Single(i=>i.MeetingId==meeting.Id);
        var original = Read();
        store.Reschedule(admin,original,today.AddDays(1),original.Time);
        Assert.True(DemoStore.ValidAgendaSlot(original, today, original.Time));
        Assert.Equal(today.AddDays(1), Read().Due);
        Assert.Throws<ArgumentException>(() => store.Reschedule(admin,Read(),today.AddDays(-1),meeting.Time));
        store.Reschedule(admin,Read(),today,meeting.Time);
        Assert.Equal(today,Read().Due);
        Assert.Equal(meeting.Time,Read().Time);
    }

    [Fact]
    public void ReschedulePreservesHistoryAndMeetingDetails()
    {
        using var store = TestAccounts.Open(storePath);
        var actor = TestAccounts.Find("admin@studiohub.example")!;
        var today = DemoStore.CairoToday();
        var due = today.AddDays(2);
        var later = today.AddDays(9);
        var id = store.Create("Fern Hall", "Agency", "Egypt", false, "Stand", "", [], "Brief", null).Id;
        store.Assign(id, "Mariam", [], due);
        store.SaveCheckpoint(id,null,"Show draft","Mariam",due,"Keep",new TimeOnly(10,30));
        var meeting = store.SaveMeeting(actor,id,new StudioMeeting(Guid.NewGuid(),"Catch up","Other",actor.PersonId,
            [actor.PersonId],due,new TimeOnly(11,0),45,"Studio","","Agenda"),true);
        store.SaveMeetingMinutes(actor,id,meeting.Id,"Notes","Recap",true);
        store.AddMeetingAction(actor,id,meeting.Id,"Follow up",actor.PersonId,due);
        MyDayItem Get(string type) => store.StudioAgenda(today,viewer:actor).Single(i=>i.ProjectId==id && i.Activity==type);
        var deadline = Get("Deadline");
        Assert.Throws<ArgumentException>(()=>store.Reschedule(actor,deadline,today.AddDays(-1),null));
        Assert.Throws<ArgumentException>(()=>store.Reschedule(TestAccounts.Find("creative@studiohub.example")!,deadline,later,null));
        foreach(var type in new[]{"Deadline","Meeting","Meeting action","Checkpoint"})
        {
            var item = Get(type);
            store.Reschedule(actor,item,later,item.Time);
            Assert.Equal(later,Get(type).Due);
            Assert.Equal(item.Time,Get(type).Time);
            Assert.Throws<ArgumentException>(()=>store.Reschedule(actor,item,due,item.Time));
        }
        var saved=store.Projects.Single(p=>p.Id==id);
        Assert.Equal(due,saved.InitialDeadline);
        Assert.Equal("Keep",saved.Checkpoints!.Single().Expected);
        Assert.Equal("Recap",saved.Meetings!.Single().PublishedMinutes);
        Assert.Equal(meeting.Attendees,saved.Meetings!.Single().Attendees);
        store.SaveCreativeRouting(id,ProductionRoute.CreativeFirst,"person-harhash",[],due,[],actor);
        store.Reschedule(actor,Get("Creative handoff"),later,null);
        Assert.Equal(later,Get("Creative handoff").Due);
    }
}
