using System.Globalization;
using System.IO;
using System.Text.Json;

namespace StudioHub;

public sealed record AttendanceRecord(
    string PersonId,
    string PersonName,
    DateOnly Date,
    DateTimeOffset? ArrivalAt,
    DateTimeOffset? DepartureAt, DateTimeOffset? ProposedExit = null, string? ApprovedBy = null)
{
    public string DateLabel => Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string ArrivalLabel => ArrivalAt?.ToString("h:mm:ss tt", CultureInfo.InvariantCulture) ?? "—";
    public string DepartureLabel => DepartureAt?.ToString("h:mm:ss tt", CultureInfo.InvariantCulture) ?? "—";

    internal DateTime Cutoff => Date.AddDays(1).ToDateTime(new TimeOnly(7, 0));
    internal bool Missing(DateTime now) => ArrivalAt != null && DepartureAt == null && now >= Cutoff;
    internal string Status(DateTime now) => DepartureAt != null ? ApprovedBy == null ? "Recorded" : "Correction approved"
        : ProposedExit != null ? "Pending approval" : Missing(now) ? "Missing departure" : "In progress";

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
    TimeSpan TotalLate,
    TimeSpan TotalWorked,
    TimeSpan TotalOvertime,
    int MissingExits);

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
        var day = today ?? (Connected ? CairoToday() : DateOnly.FromDateTime(DateTimeOffset.Now.LocalDateTime));
        return Attendance.FirstOrDefault(r => r.PersonId == actor.PersonId && r.Date == day);
    }

    internal AttendanceRecord? ClockRecord(DemoAccount actor, DateTime now)
    {
        if (Connected) now = TimeZoneInfo.ConvertTime(now, Cairo);
        var today = DateOnly.FromDateTime(now);
        return TodayAttendanceFor(actor, today) ??
            (now.Hour < 7 && TodayAttendanceFor(actor, today.AddDays(-1)) is { ArrivalAt: not null, DepartureAt: null } open
                ? open : null);
    }

    internal AttendanceRecord[] MissingDeparturePrompts(DemoAccount actor, DateTime now)
    {
        if (actor.PersonId is DemoAccount.AdminId or "person-rashidi" or "person-hossny" ||
            !(actor.IsSuperAdmin || actor.Can(P.Attendance))) return [];
        if (Connected) now = TimeZoneInfo.ConvertTime(now, Cairo);
        return Attendance.Where(r => r.PersonId == actor.PersonId && r.Missing(now))
            .OrderBy(r => r.Date).ToArray();
    }

    internal AttendanceRecord[] PendingReviews(DemoAccount actor) => actor.Can(P.ReviewDepartures)
        ? Attendance.Where(r => r.PersonId != actor.PersonId && r.ProposedExit != null && r.DepartureAt == null
            && AllAccounts.Any(a => a.PersonId == r.PersonId)).OrderBy(r => r.Date).ToArray() : [];

    internal void CorrectDeparture(DemoAccount actor, AttendanceRecord original, TimeOnly time, bool approve,
        DateTimeOffset? timestamp = null)
    {
        var instant = timestamp ?? DateTimeOffset.Now;
        var now = (Connected ? InCairo(instant) : instant).DateTime;
        if (approve) actor.Require(P.ReviewDepartures);
        else if (actor.IsSuperAdmin) RequireDeveloper(actor);
        else actor.Require(P.Attendance);
        var records = Attendance.ToList();
        int index = records.IndexOf(original);
        if (index < 0 || !original.Missing(now) || original.ArrivalAt is not DateTimeOffset arrival ||
            (approve ? !PendingReviews(actor).Contains(original) :
                original.PersonId != actor.PersonId || original.ProposedExit != null))
            throw new ArgumentException("This departure is unavailable for correction.");

        var local = original.Date.ToDateTime(time);
        if (local < arrival.DateTime && time.Hour < 7) local = local.AddDays(1);
        var zone = Connected ? Cairo : TimeZoneInfo.Local;
        if (local < arrival.DateTime || local >= original.Cutoff || zone.IsInvalidTime(local)
            || Attendance.Any(r => r.PersonId == original.PersonId && r.Date > original.Date && r.ArrivalAt?.DateTime <= local))
            throw new ArgumentException("Choose a time after arrival and before the next shift or 7 AM.");
        var exit = new DateTimeOffset(local, zone.GetUtcOffset(local));
        if (exit < arrival) throw new ArgumentException("Departure must follow arrival.");
        records[index] = approve ? original with { DepartureAt = exit, ApprovedBy = actor.PersonId }
            : original with { ProposedExit = exit };
        if(remote!=null)
        {
            var login=directory.Single(p=>p.Id==original.PersonId).Login;
            Send(c=>c.Correct(new(login,original.Date,exit.UtcDateTime,approve)));
            generation++;
        }
        SaveAttendance(records);
        const string format = "yyyy-MM-dd h:mm:ss tt";
        Audit($"Departure correction {(approve ? "approved" : "requested")} · {original.PersonName} · {original.DateLabel}",
            actor.PersonId, [new("Departure", original.ProposedExit?.ToString(format, CultureInfo.InvariantCulture),
                exit.ToString(format, CultureInfo.InvariantCulture))]);
    }

    internal void AutoArrive(DemoAccount actor, DateTimeOffset? timestamp = null)
    {
        if (!actor.IsSuperAdmin && !actor.Can(P.Attendance)) return;
        var now = timestamp ?? DateTimeOffset.Now;
        // Keep an unfinished overnight shift available for departure until 7 AM.
        if (ClockRecord(actor, now.DateTime)?.ArrivalAt == null)
            RecordArrival(actor, now);
    }

    private (DateTimeOffset Now, DateOnly Today, List<AttendanceRecord> Records, int Index)
        PrepareClockEntry(DemoAccount actor, DateTimeOffset? timestamp)
    {
        if (actor.IsSuperAdmin) RequireDeveloper(actor);
        else actor.Require(P.Attendance);
        var now = AtSecond(timestamp ?? DateTimeOffset.Now);
        if (Connected) now = InCairo(now);
        var today = DateOnly.FromDateTime(now.DateTime);
        var list = Attendance.ToList();
        int idx = list.FindIndex(r => r.PersonId == actor.PersonId && r.Date == today);
        return (now, today, list, idx);
    }

    internal AttendanceRecord RecordArrival(DemoAccount actor, DateTimeOffset? timestamp = null)
    {
        var (now, today, list, idx) = PrepareClockEntry(actor, timestamp);

        if (idx >= 0 && list[idx].ArrivalAt is DateTimeOffset existing)
            throw new ArgumentException($"Arrival already recorded today at {existing.ToString("h:mm:ss tt", CultureInfo.InvariantCulture)}.");

        if (Connected)
        {
            var shift=Send(c=>c.Clock("arrival")).Single();
            now=InCairo(shift.Arrival);
            today=shift.Day;
            idx=list.FindIndex(r=>r.PersonId==actor.PersonId && r.Date==today);
            generation++;
        }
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
        var (now, _, list, idx) = PrepareClockEntry(actor, timestamp);

        if (idx < 0 && ClockRecord(actor, Connected ? now.LocalDateTime : now.DateTime) is { } previous) idx = list.IndexOf(previous);
        if (idx < 0 || list[idx].ArrivalAt is not DateTimeOffset arrival)
            throw new ArgumentException("Record your arrival before recording departure.");
        if (list[idx].DepartureAt is DateTimeOffset existing)
            throw new ArgumentException($"Departure already recorded today at {existing.ToString("h:mm:ss tt", CultureInfo.InvariantCulture)}.");
        if (now < arrival)
            throw new ArgumentException("Departure cannot be earlier than arrival. Check the computer clock.");

        if (CanTrack(actor, list[idx].Date) && NeedsDailyPair(actor, ReadProgress(actor, actor.PersonId, list[idx].Date)))
            throw new ArgumentException("Share start and end images for the same project before departure.");

        if(remote!=null)
        {
            now=InCairo(Send(c=>c.Clock("departure")).Single().Departure!.Value);
            generation++;
        }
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

    internal static readonly TimeSpan RegularDay = TimeSpan.FromHours(8);

    internal static TimeSpan? DailyOvertime(TimeSpan? worked) =>
        worked is null ? null : worked > RegularDay ? worked - RegularDay : TimeSpan.Zero;

    internal AttendanceReport BuildAttendanceReport(DateOnly month, TimeOnly shiftStart, IReadOnlySet<DayOfWeek> workdays)
    {
        var now = DateTime.Now;
        var monthStart = new DateOnly(month.Year, month.Month, 1);
        var monthEnd = monthStart.AddDays(DateTime.DaysInMonth(month.Year, month.Month) - 1);

        var people = AllAccounts.DistinctBy(member => member.PersonId).ToDictionary(member => member.PersonId,
            member => Team.FirstOrDefault(profile => profile.Id == member.PersonId)?.Name ?? member.Name);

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
                TimeSpan? worked = record?.DepartureAt - record?.ArrivalAt;
                var overtime = DailyOvertime(worked);
                return new AttendanceReportDay(personId, personName, date, record?.ArrivalAt, record?.DepartureAt,
                    scheduled, dayOff, late, worked, overtime, record?.Status(now));
            }).ToArray();
            details.AddRange(personDays);
            rows.Add(new(personId, personName, personDays.Count(day => day.Arrival.HasValue),
                personDays.Count(day => day.DayOff), personDays.Count(day => day.Late > TimeSpan.Zero),
                TimeSpan.FromTicks(personDays.Sum(day => day.Late?.Ticks ?? 0)),
                TimeSpan.FromTicks(personDays.Sum(day => day.Worked?.Ticks ?? 0)),
                TimeSpan.FromTicks(personDays.Sum(day => day.Overtime?.Ticks ?? 0)),
                personDays.Count(day => day.Status is "Missing departure" or "Pending approval")));
        }
        return new(monthStart, shiftStart, workdays, rows.ToArray(), details.ToArray(), people.Keys.ToDictionary(id => id, EmployeeId));
    }

    internal AttendanceRecord[] MonthlyAttendanceLogs(int year, int month)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddDays(DateTime.DaysInMonth(year, month) - 1);
        var ids = AllAccounts.Select(member => member.PersonId).ToHashSet();
        return Attendance
            .Where(r => ids.Contains(r.PersonId) && r.Date >= monthStart && r.Date <= monthEnd)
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
    MonthlyAttendanceRow[] Summary, AttendanceReportDay[] Days, IReadOnlyDictionary<string, string> EmployeeIds);

internal sealed record AttendanceReportDay(string PersonId, string PersonName, DateOnly Date, DateTimeOffset? Arrival,
    DateTimeOffset? Departure, bool Scheduled, bool DayOff, TimeSpan? Late, TimeSpan? Worked, TimeSpan? Overtime, string? Status);
