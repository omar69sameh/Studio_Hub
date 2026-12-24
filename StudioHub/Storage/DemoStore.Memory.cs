using System.Text;

namespace StudioHub;

internal sealed partial class DemoStore
{
    internal static Project EnsureInitialBriefVersion(Project project, string actorId)
    {
        if (project.BriefVersions is { Length: > 0 })
            return project;

        string initialSummary = !string.IsNullOrWhiteSpace(project.BriefSummary)
            ? project.BriefSummary
            : project.Brief;
        if (string.IsNullOrWhiteSpace(initialSummary) && project.Attachments.Length == 0)
            return project;

        var now = new DateTimeOffset(project.Received.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(2));
        string? cited = project.Attachments.FirstOrDefault()?.Name ?? (string.IsNullOrWhiteSpace(project.Brief) ? null : "Original brief text");
        var v1 = new BriefVersion(
            Id: Guid.NewGuid(),
            Version: 1,
            AuthorId: actorId,
            CreatedAt: now,
            Status: BriefVersionStatus.Confirmed,
            Summary: initialSummary.Trim(),
            ChangeSummary: "Initial brief and shared summary",
            CitedSource: cited,
            Attachments: project.Attachments,
            ConfirmedById: actorId,
            ConfirmedAt: now);

        return project with { BriefVersions = [v1] };
    }

