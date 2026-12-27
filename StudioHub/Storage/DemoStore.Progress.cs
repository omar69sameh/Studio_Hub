using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace StudioHub;

internal sealed record StudioPolicy(string Device, int IdleMinutes, int Days, string[] Apps, bool DeveloperView)
{
    internal static readonly string[] Defaults = ["3dsmax","D5Render","Photoshop","Illustrator","acad","SketchUp","Revit","blender","Corona","vray","Lumion"];
}
internal sealed record WorkSlice(DateTimeOffset At, int Seconds, string App, string State, string? Project);
internal sealed record ProgressShot(DateTimeOffset At, string Project, bool End, string Note, Guid Image);
internal sealed record FileSignal(DateTimeOffset At, string Project, string Extension, bool RenderOutput = false);
internal sealed record ProgressReview(Guid Start, Guid End, string Reviewer, DateTimeOffset At);
internal sealed record WorkDay(string Person, DateOnly Day)
{
    public List<WorkSlice> Activity { get; init; } = [];
    public List<ProgressShot> Shots { get; init; } = [];
    public List<ProgressReview> Reviews { get; init; } = [];

    internal (ProgressShot? Start, ProgressShot? End, ProgressReview? Review) Pair(string project)
    {
        var start = Shots.LastOrDefault(s => s.Project == project && !s.End);
        var end = Shots.LastOrDefault(s => s.Project == project);
        if (end?.End != true || (start != null && end.At < start.At)) end = null;
        return (start, end, Reviews.LastOrDefault(r => r.Start == start?.Image && r.End == end?.Image));
    }

    internal string CheckpointStatus()
    {
        if (Shots.Count == 0) return "No images";
        var pairs = Shots.Select(s => s.Project).Distinct().Select(Pair).ToArray();
        if (pairs.Any(p => p.Start != null && p.End != null && p.Review == null)) return "Ready to review";
        if (pairs.Any(p => p.Start == null)) return "Start missing";
        return pairs.Any(p => p.End == null) ? "End missing" : "Reviewed";
    }

    public List<FileSignal> Changes { get; init; } = [];
}

