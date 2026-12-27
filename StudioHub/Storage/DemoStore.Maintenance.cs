using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace StudioHub;

internal sealed partial class DemoStore
{
    private string DiagnosticsPath => filePath + ".diagnostics.log";
    internal string BackupFolder => Path.Combine(DataFolder, "Backups", Path.GetFileNameWithoutExtension(filePath));
    internal bool Suspended(string id) => access.Members.Any(x => x.Account.PersonId == id && x.Suspended);
    internal void SetLoginState(DemoAccount actor, string id, bool suspended, bool reset)
    {
        RequireDeveloper(actor);
        ProtectDeveloper(id);
        var selected = access.Members.SingleOrDefault(m => !m.Removed && m.Account.PersonId == id)
            ?? throw new ArgumentException("Select a current member.");
        if (selected.Account.IsSuperAdmin) throw new ArgumentException("Developer access is protected.");
        var next = selected with { Suspended = suspended, MustChangePassword = reset || selected.MustChangePassword };
        SaveAccess(access with { Members = access.Members.Select(m => m == selected ? next : m).ToArray() });
        Audit($"{(reset ? "Password change required" : suspended ? "Account suspended" : "Account reactivated")} · {PersonName(id)}",
            actor.PersonId, Changes(new {selected.Suspended, selected.MustChangePassword}, new {next.Suspended, next.MustChangePassword}));
    }

    private string BuildsPath => filePath + ".builds.log";

