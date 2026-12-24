namespace StudioHub;

public sealed record BriefCoverage(string Id, string Source, BriefSourceLocation Location, string Method, string Status, string Note = "")
{
    public string Label => $"{Source} · {Method} · {Status}";
}

public sealed record BriefFinding(string Category, string Statement, string SourceId, string Excerpt,
    bool ImageEvidence = false, string? DateType = null, DateOnly? Date = null, bool Confirmed = false)
{
    public string Label => ImageEvidence ? $"Verify visually · {Statement}" : Date is null ? Statement : $"{DateType} · {Project.FormatDate(Date)}"
        + (Confirmed ? " · Confirmed" : " · Suggested");
}

public sealed record BriefAnalysis(BriefCoverage[] Sources, BriefFinding[] Findings, string[] Warnings, string[] Missing,
    string[] Conflicts, DateOnly? SuggestedDeadline, string[]? Questions = null)
{
    // Only interrupted inference should resume automatically. Unsupported documents need a human.
    public bool InferenceInterrupted { get; init; }
    internal bool HasEvidence => Findings.Length > 0 && Sources.Any(s => s.Status != "Unread");
    internal bool NeedsRetry => InferenceInterrupted || !HasEvidence || Sources.Any(s => s.Status == "Unread");
    public int ReviewedPages => Sources.Count(source => source.Location.Page.HasValue && source.Status == "Analyzed");
    public int TotalPages => Sources.Count(source => source.Location.Page.HasValue);
    public string Status => Sources.All(source => source.Status == "Unread") ? "Brief analysis unavailable"
        : Warnings.Length > 0 || Sources.Any(source => source.Status != "Analyzed") ? "Partial brief analysis" : "Brief analysis ready";
    public string CoverageLabel
    {
        get
        {
            var items = TotalPages > 0 ? Sources.Where(s => s.Location.Page.HasValue).ToArray() : Sources;
            return $"{Status} · {(TotalPages > 0 ? "PDF pages" : "Source items")} · " +
                $"{items.Count(s => s.Status == "Analyzed")} full · {items.Count(s => s.Status == "Partial")} partial · " +
                $"{items.Count(s => s.Status == "Unread")} unread";
        }
    }


    internal BriefAnalysis KeepConfirmedDates(BriefAnalysis? previous)
    {
        if (previous is null || !previous.Findings.Any(finding => finding.Confirmed))
            return this;
        var confirmed = previous.Findings.Where(finding => finding.Confirmed).Select(finding =>
            (finding.Date, finding.DateType, Location: previous.Sources.FirstOrDefault(source => source.Id == finding.SourceId)?.Location))
            .Where(item => item.Location is not null).ToHashSet();
        return this with { Findings = Findings.Select(finding => confirmed.Contains((finding.Date, finding.DateType,
            Sources.FirstOrDefault(source => source.Id == finding.SourceId)?.Location)) ? finding with { Confirmed = true } : finding).ToArray() };
    }
}
