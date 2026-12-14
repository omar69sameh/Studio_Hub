namespace StudioHub;

public sealed record BriefCoverage(string Id, string Source, BriefSourceLocation Location, string Method, string Status, string Note = "")
{
    public string Label => $"{Source} · {Method} · {Status}";
}

public sealed record BriefFinding(string Category, string Statement, string SourceId, string Excerpt,
    bool ImageEvidence = false, string? DateType = null, DateOnly? Date = null, bool Confirmed = false)
{
    public string Label => Date is null ? Statement : $"{DateType} · {Project.FormatDate(Date)}"
        + (Confirmed ? " · Confirmed" : " · Suggested");
}

public sealed record BriefAnalysis(BriefCoverage[] Sources, BriefFinding[] Findings, string[] Warnings, string[] Missing,
    string[] Conflicts, DateOnly? SuggestedDeadline, string[]? Questions = null)
{
    public int ReviewedPages => Sources.Count(source => source.Location.Page.HasValue && source.Status == "Analyzed");
    public int TotalPages => Sources.Count(source => source.Location.Page.HasValue);
    public string Status => Sources.All(source => source.Status == "Unread") ? "Brief analysis unavailable"
        : Warnings.Length > 0 || Sources.Any(source => source.Status != "Analyzed") ? "Partial brief analysis" : "Brief analysis ready";
    public string CoverageLabel => TotalPages > 0 ? $"{Status} · {ReviewedPages} of {TotalPages} identified PDF pages fully analyzed"
        : $"{Status} · {Sources.Count(source => source.Status == "Analyzed")} of {Sources.Length} source items analyzed";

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
