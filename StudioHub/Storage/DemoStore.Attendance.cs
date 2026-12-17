using System.Globalization;
using System.IO;
using System.Text.Json;

namespace StudioHub;

public sealed record AttendanceRecord(
    string PersonId,
    string PersonName,
    DateOnly Date,
    DateTimeOffset? ArrivalAt,
    DateTimeOffset? DepartureAt)
{
    public string DateLabel => Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string ArrivalLabel => ArrivalAt?.ToString("h:mm:ss tt", CultureInfo.InvariantCulture) ?? "—";
    public string DepartureLabel => DepartureAt?.ToString("h:mm:ss tt", CultureInfo.InvariantCulture) ?? "—";

    public TimeSpan LateDuration(TimeOnly shiftStart)
    {
        if (ArrivalAt is not DateTimeOffset arrival)
            return TimeSpan.Zero;
        var localTime = TimeOnly.FromDateTime(arrival.DateTime);
        return localTime > shiftStart ? localTime - shiftStart : TimeSpan.Zero;
    }
}

public sealed record MonthlyAttendanceRow(
    string PersonId,
    string PersonName,
    int DaysPresent,
    int DaysOff,
    int DaysLate,
    TimeSpan TotalLate)
{
    public double HoursLate => Math.Round(TotalLate.TotalHours, 2);
    public string LateFormatted => $"{(int)TotalLate.TotalHours:00}:{TotalLate.Minutes:00}:{TotalLate.Seconds:00}";
}

internal sealed partial class DemoStore
{
    internal static readonly TimeOnly DefaultShiftStart = new(10, 0, 0);
    private string AttendancePath => filePath + ".attendance.json";
    internal IReadOnlyList<AttendanceRecord> Attendance { get; private set; } = [];

    private void LoadAttendance()
    {
        if (!File.Exists(AttendancePath))
        {
            Attendance = [];
            return;
        }
        using var data = File.OpenRead(AttendancePath);
        Attendance = JsonSerializer.Deserialize<List<AttendanceRecord>>(data, JsonOptions) ?? [];
    }

    private void SaveAttendance(IReadOnlyList<AttendanceRecord> records)
    {
        WriteData(AttendancePath, records);
        Attendance = records;
    }

    internal AttendanceRecord? TodayAttendanceFor(DemoAccount actor, DateOnly? today = null)
    {
        var day = today ?? DateOnly.FromDateTime(DateTimeOffset.Now.LocalDateTime);
        return Attendance.FirstOrDefault(r => r.PersonId == actor.PersonId && r.Date == day);
    }

    internal AttendanceRecord RecordArrival(DemoAccount actor, DateTimeOffset? timestamp = null)
    {
        actor.Require(P.Attendance);
        ProtectDeveloper(actor.PersonId);
        var now = AtSecond(timestamp ?? DateTimeOffset.Now);
        var today = DateOnly.FromDateTime(now.DateTime);
        var list = Attendance.ToList();
        int idx = list.FindIndex(r => r.PersonId == actor.PersonId && r.Date == today);

        if (idx >= 0 && list[idx].ArrivalAt is DateTimeOffset existing)
            throw new ArgumentException($"Arrival already recorded today at {existing.ToString("h:mm:ss tt", CultureInfo.InvariantCulture)}.");

        var updated = idx >= 0
            ? list[idx] with { ArrivalAt = now }
            : new AttendanceRecord(actor.PersonId, actor.Name, today, now, null);

        if (idx >= 0)
            list[idx] = updated;
        else
            list.Add(updated);

        SaveAttendance(list);
        Audit("Arrival recorded", actor.PersonId, [new("Arrival", null, updated.ArrivalLabel)]);
        return updated;
    }

    internal AttendanceRecord RecordDeparture(DemoAccount actor, DateTimeOffset? timestamp = null)
    {
        actor.Require(P.Attendance);
        ProtectDeveloper(actor.PersonId);
        var now = AtSecond(timestamp ?? DateTimeOffset.Now);
        var today = DateOnly.FromDateTime(now.DateTime);
        var list = Attendance.ToList();
        int idx = list.FindIndex(r => r.PersonId == actor.PersonId && r.Date == today);

        if (idx < 0 || list[idx].ArrivalAt is not DateTimeOffset arrival)
            throw new ArgumentException("Record your arrival before recording departure.");
        if (list[idx].DepartureAt is DateTimeOffset existing)
            throw new ArgumentException($"Departure already recorded today at {existing.ToString("h:mm:ss tt", CultureInfo.InvariantCulture)}.");
        if (now < arrival)
            throw new ArgumentException("Departure cannot be earlier than arrival. Check the computer clock.");

        var updated = list[idx] with { DepartureAt = now };
        list[idx] = updated;
        SaveAttendance(list);
        Audit("Departure recorded", actor.PersonId, [new("Departure", null, updated.DepartureLabel)]);
        return updated;
    }

