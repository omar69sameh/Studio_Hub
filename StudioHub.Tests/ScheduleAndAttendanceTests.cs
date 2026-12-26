using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace StudioHub.Tests;

public sealed class ScheduleAndAttendanceTests : TemporaryStoreTest
{

    [Fact]
    public void NamedAccountsSkipPersonalPromptsWithoutLosingAdminReviewOrChangingTime()
    {
        using var store = new DemoStore(storePath);
        var at = new DateTimeOffset(DateTime.Today.AddDays(-2).AddHours(10));
        var designer = store.Accounts.Single(a => a.PersonId == "person-bassel");
        var original = store.RecordArrival(designer, at);
        Assert.Single(store.MissingDeparturePrompts(designer, DateTime.Now));
        store.CorrectDeparture(designer, original, new TimeOnly(18, 0), false);
        foreach (string id in new[] { "person-ziad", "person-rashidi", "person-hossny" })
        {
            var member = store.Accounts.Single(a => a.PersonId == id);
            store.RecordArrival(member, at);
            Assert.Empty(store.MissingDeparturePrompts(member, DateTime.Now));
            Assert.Null(store.TodayAttendanceFor(member, original.Date)!.DepartureAt);
            if (member.Role == DemoRole.Admin) Assert.Single(store.PendingReviews(member));
        }
    }

