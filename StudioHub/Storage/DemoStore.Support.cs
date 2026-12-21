using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace StudioHub;

internal record SupportTicket(Guid Id, DateTimeOffset At, string Employee, string Page, string Description,
    string Version, string Platform, string Status = "New");
internal record BackupCheck(DateTimeOffset At, string Name, bool Passed, long Length, long Modified);
internal record ErrorGroup(string Key, string Title, string Latest, string[] Events, bool Resolved);

internal sealed partial class DemoStore
{
    private string SupportRoot => filePath + ".support";
    private string TicketPath(Guid id) => Path.Combine(SupportRoot, id.ToString("N") + ".json");
    private string CheckPath => filePath + ".checks.json";
    private string ResolutionPath => filePath + ".resolved.json";

    private static T ReadTool<T>(string path, T fallback)
    {
        if (!File.Exists(path)) return fallback;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) ?? fallback; }
        catch (JsonException ex) { throw new IOException($"Cannot read {Path.GetFileName(path)}.",ex); }
    }

    private static void SaveTool<T>(string path, T data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(data));
            File.Move(temp,path,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal SupportTicket SubmitProblem(DemoAccount actor, string page, string description, byte[]? screenshot)
    {
        if (sessionId != actor.PersonId || !Accounts.Contains(actor) || Suspended(actor.PersonId))
            throw new ArgumentException("Sign in with your staff account.");
        if (string.IsNullOrWhiteSpace(description) || description.Length > 2000)
            throw new ArgumentException("Describe the issue in 1–2,000 characters.");
        if (screenshot?.Length > 5_000_000) throw new ArgumentException("Choose a smaller screenshot.");
        var ticket = new SupportTicket(Guid.NewGuid(), DateTimeOffset.UtcNow, actor.Name, page, description.Trim(),
            typeof(App).Assembly.GetName().Version?.ToString() ?? "Unknown", Environment.OSVersion.VersionString);
        Directory.CreateDirectory(SupportRoot);
        string path = TicketPath(ticket.Id);
        if (screenshot != null) File.WriteAllBytes(path + ".jpg", screenshot);
        try { SaveTool(path,ticket); }
        catch { if (screenshot != null) File.Delete(path + ".jpg"); throw; }
        Audit($"Problem reported · {ticket.Id:N}",actor.PersonId);
        return ticket;
    }

    internal SupportTicket[] Tickets(DemoAccount actor)
    {
        RequireDeveloper(actor);
        if (!Directory.Exists(SupportRoot)) return [];
        return Directory.EnumerateFiles(SupportRoot,"*.json")
            .Select(p=>ReadTool<SupportTicket?>(p,null)).OfType<SupportTicket>().OrderByDescending(t=>t.At).ToArray();
    }

    internal byte[]? TicketImage(DemoAccount actor, Guid id)
    {
        RequireDeveloper(actor);
        var path = TicketPath(id) + ".jpg";
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    internal void SetTicketStatus(DemoAccount actor, Guid id, string status)
    {
        RequireDeveloper(actor);
        if (status is not ("New" or "Investigating" or "Resolved")) throw new ArgumentException("Choose a status.");
        var ticket = ReadTool<SupportTicket?>(TicketPath(id),null) ?? throw new ArgumentException("Report unavailable.");
        SaveTool(TicketPath(id), ticket with { Status = status });
        Audit($"Problem {id:N} · {ticket.Status} → {status}",actor.PersonId);
    }

    internal ErrorGroup[] ErrorGroups(DemoAccount actor)
    {
        RequireDeveloper(actor);
        var resolved = ReadTool(ResolutionPath,new Dictionary<string,string>());
        return Diagnostics(actor).GroupBy(line=>string.Join(" · ",line.Split(" · ").Skip(1).Take(3)))
            .Select(g=>new ErrorGroup(g.Key,g.Key.Length>0?g.Key:"Desktop",g.First(),g.ToArray(),
                resolved.GetValueOrDefault(g.Key)==g.First())).ToArray();
    }

    internal void ResolveError(DemoAccount actor, ErrorGroup group)
    {
        RequireDeveloper(actor);
        var resolved = ReadTool(ResolutionPath,new Dictionary<string,string>());
        if (group.Resolved) resolved.Remove(group.Key);
        else resolved[group.Key] = group.Latest;
        SaveTool(ResolutionPath,resolved);
        Audit((group.Resolved ? "Reopened" : "Resolved") + " error · " + group.Title,actor.PersonId);
    }

    internal BackupCheck[] Checks(DemoAccount actor)
    {
        RequireDeveloper(actor);
        return ReadTool(CheckPath,Array.Empty<BackupCheck>());
    }

    private void RecordCheck(string path, bool passed)
    {
        try
        {
            var file = new FileInfo(path);
            var check = new BackupCheck(DateTimeOffset.UtcNow,file.Name,passed,file.Exists?file.Length:0,file.LastWriteTimeUtc.Ticks);
            SaveTool(CheckPath,ReadTool(CheckPath,Array.Empty<BackupCheck>()).Prepend(check).Take(100).ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ReportError("Backup history",ex); }
    }

    internal (string Project, Guid Id)[] MissingPackages(DemoAccount actor)
    {
        RequireDeveloper(actor);
        return Projects.SelectMany(p=>(p.Checkups ?? []).Where(c=>!File.Exists(PackagePath(c.PackageId)))
            .Select(c=>($"{p.Title} · {c.Designer} · v{c.Version}",c.PackageId))).ToArray();
    }

    internal void RestorePackage(DemoAccount actor, string archive, Guid id)
    {
        RequireDeveloper(actor);
        if (!MissingPackages(actor).Any(p=>p.Id==id)) throw new ArgumentException("Only missing checkpoint files can be recovered.");
        var target = PackagePath(id);
        using var locked = File.OpenRead(archive);
        VerifyBackup(actor, archive);
        using var zip = new ZipArchive(locked,ZipArchiveMode.Read);
        var entry = zip.GetEntry(Path.GetRelativePath(DataFolder,target).Replace('\\','/'))
            ?? throw new ArgumentException("This backup does not contain that checkpoint.");
        Directory.CreateDirectory(PackageDirectory);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            entry.ExtractToFile(temp);
            File.Move(temp,target);
            Audit($"Recovered checkpoint · {id:N}",actor.PersonId);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
