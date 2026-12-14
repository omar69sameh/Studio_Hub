using System.IO;
using System.Text;
using Xunit;

namespace StudioHub.Tests;

public sealed class ScheduleAndAttendanceTests : IDisposable
{
    private readonly string tempDir;
    private readonly string storePath;

    public ScheduleAndAttendanceTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"studiohub-f6-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        storePath = Path.Combine(tempDir, "projects.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }

    [Fact]
    public void CreativeMyDay_AndStudioAgendaFilters_ReturnExpectedBucketsAndActivities()
    {
        using var store = new DemoStore(storePath);
        var admin = DemoAccount.Find("admin@studiohub.example")!;
        var creative = DemoAccount.Find("creative@studiohub.example")!;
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
    public void Attendance_RecordsLocalArrivalDepartureAndPersistsAcrossReload()
    {
        var creative = DemoAccount.Find("creative@studiohub.example")!;
        var arrivalTime = new DateTimeOffset(2026, 12, 14, 10, 30, 45, TimeSpan.FromHours(2));
        var departureTime = new DateTimeOffset(2026, 12, 14, 18, 15, 10, TimeSpan.FromHours(2));

        using (var store = new DemoStore(storePath))
        {
            var arrived = store.RecordArrival(creative, arrivalTime);
            Assert.Equal("10:30:45", arrived.ArrivalLabel);
            Assert.Equal("—", arrived.DepartureLabel);

            Assert.Throws<ArgumentException>(() => store.RecordArrival(creative, arrivalTime.AddMinutes(5)));

            var departed = store.RecordDeparture(creative, departureTime);
            Assert.Equal("18:15:10", departed.DepartureLabel);
        }

        using (var reloaded = new DemoStore(storePath))
        {
            var todayRecord = reloaded.TodayAttendanceFor(creative, new DateOnly(2026, 12, 14));
            Assert.NotNull(todayRecord);
            Assert.Equal("10:30:45", todayRecord!.ArrivalLabel);
            Assert.Equal("18:15:10", todayRecord.DepartureLabel);
        }
    }

    [Fact]
    public void MonthlyAttendanceSummary_AndCsv_ComputeDaysOffDaysLateAndHoursLate()
    {
        using var store = new DemoStore(storePath);
        var admin = DemoAccount.Find("admin@studiohub.example")!;
        var designer = DemoAccount.Find("designer@studiohub.example")!;

        // 1 day on time (09:50:00), 1 day 1h 30m late (11:30:00), 1 day 30m late (10:30:00) => 2 days late, 2.00 hours late
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 1, 9, 50, 0, TimeSpan.FromHours(2)));
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 2, 11, 30, 0, TimeSpan.FromHours(2)));
        store.RecordArrival(designer, new DateTimeOffset(2026, 12, 3, 10, 30, 0, TimeSpan.FromHours(2)));

        // Approved leave of 2 days in December 2026
        var req = store.RequestLeave(designer, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 11),
            "Family trip", new BriefAttachment("note.txt", [1, 2, 3]));
        store.DecideLeave(admin, req.Id, true, "Approved");

        var summary = store.MonthlyAttendanceSummary(2026, 12);
        var mariam = summary.Single(r => r.PersonId == designer.PersonId);
        Assert.Equal(3, mariam.DaysPresent);
        Assert.Equal(2, mariam.DaysOff);
        Assert.Equal(2, mariam.DaysLate);
        Assert.Equal(2.00, mariam.HoursLate);
        Assert.Equal("02:00:00", mariam.LateFormatted);

        string csvPath = Path.Combine(tempDir, "attendance.csv");
        AttendanceCsv.Write(csvPath, 2026, 12, summary, store.MonthlyAttendanceLogs(2026, 12));
        string csv = File.ReadAllText(csvPath, Encoding.UTF8);

        Assert.Contains("Person ID,Team member,Month,Days present,Days off,Days late,Hours late,Late duration (HH:mm:ss)", csv);
        Assert.Contains("\"Mariam\",\"2026-12\",3,2,2,2.00,\"02:00:00\"", csv);
        Assert.Contains("\"11:30:00\"", csv);
    }
}