    internal void TrackBuild()
    {
        try
        {
            var assembly = typeof(App).Assembly;
            var build = $"{assembly.GetName().Version} · {assembly.ManifestModule.ModuleVersionId:N}";
            if (File.Exists(BuildsPath) && File.ReadLines(BuildsPath).LastOrDefault()?.EndsWith(build, StringComparison.Ordinal) == true)
                return;
            var stamp = InCairo(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd hh:mm tt", System.Globalization.CultureInfo.InvariantCulture);
            File.AppendAllText(BuildsPath, $"{stamp} · {build}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ReportError("Build history", error); }
    }

    internal IEnumerable<string> RecentBuilds(DemoAccount actor)
    {
        RequireDeveloper(actor);
        return File.Exists(BuildsPath) ? File.ReadLines(BuildsPath).TakeLast(10).Reverse() : Array.Empty<string>();
    }

    internal void ReportError(string area, Exception ex)
    {
        try
        {
            if(area!="Brief analysis")
            {
                TrackMetric(d=>d,"Application");
                if(remote!=null)_=SendMetric(remote,new("Application",area switch {
                    "Projects" or "Accounting" or "Reports" or "Downloads"=>area,_=>"Desktop"}));
            }
            if (File.Exists(DiagnosticsPath) && new FileInfo(DiagnosticsPath).Length > 1024*1024)
                File.Move(DiagnosticsPath, DiagnosticsPath + ".previous", true);
            var stamp = InCairo(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd hh:mm:ss tt", System.Globalization.CultureInfo.InvariantCulture);
            File.AppendAllText(DiagnosticsPath,
                $"{stamp} · {area} · {ex.GetType().Name} ({ex.HResult:X8}) · {ex.TargetSite?.DeclaringType?.Name}.{ex.TargetSite?.Name} · {sessionId ?? "system"} · {typeof(App).Assembly.GetName().Version} · {Guid.NewGuid():N}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    internal string[] Diagnostics(DemoAccount actor)
    {
        RequireDeveloper(actor);
        return new[] { DiagnosticsPath, DiagnosticsPath + ".previous" }.Where(File.Exists)
            .SelectMany(path => File.ReadLines(path).Reverse()).Take(100).ToArray();
    }

    internal FileInfo[] BackupHistory(DemoAccount actor)
    {
        RequireDeveloper(actor);
        return Directory.Exists(BackupFolder) ? new DirectoryInfo(BackupFolder).GetFiles("*.zip")
            .OrderByDescending(f => f.LastWriteTimeUtc).ToArray() : [];
    }

    internal void VerifyBackup(DemoAccount actor, string path)
    {
        RequireDeveloper(actor);
        try { VerifyArchive(path); }
        catch { RecordCheck(path,false); throw; }
        RecordCheck(path,true);
    }

    private static void AddBackupFile(ZipArchive archive, string path, string name, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var input = File.OpenRead(path);
        var entry = archive.CreateEntry(name, level);
        entry.LastWriteTime = File.GetLastWriteTime(path);
        using var output = entry.Open();
        using var hash = System.Security.Cryptography.SHA256.Create();
        using var reader = new System.Security.Cryptography.CryptoStream(input, hash, System.Security.Cryptography.CryptoStreamMode.Read);
        reader.CopyTo(output);
        entry.Comment = "SHA256:" + Convert.ToHexString(hash.Hash!);
    }

    private void VerifyArchive(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (string required in new[] { filePath, AccessPath })
        {
            var file = zip.GetEntry(Path.GetFileName(required)) ?? throw new InvalidDataException("Missing workspace records.");
            using var stream = file.Open();
            using var json = JsonDocument.Parse(stream);
            if (required == filePath ? json.RootElement.ValueKind != JsonValueKind.Array :
                json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("Members", out _))
                throw new InvalidDataException("Invalid workspace records.");
        }
        foreach (var file in zip.Entries)
        {
            using var stream = file.Open();
            if (file.Comment.StartsWith("SHA256:", StringComparison.Ordinal))
            {
                if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)) != file.Comment[7..])
                    throw new InvalidDataException("Backup contents have changed. Choose another backup.");
            }
            else stream.CopyTo(Stream.Null); // Older backups have no file checksums.
        }
    }

    internal string LocalBackup(DemoAccount actor, string reason)
    {
        RequireDeveloper(actor);
        Directory.CreateDirectory(BackupFolder);
        var path = Path.Combine(BackupFolder, $"{reason}-{InCairo(DateTimeOffset.UtcNow):yyyyMMdd-HHmmss-fff}.zip");
        CreateBackup(actor, path);
        return path;
    }

    internal void DailyBackup()
    {
        if (!Settings.AutoBackup) return;
        var now = InCairo(DateTimeOffset.UtcNow);
        var path = Path.Combine(BackupFolder, $"Daily-{now:yyyyMMdd}.zip");
        if (now.Hour < Settings.BackupHour || File.Exists(path)) return;
        Directory.CreateDirectory(BackupFolder);
        WriteBackup(path, "system");
    }

    private Project[] archived = [];
    internal Project[] DemoRecords(DemoAccount actor, bool hidden)
    {
        RequireDeveloper(actor);
        var samples = SampleProjects();
        return hidden ? archived.Where(p => p.ArchivedDemo && p.DeletedAt == null).ToArray() : Projects.Where(p => samples.Any(s =>
            s.Id == p.Id && s.Title == p.Title && s.Brief == p.Brief && s.Client == p.Client)).ToArray();
    }

    internal void ArchiveDemo(DemoAccount actor, string id, bool restore)
    {
        var record = DemoRecords(actor, restore).SingleOrDefault(x => x.Id == id)
            ?? throw new ArgumentException("Select a sample project.");
        LocalBackup(actor, "Before-cleanup");
        MoveProject(record with { ArchivedDemo = !restore }, restore);
        Audit($"{(restore ? "Restored" : "Archived")} sample project · {id} · {record.Title}", actor.PersonId);
    }

    internal bool CanDeleteProjects => sessionId != null && !Suspended(sessionId) &&
        AllAccounts.Any(a => a.PersonId == sessionId && a.Role == DemoRole.Admin && a.Can(P.Projects));

    internal Project[] DeletedProjects() => CanDeleteProjects
        ? archived.Where(p => p.DeletedAt != null && !p.ArchivedDemo).OrderByDescending(p => p.DeletedAt).ToArray()
        : [];

    internal void SetProjectDeleted(string id, bool deleted)
    {
        if (!CanDeleteProjects) throw new ArgumentException("Only an admin with project access can delete or restore projects.");
        var project = (deleted ? Projects : DeletedProjects()).SingleOrDefault(p => p.Id == id)
            ?? throw new ArgumentException("This project is no longer available.");
        if (deleted && project.ActiveBatch != null)
            throw new ArgumentException("Void the agency invoice before deleting a billed project.");
        MoveProject(project with { DeletedAt = deleted ? DateTimeOffset.UtcNow : null }, restore: !deleted);
        Audit($"{(deleted ? "Deleted" : "Restored")} project · {id} · {project.Title}", sessionId);
    }

    private void MoveProject(Project record, bool restore)
    {
        var active = restore ? Projects.Append(record).ToArray() : Projects.Where(p => p.Id != record.Id).ToArray();
        var hidden = restore ? archived.Where(p => p.Id != record.Id).ToArray() : archived.Append(record).ToArray();
        WriteData(filePath, active.Concat(hidden).ToArray(), projectJsonOptions);
        Projects = active;
        archived = hidden;
    }
}
