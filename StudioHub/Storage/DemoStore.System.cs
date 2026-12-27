using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace StudioHub;

internal sealed record StudioSettings(int AlertSeconds = 15, bool Sound = true, bool AutoBackup = false, int BackupHour = 18, string StudioName = "", int AgendaLimit = 3);

internal sealed partial class DemoStore
{
    private string SettingsPath => filePath + ".settings.json";
    private string LogPath => filePath + ".events.log";
    private string DataFolder => Path.GetDirectoryName(filePath)!;
    internal StudioSettings Settings { get; private set; } = new();

    internal bool NeedsPasswordChange(DemoAccount member) =>
        access.Members.Any(entry => entry.Account == member && entry.MustChangePassword);

    private static void ProtectDeveloper(string id)
    {
        if (id == DemoAccount.DeveloperId)
            throw new ArgumentException("The developer account is protected.");
    }

    internal void RequireDeveloper(DemoAccount actor)
    {
        if (!AllAccounts.Contains(actor) || !actor.IsSuperAdmin || NeedsPasswordChange(actor))
            throw new ArgumentException("Only the Super Admin can manage this system.");
    }

    internal void SetAccess(DemoAccount actor, string id, DemoRole role, bool viewFinance, P? permissions = null)
    {
        RequireDeveloper(actor);
        ProtectDeveloper(id);
        var member = Accounts.SingleOrDefault(item => item.PersonId == id)
            ?? throw new ArgumentException("Select a current member.");
        if (!Enum.IsDefined(role) || role == DemoRole.Developer) throw new ArgumentException("Choose an account role.");
        var profile = Team.Single(person => person.Id == id);
        if ((role == DemoRole.Designer || permissions?.HasFlag(P.Work) == true) && Team.Any(person => person.Id != id &&
            string.Equals(person.DesignKey, member.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("This designer key already belongs to another member.");
        if (member.Role == DemoRole.Designer && role != member.Role &&
            Projects.Any(project => project.DeliveredOn is null && project.IsDesignAvailableTo(member.Name)))
            throw new ArgumentException("Reassign this designer's open projects before changing their role.");

        var updated = member with { Role = role, FinanceViewer = role == DemoRole.Admin && viewFinance,
            CustomPermissions = permissions.HasValue ? Permissions.Normalize(permissions.Value) : null };
        var previous = access;
        var leaders = role == DemoRole.Designer ? access.Leaders : access.Leaders.Where(row => row.PersonId != id)
            .Select(row => row with { MemberIds = row.MemberIds.Where(key => key != id).ToArray() }).ToArray();
        SaveAccess(new(access.Members.Select(row => row.Account == member ? row with { Account = updated } : row).ToArray(), leaders));
        try
        {
            if (role != member.Role)
                SaveTeam(profile with { Roles = (profile.Roles & ~ProfileRole(member.Role)) | ProfileRole(role) });
            else LoadTeam();
        }
        catch
        {
            SaveAccess(previous);
            throw;
        }
        Audit($"Access for {profile.Name} changed to {role}, financial viewing {updated.CanViewFinance}", actor.PersonId,
            [.. Changes(member, updated).Where(change => change.Field != "Custom Permissions"),
             .. Permissions.List.Where(item => member.Can(item.Key) != updated.Can(item.Key)).Select(item =>
                 new FieldChange(item.Label, member.Can(item.Key) ? "Allowed" : "Blocked", updated.Can(item.Key) ? "Allowed" : "Blocked")),
             .. Changes(previous.Leaders, leaders, "Leadership")]);
    }

    private static TeamRole ProfileRole(DemoRole role) => role switch
    {
        DemoRole.Designer => TeamRole.Design,
        DemoRole.Creative => TeamRole.Creative,
        DemoRole.Reviewer => TeamRole.Reviewer,
        DemoRole.Accountant => TeamRole.Accounting,
        _ => TeamRole.Management
    };

    private void LoadSettings()
    {
        if (!File.Exists(SettingsPath)) return;
        var settings = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(SettingsPath));
        if (settings is { AlertSeconds: >= 5 and <= 300 }) Settings = settings;
    }

    internal void SaveSettings(DemoAccount actor, StudioSettings settings)
    {
        RequireDeveloper(actor);
        if (settings.AlertSeconds is < 5 or > 300) throw new ArgumentException("Use 5 to 300 seconds.");
        if (settings.BackupHour is < 0 or > 23 || settings.AgendaLimit is < 1 or > 10 || settings.StudioName.Length > 50)
            throw new ArgumentException("Use a studio name up to 50 characters and 1–10 agenda items.");
        WriteData(SettingsPath, settings);
        Audit("Studio notification settings changed", actor.PersonId, Changes(Settings, settings));
        Settings = settings;
    }

    internal string Health(DemoAccount actor)
    {
        RequireDeveloper(actor);
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(filePath))!);
        return $"Local storage  ·  {AllAccounts.Count} accounts  ·  {drive.AvailableFreeSpace / 1073741824d:N1} GB free\n" +
            $"Data lock {(lockFile.CanWrite ? "active" : "unavailable")}  ·  No remote server configured\n{DataFolder}";
    }