internal sealed partial class DemoStore
{
    private string ProgressRoot => filePath + ".progress";
    private string PolicyPath => ProgressRoot + ".device";
    private string DeviceKey()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        if (key?.GetValue("MachineGuid") is not string id || string.IsNullOrWhiteSpace(id))
            throw new IOException("Cannot identify this workstation.");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id + "|" + Environment.MachineName + "|" + Path.GetFullPath(filePath))));
    }

    private static void Seal(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
        File.Move(temp, path, true);
    }

    private static byte[] Unseal(string path) =>
        ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);

    internal StudioPolicy? LocalPolicy()
    {
        if(remote!=null)return progressEnabled && !ProgressSession.RemoteDesktop ?
            new StudioPolicy("Studio",5,30,StudioPolicy.Defaults,false):null;
        if (ProgressSession.RemoteDesktop || !File.Exists(PolicyPath)) return null;
        try
        {
            var settings = JsonSerializer.Deserialize<StudioPolicy>(Unseal(PolicyPath));
            return settings != null && settings.Device == DeviceKey() ? settings : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException or System.Security.SecurityException)
        { return null; }
    }

    internal void ConfigureProgress(DemoAccount actor, bool enabled, int idle, int days, string[] apps, bool developerView)
    {
        RequireDeveloper(actor);
        if (sessionId != actor.PersonId) throw new ArgumentException("Sign in as developer.");
        if (!enabled)
        {
            File.Delete(PolicyPath);
            Audit("Daily progress disabled on this PC");
            return;
        }
        if (ProgressSession.RemoteDesktop) throw new ArgumentException("Enroll from the studio PC in person.");
        if (idle is < 1 or > 60 || days is < 1 or > 365 || apps.Length is 0 or > 60 ||
            apps.Any(a => a.Length > 64 || a.Any(c => !char.IsLetterOrDigit(c) && !" ._-".Contains(c))))
            throw new ArgumentException("Use 1–60 idle minutes, 1–365 retention days and valid app names.");
        var policy = new StudioPolicy(DeviceKey(), idle, days, apps, developerView);
        Seal(PolicyPath, JsonSerializer.SerializeToUtf8Bytes(policy));
        Audit($"Daily progress enabled · {Environment.MachineName} · {days} days · idle {idle} min · developer reports {developerView}");
        PruneProgress();
    }

    internal void PruneProgress()
    {
        if (!Directory.Exists(ProgressRoot)) return;
        int days = LocalPolicy()?.Days ?? 0;
        foreach (var path in Directory.EnumerateFiles(ProgressRoot, "*.work*"))
        {
            var name = Path.GetFileName(path);
            if (name.Length < 10 || !DateOnly.TryParseExact(name[..8], "yyyyMMdd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) continue;
            // Keep the original expiry when enrollment has been disabled.
            if (!int.TryParse(name.Split('-').ElementAtOrDefault(1), out var original) || original is < 1 or > 365) continue;
            if (date.AddDays(days > 0 ? Math.Min(original, days) : original) <= DateOnly.FromDateTime(DateTime.Today))
                File.Delete(path);
        }
    }

    private bool ActiveProgressViewer(DemoAccount viewer) =>
        sessionId == viewer.PersonId && AllAccounts.Contains(viewer) && !Suspended(viewer.PersonId);

    internal bool CanViewProgress(DemoAccount viewer) =>
        viewer.Role == DemoRole.Admin
            ? ActiveProgressViewer(viewer) && viewer.Can(P.Team)
            : ProgressPeople(viewer).Length > 0;

    internal DemoAccount[] ProgressPeople(DemoAccount viewer)
    {
        if (!ActiveProgressViewer(viewer)) return [];
        bool all = viewer.Role == DemoRole.Admin;
        if (all && !viewer.Can(P.Team)) return [];
        if (!all)
        {
            if (LocalPolicy() is not { } policy) return [];
            all = viewer.IsSuperAdmin && policy.DeveloperView;
        }
        var reports = DirectReports(viewer);
        return Accounts.Where(a => a.Role == DemoRole.Designer && (all || a.PersonId == viewer.PersonId || reports.Contains(a)))
            .OrderBy(a => a.PersonId == viewer.PersonId ? 0 : 1).ThenBy(a => a.Name).ToArray();
    }

    internal (int Delivered, int Checkpoints, int? Positive, int? Reviewed) ProgressOutcomes(DemoAccount viewer, DemoAccount member, DateOnly date)
    {
        if (!ProgressPeople(viewer).Contains(member)) throw new ArgumentException("No access to this designer.");
        var month = new DateOnly(date.Year, date.Month, 1);
        bool During(DateOnly? value) => value?.Month == month.Month && value?.Year == month.Year;
        var delivered = Projects.Where(p => p.IsAssignedTo(member.Name) && During(p.DeliveredOn)).ToArray();
        var checkpoints = Projects.SelectMany(p => p.Checkups ?? []).Count(c =>
            c.CheckpointId != null && c.Designer == member.Name && During(c.SubmittedOn));
        if (!viewer.IsSuperAdmin && !CanReviewMonth(viewer)) return (delivered.Length, checkpoints, null, null);
        var reviews = ReadReviews();
        var feedback = delivered.Select(p => reviews.GetValueOrDefault((month,p.Id))?.Feedback).ToArray();
        return (delivered.Length, checkpoints, feedback.Count(f => f=="Positive"), feedback.Count(f => f is "Positive" or "Negative"));
    }

    private string? WorkPath(string person, DateOnly day, int? retentionDays, Guid? image = null)
    {
        string suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(person))) + (image.HasValue ? "-" + image.Value.ToString("N") : "") + ".work";
        string prefix = day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture) + "-";
        return (Directory.Exists(ProgressRoot) ? Directory.EnumerateFiles(ProgressRoot, prefix + "*-" + suffix).FirstOrDefault() : null)
            ?? (retentionDays.HasValue ? Path.Combine(ProgressRoot, prefix + retentionDays.Value + "-" + suffix) : null);
    }

    internal WorkDay ReadProgress(DemoAccount viewer, string person, DateOnly day)
    {
        if (!ProgressPeople(viewer).Any(p => p.PersonId == person)) throw new ArgumentException("No access to these records.");
        return ReadWorkDay(person, day);
    }

    // One synchronous snapshot. Authorize again on each refresh or export.
    internal Dictionary<DemoAccount, WorkDay[]> ReadProgressPeriod(DemoAccount viewer, DateOnly date, bool monthly)
    {
        var first = monthly ? new DateOnly(date.Year, date.Month, 1) : date;
        int count = monthly ? DateTime.DaysInMonth(date.Year, date.Month) : 1;
        return ProgressPeople(viewer).ToDictionary(member => member, member =>
            Enumerable.Range(0, count).Select(i => ReadWorkDay(member.PersonId, first.AddDays(i))).ToArray());
    }

    private WorkDay ReadWorkDay(string person, DateOnly day)
    {
        var path = WorkPath(person, day, null);
        if (!File.Exists(path)) return new(person, day);
        var record = JsonSerializer.Deserialize<WorkDay>(Unseal(path));
        return record != null && record.Person == person && record.Day == day ? record : throw new InvalidDataException();
    }

    internal byte[] ReadProgressImage(DemoAccount actor, string person, DateOnly day, Guid id)
    {
        if (!ReadProgress(actor, person, day).Shots.Any(s => s.Image == id)) throw new ArgumentException("Image unavailable.");
        return Unseal(WorkPath(person, day, null, id) ?? throw new FileNotFoundException("Image unavailable."));
    }

    internal bool CanTrack(DemoAccount actor, DateOnly day) =>
        actor.Role == DemoRole.Designer && actor.Can(P.Attendance) && actor.Can(P.Work) && sessionId == actor.PersonId &&
        Accounts.Contains(actor) && !Suspended(actor.PersonId) && LocalPolicy() != null &&
        ClockRecord(actor, DateTime.Now) is { ArrivalAt: not null, DepartureAt: null } clock && clock.Date == day;

    internal static bool ActiveAssignment(Project p, DemoAccount actor) =>
        !p.ArchivedDemo && p.IsDesignAvailableTo(actor.Name) && p.DeliveredOn == null &&
        p.AgendaStage is not (HoldLane or CompletedLane);

    internal bool NeedsDailyPair(DemoAccount actor, WorkDay day) =>
        Projects.Any(p => ActiveAssignment(p, actor)) &&
        !Projects.Any(p => ActiveAssignment(p, actor) && day.Pair(p.Id) is { Start: not null, End: not null });

    internal bool CanReviewProgress(DemoAccount viewer) =>
        viewer.PersonId is (DemoAccount.AdminId or "person-rashidi") &&
        viewer.Role == DemoRole.Admin && CanViewProgress(viewer);

    internal void ReviewProgress(DemoAccount viewer, string person, DateOnly date, string project, Guid start, Guid end)
    {
        if (!CanReviewProgress(viewer)) throw new ArgumentException("Only the designated managers can review daily progress.");
        var day = ReadProgress(viewer, person, date);
        var pair = day.Pair(project);
        if (pair.Start?.Image != start || pair.End?.Image != end || pair.Review != null)
            throw new ArgumentException("Refresh daily progress and check the current images.");
        var path = WorkPath(person, date, null) ?? throw new FileNotFoundException();
        day.Reviews.Add(new(start, end, viewer.PersonId, DateTimeOffset.Now));
        PublishDay(day);
        Seal(path, JsonSerializer.SerializeToUtf8Bytes(day));
        Audit($"Daily progress reviewed · {person} · {date:yyyy-MM-dd} · {project}");
    }

    internal void SaveProgress(DemoAccount actor, WorkDay record, byte[]? image = null)
    {
        if (record.Person != actor.PersonId || !CanTrack(actor, record.Day)) throw new ArgumentException("No active studio shift.");
        int days = LocalPolicy()?.Days ?? throw new ArgumentException("This workstation is not enrolled.");
        if (image != null)
        {
            var shot = record.Shots.Last();
            if (!Projects.Any(p => p.Id == shot.Project && p.IsDesignAvailableTo(actor.Name))) throw new ArgumentException("Select your project.");
            if (shot.End && record.Pair(shot.Project).Start == null)
                throw new ArgumentException("Share a starting image for this project first.");
            Seal(WorkPath(actor.PersonId, record.Day, days, shot.Image)!, image);
        }
        if(remote!=null && record.Reviews.Count==0)
            record.Reviews.AddRange(ReadWorkDay(record.Person,record.Day).Reviews);
        PublishDay(record);
        Seal(WorkPath(actor.PersonId, record.Day, days)!, JsonSerializer.SerializeToUtf8Bytes(record));
    }
}
