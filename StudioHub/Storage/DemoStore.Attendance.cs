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
    public string ArrivalLabel => ArrivalAt?.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—";
    public string DepartureLabel => DepartureAt?.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—";

    public TimeSpan LateDuration(TimeOnly shiftStart)
    {
        if (ArrivalAt is not DateTimeOffset arrival)
            return TimeSpan.Zero;
        var localTime = TimeOnly.FromDateTime(arrival.LocalDateTime);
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
        var now = (timestamp ?? DateTimeOffset.Now).ToLocalTime();
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var list = Attendance.ToList();
        int idx = list.FindIndex(r => r.PersonId == actor.PersonId && r.Date == today);

        if (idx >= 0 && list[idx].ArrivalAt is DateTimeOffset existing)
            throw new ArgumentException($"Arrival already recorded today at {existing.ToLocalTime():HH:mm:ss}.");

        var updated = idx >= 0
            ? list[idx] with { ArrivalAt = now }
            : new AttendanceRecord(actor.PersonId, actor.Name, today, now, null);

        if (idx >= 0)
            list[idx] = updated;
        else
            list.Add(updated);

        SaveAttendance(list);
        return updated;
    }

    internal AttendanceRecord RecordDeparture(DemoAccount actor, DateTimeOffset? timestamp = null)
    {
        var now = (timestamp ?? DateTimeOffset.Now).ToLocalTime();
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var list = Attendance.ToList();
        int idx = list.FindIndex(r => r.PersonId == actor.PersonId && r.Date == today);

        if (idx < 0 || list[idx].ArrivalAt is null)
            throw new ArgumentException("Record your arrival before recording departure.");
        if (list[idx].DepartureAt is DateTimeOffset existing)
            throw new ArgumentException($"Departure already recorded today at {existing.ToLocalTime():HH:mm:ss}.");

        var updated = list[idx] with { DepartureAt = now };
        list[idx] = updated;
        SaveAttendance(list);
        return updated;
    }

    internal MonthlyAttendanceRow[] MonthlyAttendanceSummary(int year, int month, TimeOnly? shiftStart = null)
    {
        var startOfDay = shiftStart ?? DefaultShiftStart;
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        // Combine Team profiles + DemoAccount examples so every team member appears
        var people = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var person in Team)
            people[person.Id] = person.Name;
        foreach (var account in DemoAccount.Examples)
            people.TryAdd(account.PersonId, account.Name);
        foreach (var record in Attendance)
            people.TryAdd(record.PersonId, record.PersonName);

        var rows = new List<MonthlyAttendanceRow>();
        foreach (var (personId, personName) in people.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase))
        {
            var monthRecords = Attendance
                .Where(r => r.PersonId == personId && r.Date >= monthStart && r.Date <= monthEnd)
                .ToArray();

            int daysPresent = monthRecords.Count(r => r.ArrivalAt.HasValue);
            var lateSpans = monthRecords.Select(r => r.LateDuration(startOfDay)).Where(span => span > TimeSpan.Zero).ToArray();
            int daysLate = lateSpans.Length;
            var totalLate = TimeSpan.FromTicks(lateSpans.Sum(span => span.Ticks));
            int daysOff = CountDaysOffInMonth(personId, monthStart, monthEnd);

            rows.Add(new MonthlyAttendanceRow(personId, personName, daysPresent, daysOff, daysLate, totalLate));
        }
        return rows.ToArray();
    }

    internal AttendanceRecord[] MonthlyAttendanceLogs(int year, int month)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        return Attendance
            .Where(r => r.Date >= monthStart && r.Date <= monthEnd)
            .OrderBy(r => r.Date)
            .ThenBy(r => r.PersonName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private int CountDaysOffInMonth(string personId, DateOnly monthStart, DateOnly monthEnd)
    {
        var person = Team.FirstOrDefault(p => p.Id == personId);
        if (person is null)
            return 0;

        var days = new HashSet<DateOnly>();
        foreach (var leave in person.Leave ?? [])
            AddRangeDays(days, leave.From, leave.Through, monthStart, monthEnd);
        foreach (var req in person.LeaveRequests ?? [])
        {
            if (req.Approved is true)
                AddRangeDays(days, req.From, req.Through, monthStart, monthEnd);
        }
        return days.Count;
    }

    private static void AddRangeDays(HashSet<DateOnly> target, DateOnly from, DateOnly through, DateOnly min, DateOnly max)
    {
        var start = from < min ? min : from;
        var end = through > max ? max : through;
        for (var d = start; d <= end; d = d.AddDays(1))
            target.Add(d);
    }
}
