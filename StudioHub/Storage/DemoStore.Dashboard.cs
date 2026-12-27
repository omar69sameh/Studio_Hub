using Briefcase.Central;
using System.IO;
using System.Text.Json;

namespace StudioHub;

internal sealed partial class DemoStore
{
    internal string DashboardFolder => Path.Combine(DataFolder,"Dashboard");
    internal long WorkspaceBytes => File.Exists(filePath)?new FileInfo(filePath).Length:0;
    internal string WorkspaceDrive => Path.GetPathRoot(Path.GetFullPath(filePath))!;
    private string MetricsPath => filePath+".metrics.json";
    private readonly object metricsGate=new();
    internal sealed record DailyMetric(DateOnly Day,long English=0,int EnglishCount=0,long Arabic=0,
        int ArabicCount=0,int Failed=0,double Cpu=0,int CpuCount=0,double Memory=0,int MemoryCount=0);
    internal sealed record Metrics(DailyMetric[] Days,Incident[] Issues,long Next=1);
    private Metrics ReadMetrics() => File.Exists(MetricsPath)
        ? JsonSerializer.Deserialize<Metrics>(File.ReadAllText(MetricsPath))??new([],[]) : new([],[]);

    private void TrackMetric(Func<DailyMetric,DailyMetric> update,string? failure=null)
    {
        try
        {
            lock(metricsGate)
            {
                var today=CairoToday();
                var values=ReadMetrics();
                var day=update(values.Days.FirstOrDefault(x=>x.Day==today)??new(today));
                var days=values.Days.Where(x=>x.Day!=today && x.Day>today.AddDays(-30)).Append(day).ToArray();
                var issues=values.Issues.Where(x=>x.At>=DateTime.UtcNow.AddDays(-90)).ToList();
                var next=values.Next;
                if(failure!=null)
                {
                    var actor=sessionId??"system";
                    var old=issues.Find(x=>x.Actor==actor && x.Category==failure);
                    if(old!=null) issues.Remove(old);
                    issues.Insert(0,new(old?.Id??next++,failure,actor,Environment.MachineName,
                        failure is "Arabic" or "English"?"Brief summary":"Desktop",typeof(App).Assembly.GetName().Version!.ToString(),
                        DateTime.UtcNow,old?.State is "Ignored" or "Investigating"?old.State:"Open",
                        (old?.Revision??0)+1,(old?.Count??0)+1));
                }
                WriteData(MetricsPath,new Metrics(days,issues.ToArray(),next));
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
        { System.Diagnostics.Trace.WriteLine("Dashboard metrics unavailable"); }
    }

    internal void TrackAnalysis(bool arabic,bool success,long milliseconds)
    {
        if(remote!=null)
            _=SendMetric(remote,new Fault((arabic?"Arabic":"English")+(success?" success":""),"Brief summary",
                (int)Math.Clamp(milliseconds,0,86400000)));
        TrackMetric(d=>!success?d with {Failed=d.Failed+1}:arabic
            ?d with {Arabic=d.Arabic+milliseconds,ArabicCount=d.ArabicCount+1}
            :d with {English=d.English+milliseconds,EnglishCount=d.EnglishCount+1},
            success?null:arabic?"Arabic":"English");
    }
    private static async Task SendMetric(Workspace service,Fault metric)
    {
        try{await service.Report(metric);}
        catch(Exception ex) when(ex is System.Net.Http.HttpRequestException or TaskCanceledException or ObjectDisposedException or JsonException){}
    }

    internal Metrics DashboardMetrics(DemoAccount actor,float? cpu,float? memory,bool record)
    {
        RequireDeveloper(actor);
        if(record) TrackMetric(d=>d with {Cpu=d.Cpu+(cpu??0),CpuCount=d.CpuCount+(cpu.HasValue?1:0),
            Memory=d.Memory+(memory??0),MemoryCount=d.MemoryCount+(memory.HasValue?1:0)});
        lock(metricsGate)
        {
            var m=ReadMetrics();
            return m with {Issues=m.Issues.Select(x=>x with {Actor=ActivityName(x.Actor)}).ToArray()};
        }
    }

    internal void ChangeIncident(DemoAccount actor,IssueChange edit)
    {
        RequireDeveloper(actor);
        if(edit.State is not ("Open" or "Investigating" or "Resolved" or "Ignored")) throw new ArgumentException("Invalid status.");
        lock(metricsGate)
        {
            var m=ReadMetrics();
            var before=m.Issues.FirstOrDefault(x=>x.Id==edit.Id && x.Revision==edit.Revision)
                ??throw new ArgumentException("Refresh the error list first.");
            var after=before with { State=edit.State,Revision=edit.Revision+1 };
            WriteData(MetricsPath,m with {Issues=m.Issues.Select(x=>x==before?after:x).ToArray()});
            Audit($"Error status changed · {before.Category}",actor.PersonId,[new("Status",before.State,edit.State)]);
        }
    }

    internal AuditRow[] DashboardRows(DemoAccount actor,DateOnly from,DateOnly to)
    {
        RequireDeveloper(actor);
        if(to<from || from<CairoToday().AddDays(-367) || to>CairoToday().AddDays(1)) throw new ArgumentException("Choose dates within the last year.");
        List<AuditRow> rows=[];
        for(var day=to;day>=from;day=day.AddDays(-1))
        {
            foreach(var e in ActivityFor(actor,day))
            {
                var security=new[]{"Signed in","Authenticated","Authentication","Session ended","Password","Access","Role","Member","Account","Permissions","Leadership","Team leader"}
                    .Any(s=>e.Action.StartsWith(s,StringComparison.OrdinalIgnoreCase));
                var parts=e.Action.Split(" · ",2);
                rows.Add(new($"{e.At.UtcTicks}-{rows.Count}",e.At.UtcDateTime,e.Actor,e.Device??"Unknown",parts[0],
                    parts.Length==2?parts[1]:e.Actor,e.Action=="Authentication failed"?"Failed":security?"Success":"Saved",
                    security?"Security":"Workspace",e.Changes?.Select(c=>new[]{c.Field,c.BeforeLabel,c.AfterLabel}).ToArray()??[]));
            }
        }
        return rows.ToArray();
    }
}
