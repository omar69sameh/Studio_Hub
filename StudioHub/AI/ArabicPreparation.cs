using System.Security.Cryptography;
using System.Text;

namespace StudioHub;

internal sealed record PreparedArabic(string Key, string Text);

// Owned by a single window. UI callers share one task per exact English summary.
internal sealed class ArabicPreparation : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string,Task<string>> jobs = new();
    private readonly Func<string,CancellationToken,Task<string>> translate;
    private readonly DemoStore? store;
    internal event Action<string,Task<string>>? Started;

    internal Task<string>? Existing(string source) =>
        jobs.GetValueOrDefault(Key(source));

    internal ArabicPreparation(DemoStore? store, Func<string,CancellationToken,Task<string>>? translate=null)
    {
        this.store=store;
        this.translate=translate ?? ArabicSummary.TranslateAsync;
    }

    internal static string Key(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n").Trim())));

    internal Task<string> Get(string source)
    {
        if (lifetime.IsCancellationRequested) return Task.FromCanceled<string>(new CancellationToken(true));
        string key=Key(source);
        if (jobs.TryGetValue(key,out var job) && !job.IsCanceled && !job.IsFaulted) return job;
        if (store!=null)
            foreach (var project in store.Projects)
            {
                if (project.ArabicBrief?.Key==key) return Task.FromResult(project.ArabicBrief.Text);
                if (project.ArabicHighlights?.Key==key) return Task.FromResult(project.ArabicHighlights.Text);
            }
        while (jobs.Count>=16 && jobs.FirstOrDefault(j=>j.Value.IsCompleted).Key is {} oldest)
            jobs.Remove(oldest);
        var started=jobs[key]=Run(source,lifetime.Token);
        Started?.Invoke(key,started);
        return started;
    }

    private async Task<string> Run(string source,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        bool complete=false;
        try
        {
            var result=await Task.Run(()=>translate(source,timeout.Token),timeout.Token).ConfigureAwait(false);
            complete=!string.IsNullOrWhiteSpace(result);
            return result;
        }
        finally { if(!token.IsCancellationRequested)store?.TrackAnalysis(true,complete,elapsed.ElapsedMilliseconds); }
    }

    internal void Prepare(Project project)
    {
        if (project.BriefSummaryPending || project.BriefSummaryProvisional ||
            string.IsNullOrWhiteSpace(project.BriefSummary)) return;
        _=PrepareAsync(project.BriefSummary,project.Id,OllamaBriefSummary.DesignerHighlights(project));
    }

    internal async Task PrepareAsync(string source,string? projectId=null,string? highlights=null)
    {
        if (string.IsNullOrWhiteSpace(source) || lifetime.IsCancellationRequested) return;
        if (projectId!=null && store!=null && !store.Projects.Any(p=>p.Id==projectId &&
            p.BriefSummary==source && !p.BriefSummaryPending && !p.BriefSummaryProvisional && p.DeletedAt==null)) return;
        async Task<PreparedArabic?> Read(string text)
        {
            try { return new(Key(text),await Get(text)); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException
                or InvalidOperationException or System.Text.Json.JsonException or KeyNotFoundException)
            {
                // Leave English available. A later explicit request retries and reports any error.
                return null;
            }
        }
        var full=await Read(source);
        if (projectId==null || store==null || lifetime.IsCancellationRequested) return;
        var shortText=highlights==null ? null : await Read(highlights);
        if (lifetime.IsCancellationRequested || (full==null && shortText==null)) return;
        try { store.SavePreparedArabic(projectId,source,full,shortText); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            store.ReportError("Saving Arabic translation",e);
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        Started=null;
        jobs.Clear();
        lifetime.Dispose();
    }
}