    internal BriefVersion ProposeBriefChange(
        string projectId,
        string changeSummary,
        string revisedSummary,
        string? citedSource,
        IReadOnlyList<BriefAttachment> attachments,
        DemoAccount actor,
        string? affectedOutputs = null,
        DateOnly? impactedDeadline = null,
        Guid? updateId = null,
        Guid? meetingId = null, string? replacesFile = null)
    {
        if (!actor.Can(P.Brief) && !actor.Can(P.Creative))
            throw new ArgumentException("Only admin, creative, or reviewer can draft a brief change.");

        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");
        project = EnsureInitialBriefVersion(project, DemoAccount.AdminId);

        if (string.IsNullOrWhiteSpace(changeSummary))
            throw new ArgumentException("Enter a short change summary.");
        if (string.IsNullOrWhiteSpace(revisedSummary))
            throw new ArgumentException("Enter the revised brief summary.");
        if (attachments.Sum(file => (long)file.Content.Length) > AttachmentLimit)
            throw new ArgumentException("The demo supports up to 10 MB of attachments per brief version.");

        if (replacesFile != null && (attachments.Count == 0 || project.Attachments.Count(f => f.Name == replacesFile) != 1))
            throw new ArgumentException("Select one current file and its replacement.");
        if (attachments.Any(a => project.Attachments.Any(f => f.Name != replacesFile &&
            string.Equals(f.Name, a.Name, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("That file name is already in use. Choose the file to replace or rename the new file.");
        int nextVersion = (project.BriefVersions?.Max(v => v.Version) ?? 0) + 1;
        var proposed = new BriefVersion(
            Id: Guid.NewGuid(),
            Version: nextVersion,
            AuthorId: actor.PersonId,
            CreatedAt: DateTimeOffset.UtcNow,
            Status: BriefVersionStatus.Proposed,
            Summary: revisedSummary.Trim(),
            ChangeSummary: changeSummary.Trim(),
            CitedSource: string.IsNullOrWhiteSpace(citedSource) ? attachments.FirstOrDefault()?.Name : citedSource.Trim(),
            Attachments: attachments.ToArray(),
            ConfirmedByUpdateId: updateId,
            ConfirmedByMeetingId: meetingId,
            AffectedOutputs: string.IsNullOrWhiteSpace(affectedOutputs) ? null : affectedOutputs.Trim(),
            ImpactedDeadline: impactedDeadline, ReplacesFile: replacesFile,
            BasedOnVersion: project.LatestConfirmedBriefVersion?.Version ?? 0);

        Replace(project with { BriefVersions = [.. project.BriefVersions ?? [], proposed] });
        return proposed;
    }

    internal BriefVersion ConfirmBriefVersion(
        string projectId,
        Guid versionId,
        DemoAccount actor,
        string? affectedOutputs = null,
        DateOnly? impactedDeadline = null)
    {
        if (!actor.Can(P.ConfirmBrief) && !actor.Can(P.ReviewCreative))
            throw new ArgumentException("Only an admin or authorized reviewer can confirm a brief version.");

        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");
        project = EnsureInitialBriefVersion(project, DemoAccount.AdminId);

        var versions = (project.BriefVersions ?? []).ToArray();
        int targetIndex = Array.FindIndex(versions, v => v.Id == versionId);
        if (targetIndex < 0)
            throw new ArgumentException("Select a brief version to confirm.");

        var target = versions[targetIndex];
        if (target.Status == BriefVersionStatus.Confirmed)
            return target;
        if (target.Status == BriefVersionStatus.Superseded)
            throw new ArgumentException("Cannot confirm a superseded brief version.");

        var now = DateTimeOffset.UtcNow;
        if (target.BasedOnVersion is int basis && basis != (project.LatestConfirmedBriefVersion?.Version ?? 0))
            throw new ArgumentException("The brief has changed. Draft this revision against the current version.");
        var incoming = target.Attachments ?? [];
        var files = project.Attachments.Where(f => f.Name != target.ReplacesFile &&
            !incoming.Any(n => string.Equals(n.Name, f.Name, StringComparison.OrdinalIgnoreCase))).Concat(incoming).ToArray();
        for (int i = 0; i < versions.Length; i++)
        {
            if (versions[i].Status == BriefVersionStatus.Confirmed)
                versions[i] = versions[i] with
                {
                    Status = BriefVersionStatus.Superseded,
                    SourceText = project.Brief,
                    ArchivedAnalysis = project.Analysis,
                    Attachments = project.Attachments,
                    Summary = string.IsNullOrWhiteSpace(project.BriefSummary) ? versions[i].Summary : project.BriefSummary
                };
        }

        string? resolvedOutputs = string.IsNullOrWhiteSpace(affectedOutputs) ? target.AffectedOutputs : affectedOutputs.Trim();
        DateOnly? resolvedDeadline = impactedDeadline ?? target.ImpactedDeadline;

        var confirmed = target with
        {
            Status = BriefVersionStatus.Confirmed,
            Attachments = files,
            ConfirmedById = actor.PersonId,
            ConfirmedAt = now,
            AffectedOutputs = resolvedOutputs,
            ImpactedDeadline = resolvedDeadline
        };
        versions[targetIndex] = confirmed;

        // Promote matching Proposed memory items for this version and supersede older conflicting ones on the same topic
        var memoryItems = (project.MemoryItems ?? []).ToList();
        var confirmedTopics = memoryItems
            .Where(item => item.BriefVersion == confirmed.Version && item.State == MemoryItemState.Proposed)
            .Select(item => item.Topic)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < memoryItems.Count; i++)
        {
            var item = memoryItems[i];
            if (item.BriefVersion == confirmed.Version && item.State == MemoryItemState.Proposed)
            {
                memoryItems[i] = item with { State = MemoryItemState.Confirmed, UpdatedAt = now };
            }
            else if (item.State == MemoryItemState.Confirmed && confirmedTopics.Contains(item.Topic))
            {
                memoryItems[i] = item with { State = MemoryItemState.Superseded, UpdatedAt = now };
            }
        }

        // Retain earlier final approval, but flag for review if a scope change was confirmed after approval
        bool hadApprovedFinal = project.FinalSubmissions?.LastOrDefault()?.Decision == ReviewDecision.Approved;
        bool flagReview = project.ReviewFlaggedForScopeChange || hadApprovedFinal;
        string? flagReason = hadApprovedFinal
            ? $"Brief v{confirmed.Version} confirmed after prior final approval: {confirmed.ChangeSummary}"
            : project.ScopeChangeReviewReason;

        // Notify affected team with direct link to the confirmed version
        string noticeDetail = confirmed.ChangeSummary +
            (resolvedOutputs is { Length: > 0 } ? $" | Affected outputs: {resolvedOutputs}" : "") +
            (resolvedDeadline is DateOnly d ? $" | Impacted deadline: {Project.FormatDate(d)}" : "");

        var notices = ProjectRecipients(project).Select(recipient => new ProjectNotice(
            Id: Guid.NewGuid(),
            Kind: ProjectNoticeKind.BriefVersionConfirmed,
            Designer: null,
            Message: $"Confirmed brief v{confirmed.Version}: {confirmed.ChangeSummary}",
            CreatedAt: now,
            Comments: noticeDetail,
            RecipientPersonId: recipient.PersonId,
            RecipientRole: recipient.Role.ToString(),
            BriefVersionId: confirmed.Id));

        Replace(project with
        {
            BriefSummary = confirmed.Summary,
            Brief = confirmed.Summary,
            Analysis = null,
            BriefSummaryPending = false,
            BriefSummaryProvisional = false,
            Attachments = files,
            BriefVersions = versions,
            MemoryItems = memoryItems.ToArray(),
            ReviewFlaggedForScopeChange = flagReview,
            ScopeChangeReviewReason = flagReason,
            Notices = [.. project.Notices ?? [], .. notices]
        });

        return confirmed;
    }

    internal ProjectMemoryItem AddMemoryItem(
        string projectId,
        string topic,
        string statement,
        MemoryItemState state,
        MemoryItemKind kind,
        string? citedSource,
        int? briefVersion,
        DemoAccount actor,
        Guid? supersedesId = null)
    {
        RequireSession(P.Memory);
        var project = Projects.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ArgumentException("Select a project.");
        if (string.IsNullOrWhiteSpace(topic))
            throw new ArgumentException("Enter a topic for the requirement or decision.");
        if (string.IsNullOrWhiteSpace(statement))
            throw new ArgumentException("Enter the requirement or decision statement.");

        var now = DateTimeOffset.UtcNow;
        var items = (project.MemoryItems ?? []).ToList();

        if (state == MemoryItemState.Confirmed)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].State == MemoryItemState.Confirmed
                    && string.Equals(items[i].Topic, topic.Trim(), StringComparison.OrdinalIgnoreCase)
                    && items[i].Kind == kind)
                {
                    supersedesId ??= items[i].Id;
                    items[i] = items[i] with { State = MemoryItemState.Superseded, UpdatedAt = now };
                }
            }
        }

