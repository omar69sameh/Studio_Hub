using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace StudioHub;

internal static class SubmissionPreflight
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly (string Label, string Pattern, string[] Extensions)[] Outputs =
    [
        ("Renders", @"\b(?:renders?|renderings?|visualizations?|perspectives?)\b|رندرات", [".png",".jpg",".jpeg",".tif",".tiff",".exr",".webp",".bmp"]),
        ("3ds Max", @"\b(?:3ds?\s*max\s+(?:source\s+)?files?|\.max\b)|\.max\b", [".max"]),
        ("D5", @"\bd5\s+(?:project|scene|file)|\.drs\b", [".drs"]),
        ("Drawings", @"\b(?:cad|dwg|technical drawings?|floor\s*plans?)\b|مخططات", [".dwg",".dxf",".pdf"]),
        ("Video", @"\b(?:videos?|walkthroughs?|animations?|flythroughs?)\b|فيديو", [".mp4",".mov",".avi",".mkv",".webm"]),
        ("PDF", @"\bpdf\b", [".pdf"]),
        ("Photoshop", @"\bpsd\b|photoshop file", [".psd",".psb"])
    ];

    internal static string Check(Project project, IEnumerable<BriefAttachment> files)
    {
        var version = project.LatestConfirmedBriefVersion;
        string summary = project.BriefSummary ?? version?.Summary ?? project.Brief;
        if (version is not { Version: > 1 } && project.Brief != summary)
            summary += "\n" + project.Brief;
        var requirements = new List<string>();
        bool deliverables = false;
        foreach (string raw in summary.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = raw.Trim(' ', '\t', '•', '-');
            if (line is "Information to confirm" or "Questions for the client" or "Conflicts to review" or "Verify against the drawing")
                break;
            if (line is "Overview" or "Scope" or "Key requirements" or "Requirements" or "References" or "Dates" or "")
                deliverables = false;
            if (Regex.IsMatch(line, @"^(?:\d+[.)]\s*)?(?:deliverables?|required outputs?|المخرجات|التسليمات)\b", Options))
                deliverables = true;
            if (line.EndsWith('?') || Regex.IsMatch(line, @"\b(?:optional|not required|no need|exclude|without|do not|no)\b|غير مطلوب", Options))
                continue;
            if (deliverables || Regex.IsMatch(line, @"\b(?:deliver|provide|submit|include|required|supply|send|need)\b|مطلوب", Options))
                requirements.Add(line);
        }
        var types = new List<string>();
        bool incomplete = false;
        foreach (var file in files)
        {
            if (file.Content.Length == 0) { incomplete = true; continue; }
            if (!file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                types.Add(Path.GetExtension(file.Name));
                continue;
            }
            try
            {
                // Read names only. Never unpack a submission or execute its contents.
                using var zip = new ZipArchive(new MemoryStream(file.Content, writable: false));
                foreach (var entry in zip.Entries)
                {
                    if (types.Count >= 2000) { incomplete = true; break; }
                    if (entry.Name.Length == 0 || entry.Name.StartsWith('.') || entry.FullName.StartsWith("__MACOSX/")) continue;
                    if (entry.Length == 0 || entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    { incomplete = true; continue; }
                    types.Add(Path.GetExtension(entry.Name));
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or ArgumentException)
            { incomplete = true; }
        }
        var notes = new List<string>();
        var matches = new List<string>();
        foreach (var (label, pattern, extensions) in Outputs)
        {
            var lines = requirements.Where(line => Regex.IsMatch(line, pattern, Options)).ToArray();
            if (lines.Length == 0) continue;
            int count = types.Count(t => extensions.Contains(t, StringComparer.OrdinalIgnoreCase));
            int expected = 1;
            if (label == "Renders")
            {
                var counts = Regex.Matches(string.Join("\n", lines),
                    @"(?<![\d.,])([1-9]\d?)\s+(?:renders?|renderings?|angles?|perspectives?)\b", Options)
                    .Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToArray();
                if (counts.Length == 1) expected = counts[0];
            }
            if (count < expected) notes.Add($"{label} · {count} of {expected} matching files. Check before sending.");
            else matches.Add($"{label} ({count})");
        }
        if (matches.Count > 0) notes.Add("File matches · " + string.Join(", ", matches));
        if (notes.Count == 0) notes.Add("No clear file checklist. Check the brief manually.");
        if (incomplete || types.Count == 0) notes.Add("Empty or unreadable items may be present. Check the package.");
        if (project.BriefSummaryPending || project.BriefSummaryProvisional) notes.Add("The summary is still provisional.");
        if (!string.IsNullOrWhiteSpace(version?.AffectedOutputs)) notes.Add("Revision affects · " + version.AffectedOutputs);
        return "Submission check" + (version == null ? "" : $" · Brief v{version.Version}") +
            "\n" + string.Join("\n", notes) + "\nFile types only. Verify content and dimensions manually.";
    }
}
