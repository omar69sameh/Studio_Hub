using System.Globalization;
using System.IO;
using System.Text;

namespace StudioHub;

internal static class AttendanceCsv
{
    internal static void Write(
        string path,
        int year,
        int month,
        IReadOnlyList<MonthlyAttendanceRow> summary,
        IReadOnlyList<AttendanceRecord> logs,
        TimeOnly? shiftStart = null)
    {
        var start = shiftStart ?? DemoStore.DefaultShiftStart;
        string monthLabel = new DateOnly(year, month, 1).ToString("yyyy-MM", CultureInfo.InvariantCulture);

        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.NewLine = "\r\n";
        writer.WriteLine("Person ID,Team member,Month,Days present,Days off,Days late,Hours late,Late duration (HH:mm:ss)");

        foreach (var row in summary)
        {
            writer.WriteLine(string.Join(",",
                Text(row.PersonId),
                Text(row.PersonName),
                Text(monthLabel),
                row.DaysPresent.ToString(CultureInfo.InvariantCulture),
                row.DaysOff.ToString(CultureInfo.InvariantCulture),
                row.DaysLate.ToString(CultureInfo.InvariantCulture),
                row.HoursLate.ToString("0.00", CultureInfo.InvariantCulture),
                Text(row.LateFormatted)));
        }

        writer.WriteLine();
        writer.WriteLine("Person ID,Team member,Date,Arrival (local HH:mm:ss),Departure (local HH:mm:ss),Late duration (HH:mm:ss)");
        foreach (var log in logs)
        {
            var late = log.LateDuration(start);
            string lateStr = $"{(int)late.TotalHours:00}:{late.Minutes:00}:{late.Seconds:00}";
            writer.WriteLine(string.Join(",",
                Text(log.PersonId),
                Text(log.PersonName),
                Text(log.DateLabel),
                Text(log.ArrivalLabel),
                Text(log.DepartureLabel),
                Text(lateStr)));
        }
    }

    private static string Text(string? value)
    {
        value ??= "";
        char firstContent = value.TrimStart().FirstOrDefault();
        if (firstContent is '=' or '+' or '-' or '@' || value.FirstOrDefault() is '\t' or '\r' or '\n')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