    private static DateTimeOffset AtSecond(DateTimeOffset time) =>
        time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));

    internal static readonly IReadOnlySet<DayOfWeek> DefaultAttendanceDays = new HashSet<DayOfWeek>
    {
        DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday
    };

    internal AttendanceReport BuildAttendanceReport(DateOnly month, TimeOnly shiftStart, IReadOnlySet<DayOfWeek> workdays)
    {
        var monthStart = new DateOnly(month.Year, month.Month, 1);
        var monthEnd = monthStart.AddDays(DateTime.DaysInMonth(month.Year, month.Month) - 1);

        var people = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var person in Team)
            people[person.Id] = person.Name;
        foreach (var record in Attendance.Where(row => row.PersonId is not (DemoAccount.DeveloperId or DemoAccount.LegacyDeveloperId)))
            people.TryAdd(record.PersonId, record.PersonName);

        var rows = new List<MonthlyAttendanceRow>();
        var details = new List<AttendanceReportDay>();
        var logs = MonthlyAttendanceLogs(month.Year, month.Month).ToLookup(record => record.PersonId);
        foreach (var (personId, personName) in people.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase))
        {
            var records = logs[personId].ToDictionary(record => record.Date);
            var leave = DaysOffInMonth(personId, monthStart, monthEnd);
            var days = records.Keys.Concat(leave.Where(date => workdays.Contains(date.DayOfWeek))).Distinct().Order();
            var personDays = days.Select(date =>
            {
                var record = records.GetValueOrDefault(date);
                bool scheduled = workdays.Contains(date.DayOfWeek);
                bool dayOff = scheduled && leave.Contains(date);
                var late = scheduled && !dayOff ? record?.LateDuration(shiftStart) : null;
                return new AttendanceReportDay(personId, personName, date, record?.ArrivalAt, record?.DepartureAt,
                    scheduled, dayOff, late);
            }).ToArray();
            details.AddRange(personDays);
            rows.Add(new(personId, personName, personDays.Count(day => day.Arrival.HasValue),
                personDays.Count(day => day.DayOff), personDays.Count(day => day.Late > TimeSpan.Zero),
                TimeSpan.FromTicks(personDays.Sum(day => day.Late?.Ticks ?? 0))));
        }
        return new(monthStart, shiftStart, workdays, rows.ToArray(), details.ToArray());
    }

    internal AttendanceRecord[] MonthlyAttendanceLogs(int year, int month)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddDays(DateTime.DaysInMonth(year, month) - 1);
        return Attendance
            .Where(r => r.PersonId is not (DemoAccount.DeveloperId or DemoAccount.LegacyDeveloperId) && r.Date >= monthStart && r.Date <= monthEnd)
            .OrderBy(r => r.Date)
            .ThenBy(r => r.PersonName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private HashSet<DateOnly> DaysOffInMonth(string personId, DateOnly monthStart, DateOnly monthEnd)
    {
        var days = new HashSet<DateOnly>();
        var person = Team.FirstOrDefault(p => p.Id == personId);
        if (person is null)
            return days;

        foreach (var leave in person.Leave ?? [])
            AddRangeDays(days, leave.From, leave.Through, monthStart, monthEnd);
        foreach (var req in person.LeaveRequests ?? [])
        {
            if (req.Approved is true)
                AddRangeDays(days, req.From, req.Through, monthStart, monthEnd);
        }
        return days;
    }

    private static void AddRangeDays(HashSet<DateOnly> target, DateOnly from, DateOnly through, DateOnly min, DateOnly max)
    {
        var start = from < min ? min : from;
        var end = through > max ? max : through;
        for (int day = start.DayNumber; day <= end.DayNumber; day++)
            target.Add(DateOnly.FromDayNumber(day));
    }
}

internal sealed record AttendanceReport(DateOnly Month, TimeOnly ShiftStart, IReadOnlySet<DayOfWeek> Workdays,
    MonthlyAttendanceRow[] Summary, AttendanceReportDay[] Days);

internal sealed record AttendanceReportDay(string PersonId, string PersonName, DateOnly Date, DateTimeOffset? Arrival,
    DateTimeOffset? Departure, bool Scheduled, bool DayOff, TimeSpan? Late);
