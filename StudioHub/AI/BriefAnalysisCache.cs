using System.Security.Cryptography;
using System.Text.Json;

namespace StudioHub;

// Per window, memory only. Never retain attachment bytes or carry results between logins.
internal sealed class BriefAnalysisCache
{
    private readonly Dictionary<string, BriefDraft> drafts = new();
    private readonly LinkedList<string> recent = new();

    internal async Task<BriefDraft> DraftAsync(string brief, IReadOnlyList<BriefAttachment> attachments,
        IProgress<string> progress, CancellationToken token, IProgress<string>? preview = null, bool refresh = false)
    {
        token.ThrowIfCancellationRequested();
        var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            brief, files = attachments.Select(f => new { f.Name, hash = SHA256.HashData(f.Content) })
        })));
        lock (drafts)
        {
            token.ThrowIfCancellationRequested();
            if (drafts.Remove(key, out var hit))
            {
                recent.Remove(key);
                if (!refresh)
                {
                    recent.AddFirst(key);
                    drafts.Add(key, hit);
                    return hit;
                }
            }
        }
        var draft = await OllamaBriefSummary.DraftAsync(brief, attachments, progress, token, preview).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!draft.Analysis.NeedsRetry && draft.Analysis.Sources.All(s => draft.Analysis.Findings.Any(f => f.SourceId == s.Id)))
        {
            lock (drafts)
            {
                token.ThrowIfCancellationRequested();
                recent.Remove(key);
                recent.AddFirst(key);
                drafts[key] = draft;
                if (recent.Count > 8)
                {
                    drafts.Remove(recent.Last!.Value);
                    recent.RemoveLast();
                }
            }
        }
        return draft;
    }
}