    internal void CreateBackup(DemoAccount actor, string destination)
    {
        RequireDeveloper(actor);
        WriteBackup(destination, actor.PersonId);
    }

    private void WriteBackup(string destination, string actorId)
    {
        var files = new[] { ResolutionPath, CheckPath, BuildsPath, DiagnosticsPath, DiagnosticsPath + ".previous", filePath, AccessPath, TeamPath, AgenciesPath, AttendancePath, ContractsPath,
            AdviserRulesPath, ReportsPath, ReviewsPath, SettingsPath, MetricsPath, LogPath, LogPath + ".previous" };
        var attachments = Path.Combine(DataFolder, "attachments");
        if (Path.GetFullPath(destination).StartsWith(PackageDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(destination).StartsWith(attachments + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a folder outside studio attachments.");
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                foreach (var path in Directory.EnumerateFiles(DataFolder, Path.GetFileName(filePath) + ".activity-*.jsonl"))
                    AddBackupFile(archive, path, Path.GetFileName(path));
                foreach (var path in files.Where(File.Exists))
                    AddBackupFile(archive, path, Path.GetFileName(path));
                if (!File.Exists(filePath))
                {
                    using var output = archive.CreateEntry(Path.GetFileName(filePath)).Open();
                    JsonSerializer.Serialize(output, Projects, JsonOptions);
                }
                if (Directory.Exists(SupportRoot))
                    foreach (var report in Directory.EnumerateFiles(SupportRoot, "*.json*").Where(p=>p.EndsWith(".json") || p.EndsWith(".json.jpg")))
                        AddBackupFile(archive,report,Path.GetRelativePath(DataFolder,report).Replace('\\','/'));
                if (Directory.Exists(PackageDirectory))
                    foreach (var package in Directory.EnumerateFiles(PackageDirectory, "*.zip"))
                        AddBackupFile(archive, package, Path.GetRelativePath(DataFolder, package).Replace('\\','/'), CompressionLevel.NoCompression);
                if (Directory.Exists(attachments))
                    foreach (var path in Directory.EnumerateFiles(attachments, "*", new EnumerationOptions
                        { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
                        AddBackupFile(archive, path, Path.GetRelativePath(DataFolder, path).Replace('\\', '/'), CompressionLevel.Fastest);
            }
            VerifyArchive(temp);
            File.Move(temp, destination);
            RecordCheck(destination,true);
            Audit("Backup created · " + Path.GetFileName(destination), actorId);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal void RecoverCopy(DemoAccount actor, string archivePath, string folder)
    {
        RequireDeveloper(actor);
        if (Directory.EnumerateFileSystemEntries(folder).Any())
            throw new ArgumentException("Choose an empty folder. Live studio data will stay unchanged.");
        VerifyBackup(actor,archivePath);
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.GetEntry(Path.GetFileName(AccessPath)) is null || zip.GetEntry(Path.GetFileName(filePath)) is null)
            throw new ArgumentException("Choose a Briefcase backup.");
        zip.ExtractToDirectory(folder, overwriteFiles: false);
        Audit("Backup recovered to separate folder", actor.PersonId);
    }

    internal void LogUpdate(DemoAccount actor, string hash)
    {
        RequireDeveloper(actor);
        Audit($"Update installer selected, SHA256 {hash}", actor.PersonId);
    }
}