    [Fact]
    public void BoardStatusPersistsAndAdminCompletionRequiresConfirmation()
    {
        var today = DemoStore.CairoToday();
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        string id;
        using (var store = TestAccounts.Open(storePath))
        {
            id = store.Create("Board move", "Agency", "Egypt", false, "Stand", "", [], null, null).Id;
            store.Assign(id, "Mariam", [], today.AddDays(3));
            var item = store.StudioAgenda(today, viewer: admin).Single(i => i.ProjectId == id && i.Activity == "Deadline");
            store.SetBoardLane(admin, item, DemoStore.VariationsLane, terms: new(500, "EGP"));
            Assert.Equal(DemoStore.VariationsLane, store.Projects.Single(p => p.Id == id).Status);
            store.SetBoardLane(admin, item, DemoStore.HoldLane);
            Assert.Equal(DemoStore.HoldLane, store.Projects.Single(p => p.Id == id).Status);
            Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin, item, DemoStore.CompletedLane));
            Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin with { Role = DemoRole.Designer }, item, DemoStore.CompletedLane, true));
            store.SetBoardLane(admin, item, DemoStore.CompletedLane, true);
        }
        using var reopened = TestAccounts.Open(storePath);
        var project = reopened.Projects.Single(p => p.Id == id);
        var deadline = reopened.StudioAgenda(today, viewer: admin, includeBoardCompletions: true).Single(i => i.ProjectId == id && i.Activity == "Deadline");
        Assert.Equal(DemoStore.CompletedLane, DemoStore.BoardLane(project, deadline, today));
        Assert.Equal(today, project.DeliveredOn);
        Assert.Equal(DemoStore.CompletedLane, project.Status);
        Assert.Single(project.Notices ?? [], notice => notice.Kind == ProjectNoticeKind.FeesReady);
        Assert.Single(DemoStore.HoldsThrough(project, today));
        Assert.True(project.InDefaultProjectView(today.AddDays(6)));
        Assert.False(project.InDefaultProjectView(today.AddDays(7)));
        Assert.Contains(reopened.StudioAgenda(today.AddDays(6), viewer: admin, includeBoardCompletions: true),
            i => i.ProjectId == id && i.Activity == "Deadline");
        Assert.DoesNotContain(reopened.StudioAgenda(today.AddDays(7), viewer: admin, includeBoardCompletions: true),
            i => i.ProjectId == id);
        Assert.Contains(reopened.Projects, p => p.Id == id);
        Assert.DoesNotContain(reopened.StudioAgenda(today, viewer: admin), i => i.ProjectId == id);
        reopened.SetBoardLane(admin, deadline, DemoStore.ProjectsLane);
        var active = reopened.Projects.Single(p => p.Id == id);
        Assert.Null(active.DeliveredOn);
        Assert.True(active.InDefaultProjectView(today.AddDays(30)));
        Assert.Equal("In progress", active.Status);
        Assert.Equal(today.AddDays(3), deadline.Due);
    }

    [Fact]
    public void CreativeMyDay_AndStudioAgendaFilters_ReturnExpectedBucketsAndActivities()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var creative = TestAccounts.Find("creative@studiohub.example")!;
        var today = DemoStore.CairoToday();

        var project = store.Create("Expo Pavilion", "Oasis Agency", "UAE", false, "Creative booth.", "", [], "Booth", null);
        store.SaveCreativeRouting(project.Id, ProductionRoute.CreativeFirst, "person-harhash", [], today.AddDays(2), [], admin);
        store.Assign(project.Id, "Mariam", [], today.AddDays(10));

        var creativeItems = store.MyDayFor(creative, today);
        Assert.Contains(creativeItems, i => i.ProjectId == project.Id && i.Activity == "Creative handoff" && i.When == "This week");

        var filtered = store.StudioAgenda(today, agencyFilter: "Oasis Agency", activityFilter: "Creative handoff");
        Assert.Single(filtered);
        Assert.Equal("Harhash", filtered[0].PersonName);
        Assert.Equal("Expo Pavilion", filtered[0].ProjectTitle);
    }

    [Fact]
    public void AutomaticArrivalPreservesFirstTimeAndOvernightDeparture()
    {
        var actor = TestAccounts.Find("creative@studiohub.example")!;
        using var store = TestAccounts.Open(storePath);
        var first = new DateTimeOffset(2026, 12, 14, 10, 30, 45, TimeSpan.FromHours(2));
        store.AutoArrive(actor, first);
        store.AutoArrive(actor, first.AddMinutes(30));
        var overnight = first.AddHours(15);
        store.AutoArrive(actor, overnight);
        Assert.Equal(first, store.ClockRecord(actor, overnight.DateTime)?.ArrivalAt);
        store.RecordDeparture(actor, overnight);
        var next = first.AddDays(1);
        store.AutoArrive(actor, next);
        store.RecordDeparture(actor, next.AddHours(8));
        store.AutoArrive(actor, next.AddHours(9));
        Assert.Equal(next, store.ClockRecord(actor, next.DateTime)?.ArrivalAt);
        Assert.Equal(next.AddHours(8), store.ClockRecord(actor, next.DateTime)?.DepartureAt);
    }

    [Fact]
    public void Attendance_RecordsLocalArrivalDepartureAndPersistsAcrossReload()
    {
        var creative = TestAccounts.Find("creative@studiohub.example")!;
        var arrivalTime = new DateTimeOffset(2026, 12, 14, 10, 30, 45, TimeSpan.FromHours(2));
        var departureTime = new DateTimeOffset(2026, 12, 14, 18, 15, 10, TimeSpan.FromHours(2));

        using (var store = TestAccounts.Open(storePath))
        {
            var arrived = store.RecordArrival(creative, arrivalTime);
            Assert.Equal("10:30:45 AM", arrived.ArrivalLabel);
            Assert.Equal("—", arrived.DepartureLabel);

            Assert.Throws<ArgumentException>(() => store.RecordArrival(creative, arrivalTime.AddMinutes(5)));

            var departed = store.RecordDeparture(creative, departureTime);
            Assert.Equal("6:15:10 PM", departed.DepartureLabel);
        }

        using (var reloaded = TestAccounts.Open(storePath))
        {
            var todayRecord = reloaded.TodayAttendanceFor(creative, new DateOnly(2026, 12, 14));
            Assert.NotNull(todayRecord);
            Assert.Equal("10:30:45 AM", todayRecord!.ArrivalLabel);
            Assert.Equal("6:15:10 PM", todayRecord.DepartureLabel);
        }
    }

    [Fact]
    public void MissingDepartureRequiresIndependentReviewAndCountsOnlyApprovedTime()
    {
        var employee = TestAccounts.Find("designer@studiohub.example")!;
        var manager = TestAccounts.Find("admin@studiohub.example")!;
        var start = new DateTimeOffset(new DateTime(2025, 12, 31, 10, 0, 0));
        var cutoff = start.AddHours(21);
        using (var store = TestAccounts.Open(storePath))
        {
            var row = store.RecordArrival(employee, start);
            Assert.Throws<ArgumentException>(() => store.CorrectDeparture(employee, row, new(18, 0), false, cutoff.AddSeconds(-1)));
            Assert.Throws<ArgumentException>(() => store.CorrectDeparture(employee, row, new(9, 0), false, cutoff));
            store.CorrectDeparture(employee, row, new(18, 0), false, cutoff);
            Assert.Throws<ArgumentException>(() => store.CorrectDeparture(employee, row, new(19, 0), false, cutoff));
        }
        using var reopened = TestAccounts.Open(storePath);
        var request = Assert.Single(reopened.PendingReviews(manager));
        AttendanceReportDay Day() => reopened.BuildAttendanceReport(request.Date, new(10, 0), DemoStore.DefaultAttendanceDays)
            .Days.Single(d => d.PersonId == employee.PersonId && d.Date == request.Date);
        Assert.Equal("Pending approval", Day().Status);
        Assert.Null(Day().Worked);
        Assert.Throws<ArgumentException>(() => reopened.CorrectDeparture(employee, request, new(19, 0), true, cutoff));
        Assert.Throws<ArgumentException>(() => reopened.CorrectDeparture(employee with { Role = DemoRole.Admin }, request, new(19, 0), true, cutoff));
        reopened.CorrectDeparture(manager, request, new(19, 0), true, cutoff);
        Assert.Empty(reopened.PendingReviews(manager));
        Assert.Equal(TimeSpan.FromHours(9), Day().Worked);
        Assert.Equal(TimeSpan.FromHours(1), Day().Overtime);
        Assert.Throws<ArgumentException>(() => reopened.CorrectDeparture(manager, request, new(18, 0), true, cutoff));
    }

    [Fact]
    public void OvernightClockOutBeforeSevenBelongsToPreviousShift()
    {
        using var store = TestAccounts.Open(storePath);
        var employee = TestAccounts.Find("designer@studiohub.example")!;
        var start = new DateTimeOffset(new DateTime(2025, 12, 31, 20, 0, 0));
        var row = store.RecordArrival(employee, start);
        Assert.Equal(row.Date, store.RecordDeparture(employee, start.AddHours(6)).Date);
    }

    [Fact]
    public void MonthlyAttendanceWorkbook_UsesScheduledDaysAndPreservesTypedDatesAndTimes()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var designer = TestAccounts.Find("designer@studiohub.example")!;

        // 1 day on time (09:50:00), 1 day 1h 30m late (11:30:00), 1 day 30m late (10:30:00) => 2 days late, 2.00 hours late
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 1, 9, 50, 0, TimeSpan.FromHours(2)));
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 2, 11, 30, 0, TimeSpan.FromHours(2)));
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 3, 10, 30, 0, TimeSpan.FromHours(2)));

        var req = store.RequestLeave(designer, new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 11),
            "Family trip", new BriefAttachment("note.txt", [1, 2, 3]));
        store.DecideLeave(admin, req.Id, true, "Approved");
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.FromHours(2)));
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.FromHours(2)));

        store.RecordDeparture(designer, new DateTimeOffset(2026, 12, 1, 19, 20, 0, TimeSpan.FromHours(2)));
        store.RecordDeparture(designer, new DateTimeOffset(2026, 12, 2, 18, 30, 0, TimeSpan.FromHours(2)));
        store.RecordDeparture(designer, new DateTimeOffset(2026, 12, 9, 17, 0, 0, TimeSpan.FromHours(2)));
        store.RecordDeparture(designer, new DateTimeOffset(2026, 12, 11, 22, 0, 0, TimeSpan.FromHours(2)));

        var report = store.BuildAttendanceReport(new DateOnly(2026, 12, 18), new TimeOnly(10, 0), DemoStore.DefaultAttendanceDays);
        var mariam = report.Summary.Single(r => r.PersonId == designer.PersonId);
        Assert.Equal(5, mariam.DaysPresent);
        Assert.Equal(2, mariam.DaysOff);
        Assert.Equal(2, mariam.DaysLate);
        Assert.Equal(TimeSpan.FromHours(2), mariam.TotalLate);

        Assert.Equal(TimeSpan.FromHours(25.5), mariam.TotalWorked);
        Assert.Equal(TimeSpan.FromHours(1.5), mariam.TotalOvertime);
        Assert.Equal(1, mariam.MissingExits);
        var days = report.Days.Where(d => d.PersonId == designer.PersonId).ToDictionary(d => d.Date.Day);
        Assert.Equal(TimeSpan.Zero, days[2].Overtime);
        Assert.Null(days[3].Worked);
        Assert.Null(days[3].Overtime);
        Assert.Null(days[10].Worked);
        Assert.Equal(TimeSpan.Zero, days[9].Overtime);
        Assert.Equal(TimeSpan.Zero, days[11].Overtime);

        string workbook = Path.Combine(tempDir, "attendance.xlsx");
        AttendanceWorkbook.Write(workbook, report);
        AttendanceWorkbook.Write(workbook, report);
        using var archive = ZipFile.OpenRead(workbook);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var summary = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cells = XDocument.Load(summary).Descendants(ns + "row")
            .Single(row => row.Elements().First().Value == store.EmployeeId(designer.PersonId)).Elements().ToArray();
        Assert.Equal("Mariam", cells[1].Value);
        Assert.Equal("2", cells[3].Value);
        Assert.Equal("2", cells[4].Value);
        Assert.Equal("2", cells[5].Value);
        Assert.Equal("5", cells[5].Attribute("s")?.Value);
        Assert.Equal("4", cells[6].Attribute("s")?.Value);
        Assert.Equal(2, (double)cells[6].Element(ns + "v")! * 24, 6);
        Assert.Equal(25.5, (double)cells[7].Element(ns + "v")! * 24, 6);
        Assert.Equal(1.5, (double)cells[8].Element(ns + "v")! * 24, 6);
        Assert.Equal("1", cells[9].Value);
        using var daily = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var sheet = XDocument.Load(daily);
        var first = sheet.Descendants(ns + "row").First(row => row.Elements().First().Value == store.EmployeeId(designer.PersonId)).Elements().ToArray();
        Assert.Equal(9.5, (double)first[7].Element(ns + "v")! * 24, 6);
        Assert.Equal(1.5, (double)first[8].Element(ns + "v")! * 24, 6);
        Assert.Contains(sheet.Descendants(ns + "c"),
            cell => cell.Attribute("s")?.Value == "3" && cell.Element(ns + "v") is not null);
    }
}
