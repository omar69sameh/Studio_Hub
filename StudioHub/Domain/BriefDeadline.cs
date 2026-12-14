using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StudioHub;

internal static class BriefDeadline
{
    private static readonly string[] MonthFormats =
        ["d MMMM yyyy", "d MMM yyyy", "MMMM d, yyyy", "MMM d, yyyy", "MMMM d yyyy", "MMM d yyyy"];
    private static readonly string[] DayFirstFormats = ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy"];
    private static readonly string[] MonthFirstFormats = ["M/d/yyyy", "M-d-yyyy", "M.d.yyyy"];
    private static readonly CultureInfo English = CultureInfo.InvariantCulture;
    private static readonly CultureInfo Arabic = CultureInfo.GetCultureInfo("ar-EG");
    private static readonly Regex DeadlineLabel = new(
        @"(?<![\p{L}])(?:(?:delivery|submission|completion)\s+deadline|(?:final\s+)?delivery\s+date|final\s+submission\s+date|deadline|due(?!\s+to)(?:\s+(?:date|by))?|deliver(?:y)?\s+by|تاريخ\s+(?:التسليم|التقديم)|موعد\s+(?:التسليم|التقديم)|آخر\s+موعد\s+(?:للتسليم|للتقديم))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CalendarDate = new(
        @"(?<![\p{L}\d])(?:\d{4}[-/.]\d{1,2}[-/.]\d{1,2}|\d{1,2}[-/.]\d{1,2}[-/.]\d{4}|\d{1,2}(?:st|nd|rd|th)? +[\p{L}.]+ *,? *\d{4}|[\p{L}.]+ +\d{1,2}(?:st|nd|rd|th)? *,? *\d{4})(?![\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Ordinal = new(@"(?<=\d)(?:st|nd|rd|th)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NonFinalLabel = new(
        @"\b(?:concept|event|meeting|check[\s-]?up|milestone|site|review|payment|installation|production|first|initial)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static (DateOnly? Date, bool Ambiguous, string? Evidence) Find(IEnumerable<string> sources)
    {
        DateOnly? deadline = null;
        bool unclear = false;
        string? evidence = null;
        foreach (string source in sources)
        {
            string text = Normalize(source, keepLineBreaks: true);
            foreach (Match label in DeadlineLabel.Matches(text))
            {
                string before = text[Math.Max(0, label.Index - 26)..label.Index];
                if (NonFinalLabel.IsMatch(before))
                    continue;
                int start = label.Index + label.Length;
                var originalContext = text[start..Math.Min(start + 85, text.Length)];
                var context = originalContext.TrimStart(' ', '\n', '\r', ':', '-', '–', '—');
                int contentStart = start + originalContext.Length - context.Length;
                int newline = context.IndexOf('\n');
                if (newline >= 0)
                    context = context[..newline];
                foreach (Match literal in CalendarDate.Matches(context))
                {
                    var date = Parse(literal.Value);
                    if (date is null || (deadline is not null && deadline != date))
                        unclear = true;
                    else
                    {
                        deadline = date;
                        evidence ??= text[label.Index..(contentStart + literal.Index + literal.Length)];
                    }
                }
            }
        }
        return (unclear ? null : deadline, unclear, unclear ? null : evidence);
    }

    internal static DateOnly? Validate(string? isoDate, string? evidence)
    {
        if (!DateOnly.TryParseExact(isoDate, "yyyy-MM-dd", English, DateTimeStyles.None, out var suggested)
            || string.IsNullOrWhiteSpace(evidence))
            return null;

        return Parse(evidence) == suggested ? suggested : null;
    }

    private static DateOnly? Parse(string evidence)
    {
        string sourceDate = Ordinal.Replace(Normalize(evidence).TrimEnd('.', ','), "");
        if (DateOnly.TryParseExact(sourceDate, ["yyyy-M-d", "yyyy/M/d", "yyyy.M.d"], English, DateTimeStyles.None, out var yearFirst)
            || DateOnly.TryParseExact(sourceDate, MonthFormats, English, DateTimeStyles.AllowWhiteSpaces, out yearFirst)
            || DateOnly.TryParseExact(sourceDate, MonthFormats, Arabic, DateTimeStyles.AllowWhiteSpaces, out yearFirst))
            return yearFirst;

        bool dayFirst = DateOnly.TryParseExact(sourceDate, DayFirstFormats, English, DateTimeStyles.None, out var european);
        bool monthFirst = DateOnly.TryParseExact(sourceDate, MonthFirstFormats, English, DateTimeStyles.None, out var american);
        if (dayFirst && monthFirst && european != american)
            return null;

        return dayFirst ? european : monthFirst ? american : null;
    }

    private static string Normalize(string value, bool keepLineBreaks = false)
    {
        var text = new StringBuilder(value.Length);
        foreach (char character in value)
        {
            if (char.GetUnicodeCategory(character) == UnicodeCategory.Format)
                continue;
            if (keepLineBreaks && character == '\n')
            {
                text.Append(character);
                continue;
            }
            int digit = CharUnicodeInfo.GetDecimalDigitValue(character);
            text.Append(digit >= 0 ? (char)('0' + digit) : char.IsWhiteSpace(character) ? ' ' : character);
        }
        return text.ToString().Trim();
    }
}
