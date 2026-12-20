using System.Globalization;
using System.Text.Json.Serialization;

namespace StudioHub;

[JsonConverter(typeof(JsonStringEnumConverter<BriefVersionStatus>))]
public enum BriefVersionStatus
{
    Proposed,
    Confirmed,
    Superseded
}

[JsonConverter(typeof(JsonStringEnumConverter<MemoryItemState>))]
public enum MemoryItemState
{
    Proposed,
    Confirmed,
    Missing,
    Conflicting,
    Superseded
}

[JsonConverter(typeof(JsonStringEnumConverter<MemoryItemKind>))]
public enum MemoryItemKind
{
    ClientInstruction,
    CreativeGuidance,
    ReferenceExample
}

public sealed record BriefVersion(
    Guid Id,
    int Version,
    string AuthorId,
    DateTimeOffset CreatedAt,
    BriefVersionStatus Status,
    string Summary,
    string ChangeSummary,
    string? CitedSource = null,
    BriefAttachment[]? Attachments = null,
    Guid? ConfirmedByUpdateId = null,
    Guid? ConfirmedByMeetingId = null,
    string? ConfirmedById = null,
    DateTimeOffset? ConfirmedAt = null,
    string? AffectedOutputs = null,
    DateOnly? ImpactedDeadline = null,
    string? ReplacesFile = null, int? BasedOnVersion = null,
    string? SourceText = null, BriefAnalysis? ArchivedAnalysis = null)
{
    public string StatusLabel => Status.ToString();
    public string AuthorName => DemoAccount.PersonName(AuthorId);
    public string TimestampLabel => DemoStore.InCairo(CreatedAt).ToString("dd MMM yyyy, h:mm tt", CultureInfo.InvariantCulture);
    public string Label => $"v{Version} · {StatusLabel} · {AuthorName} · {TimestampLabel}";
}

public sealed record ProjectMemoryItem(
    Guid Id,
    string Topic,
    string Statement,
    MemoryItemState State,
    MemoryItemKind Kind,
    string? CitedSource,
    int? BriefVersion,
    string AuthorId,
    DateTimeOffset UpdatedAt,
    Guid? SupersedesId = null,
    string? AffectedOutputs = null,
    DateOnly? ImpactedDeadline = null)
{
    public string KindLabel => Kind switch
    {
        MemoryItemKind.ClientInstruction => "Client instruction",
        MemoryItemKind.CreativeGuidance => "Approved creative guidance",
        MemoryItemKind.ReferenceExample => "Reference example",
        _ => Kind.ToString()
    };

    public string VersionLabel => BriefVersion.HasValue ? $"v{BriefVersion.Value}" : "Unlinked";
    public string Label => $"[{State}] {KindLabel} · {Topic}: {Statement} ({VersionLabel})";
}
