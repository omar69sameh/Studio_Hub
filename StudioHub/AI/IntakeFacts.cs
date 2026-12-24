using System.IO;
using System.Text.RegularExpressions;

namespace StudioHub;

internal sealed record IntakeFacts(string Title, string? Agency, string? Region, string Facts, DateOnly? Deadline)
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Size = new(
        @"(?<![\d.,])\d+(?:[.,]\d+)?\s*(?:mm|cm|m|ft|metres?|meters?)?\s*[x×*]\s*\d+(?:[.,]\d+)?\s*(?:mm|cm|m|ft|metres?|meters?)\b", Options);
    private static readonly Regex Measurement = new(
        @"\b(?<key>width|height|depth)\s*(?:is\s+|[:=-]\s*)?(?<value>\d+(?:[.,]\d+)?\s*(?:mm|cm|m|ft|metres?|meters?))\b", Options);
    private static readonly Regex Field = new(
        @"(?im)^[ \t]*(?<key>project(?: name| title| type)?|title|agency|client|region|country|location|type|requirements?|deliverables?|materials?|budget|deadline|final deadline|dimensions|width|depth|height|size)[ \t]*[:–-][ \t]*(?<value>[^\r\n]{1,240})", Options);

    internal static string Text(BriefAttachment file) =>
        string.Join("\n", BriefSourceReader.Read("", [file], [], CancellationToken.None, includePictures: false)
            .Where(s => s.Text.Length > 0).Take(80).Select(s => s.Text[..Math.Min(20000, s.Text.Length)]));

    private static Dictionary<string, string> Fields(string text)
    {
        var values = Field.Matches(text).Select(m => (Key: m.Groups["key"].Value.ToLowerInvariant() switch
        {
            "project name" or "project title" or "title" => "project",
            "country" or "location" => "region",
            "type" => "project type",
            "size" => "dimensions",
            "final deadline" => "deadline",
            var key => key
        }, Value: m.Groups["value"].Value.Trim())).ToList();
        var explicitKeys = values.Select(v => v.Key).ToHashSet();
        foreach (Match measurement in Measurement.Matches(text))
        {
            var key = measurement.Groups["key"].Value.ToLowerInvariant();
            if (!explicitKeys.Contains(key))
                values.Add((key, measurement.Groups["value"].Value));
        }
        if (!values.Any(v => v.Key == "dimensions"))
            values.AddRange(Size.Matches(text).Select(m => ("dimensions", m.Value)));
        var headline = text.Split('\n', 4).Take(3).FirstOrDefault(line =>
            (line.Contains('—') || line.Contains(" - ")) && Size.IsMatch(line));
        if (headline != null && values.Count(v => v.Key == "dimensions") > 1 &&
            !explicitKeys.Contains("dimensions"))
        {
            values.RemoveAll(v => v.Key == "dimensions");
            values.Add(("dimensions",Size.Match(headline).Value));
        }
        return values.Where(v => v.Value.Length > 0).GroupBy(v => v.Key)
            .Where(g => g.Select(v => v.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Value);
    }

    internal static IntakeFacts Parse(string text, string filename, string[] agencies)
    {
        var fields = Fields(text);
        string? MatchOne(IEnumerable<string> options, string input)
        {
            var matches = options.Where(s => s.Length > 0 && Regex.IsMatch(input, @"(?<!\w)" + Regex.Escape(s) + @"(?!\w)", Options)).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        var stem = Path.GetFileNameWithoutExtension(filename);
        var title = fields.GetValueOrDefault("project") ?? Regex.Replace(stem, @"^.*?brief\s*\d*\s*[—–-]\s*", "", Options);
        var headline = text.Split('\n', 4).Take(3).FirstOrDefault(line => line.Contains('—') && Size.IsMatch(line));
        if (!fields.ContainsKey("project") && headline != null && headline.Trim().Length is > 0 and <= 150)
            title = headline.Trim();
        var briefTitle = Regex.Match(text, @"^\s*Brief\s*[-:]\s*([^.\r\n]{2,100})\.", Options);
        if (!fields.ContainsKey("project") && briefTitle.Success) title = briefTitle.Groups[1].Value.Trim();
        var regionText = fields.GetValueOrDefault("region") ?? text;
        var region = MatchOne(DemoStore.Regions.Where(r => r != "Other"), regionText);
        var agency = MatchOne(agencies, fields.GetValueOrDefault("agency") ?? fields.GetValueOrDefault("client") ??
            (briefTitle.Success ? text[briefTitle.Length..].Split('.', '\n')[0] : ""));
        var facts = fields.Where(pair => pair.Key is "project type" or "dimensions" or "width" or "depth" or "height"
                or "requirements" or "requirement" or "deliverables" or "materials")
            .Select(pair => char.ToUpperInvariant(pair.Key[0]) + pair.Key[1..] + ": " + pair.Value).ToList();
        if (!fields.ContainsKey("project type") && MatchOne(["pavilion","booth","stand","showroom","kiosk"],title) is string type)
            facts.Insert(0,"Project type: " + type);
        if (!fields.ContainsKey("requirements") && !fields.ContainsKey("requirement"))
        {
            var need = Regex.Match(text, @"(?i)\b(?:the design must|the stand must|the booth must|must include)\b[^.]{5,200}\.");
            if (need.Success) facts.Add(Regex.Replace(need.Value, @"\s+", " "));
        }
        if (!fields.ContainsKey("dimensions") && !Size.IsMatch(text) && Size.Match(stem) is { Success: true } size)
            facts.Add("Dimensions: " + size.Value);
        var date = BriefDeadline.Find([text]);
        return new(title[..Math.Min(150,title.Length)], agency, region, string.Join("\n", facts), date.Ambiguous ? null : date.Date);
    }

    // Text extraction cannot verify changed linework, scans or embedded drawings.
    internal static bool NeedsVisualReview(IEnumerable<BriefAttachment> files) =>
        files.Any(file => Path.GetExtension(file.Name).ToLowerInvariant() is not (".txt" or ".csv" or ".md"));

    internal static string[] AdditionalFields(string current, string revised)
    {
        var old = Fields(current);
        return Fields(revised).Where(pair => !old.ContainsKey(pair.Key))
            .Select(pair => $"{pair.Key}: {pair.Value} (no clear previous value)").ToArray();
    }

    internal sealed record Change(string Field, string Before, string After);
    internal static Change[] Compare(string current, string revised)
    {
        var old = Fields(current);
        return Fields(revised).Where(p => old.TryGetValue(p.Key, out var before) &&
            !before.Equals(p.Value, StringComparison.OrdinalIgnoreCase))
            .Select(p => new Change(p.Key, old[p.Key], p.Value)).ToArray();
    }
}