        var created = new ProjectMemoryItem(
            Id: Guid.NewGuid(),
            Topic: topic.Trim(),
            Statement: statement.Trim(),
            State: state,
            Kind: kind,
            CitedSource: string.IsNullOrWhiteSpace(citedSource) ? null : citedSource.Trim(),
            BriefVersion: briefVersion ?? project.LatestConfirmedBriefVersion?.Version,
            AuthorId: actor.PersonId,
            UpdatedAt: now,
            SupersedesId: supersedesId);

        items.Add(created);
        Replace(project with { MemoryItems = items.ToArray() });
        return created;
    }

    internal static string CompareBriefVersions(BriefVersion? previous, BriefVersion current)
    {
        if (previous is null)
            return $"Initial version v{current.Version} ({current.StatusLabel}):\n{current.Summary}";

        var prevLines = previous.Summary.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var currLines = current.Summary.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var prevSet = prevLines.ToHashSet(StringComparer.Ordinal);
        var currSet = currLines.ToHashSet(StringComparer.Ordinal);

        var sb = new StringBuilder();
        sb.AppendLine($"Comparing v{previous.Version} ({previous.StatusLabel}) → v{current.Version} ({current.StatusLabel})");
        if (!string.IsNullOrWhiteSpace(current.CitedSource))
            sb.AppendLine($"Source: {current.CitedSource}");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(current.ChangeSummary)) sb.AppendLine(current.ChangeSummary);
        if (!string.IsNullOrWhiteSpace(current.AffectedOutputs)) sb.AppendLine($"Recheck · {current.AffectedOutputs}");
        if (current.ImpactedDeadline is DateOnly due) sb.AppendLine($"Deadline · {due:d MMM yyyy}");
        var oldFiles = previous.Attachments ?? [];
        var newFiles = current.Attachments ?? [];
        foreach (var file in newFiles)
        {
            var old = oldFiles.FirstOrDefault(f => f.Name.Equals(file.Name, StringComparison.OrdinalIgnoreCase));
            if (old == null) sb.AppendLine($"+ File · {file.Name}");
            else if (!old.Content.AsSpan().SequenceEqual(file.Content)) sb.AppendLine($"Updated file · {file.Name}");
        }
        foreach (var file in oldFiles.Where(f => !newFiles.Any(n => n.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase)) &&
                     (current.Status != BriefVersionStatus.Proposed || f.Name == current.ReplacesFile)))
            sb.AppendLine($"− File · {file.Name}");

        foreach (var line in prevLines.Where(l => !currSet.Contains(l)))
            sb.AppendLine($"- {line}");
        foreach (var line in currLines.Where(l => !prevSet.Contains(l)))
            sb.AppendLine($"+ {line}");

        if (prevSet.SetEquals(currSet))
            sb.AppendLine("(No summary text changes; metadata or attachments updated.)");

        return sb.ToString().TrimEnd();
    }
}
