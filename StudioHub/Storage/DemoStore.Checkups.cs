using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace StudioHub;

public sealed record CheckupSource(string Path, bool IsFolder)
{
    public string Name
    {
        get
        {
            string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path));
            return name.Length == 0 ? "Source folder" : name;
        }
    }
}

public sealed record ProjectCheckup(int Version, string Designer, DateOnly SubmittedOn, string Notes,
    Guid PackageId, string PackageName, DateOnly? ReviewedOn = null, ReviewDecision? Decision = null,
    string? ReviewComment = null, int? RevisesVersion = null, Guid? CheckpointId = null, Guid? ClientFeedbackId = null)
{
    public string Status => Decision switch
    {
        ReviewDecision.Approved => "Approved",
        ReviewDecision.ChangesRequested => "Changes requested",
        _ => ReviewedOn.HasValue ? "Reviewed" : "Pending review"
    };
    public string Label => $"{(ClientFeedbackId.HasValue ? "Client revision" : "Check-up")} {Version}  ·  {Designer}  ·  {SubmittedOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}  ·  {Status}";
}

internal sealed partial class DemoStore
{
    private string PackageDirectory => Path.Combine(Path.GetDirectoryName(filePath)!,
        Path.GetFileNameWithoutExtension(filePath) + "-checkups");

    internal void EnsureCheckupReminders(string designer)
    {
        var now = DateTimeOffset.UtcNow;
        var projects = Projects.ToArray();
        bool changed = false;
        for (int index = 0; index < projects.Length; index++)
        {
            var project = projects[index];
            var notices = project.Notices ?? [];
            var reminders = CheckpointReminders(project, designer, now).ToArray();
            if (reminders.Length == 0)
                continue;

            projects[index] = project with { Notices = [.. notices, .. reminders] };
            changed = true;
        }
        if (changed)
            Save(projects);
    }

    internal ProjectCheckup SubmitCheckup(string projectId, string designer, string notes, IReadOnlyList<CheckupSource> sources,
        int? revisesVersion, Guid? checkpointId, Guid? clientFeedbackId = null)
    {
        RequireSession(P.SendCheckups);
        var project = Projects.FirstOrDefault(item => item.Id == projectId && item.IsDesignAvailableTo(designer)
            && (item.DeliveredOn is null || clientFeedbackId.HasValue))
            ?? throw new ArgumentException("Select a project assigned to you and open for revisions.");
        if (clientFeedbackId.HasValue && checkpointId.HasValue)
            throw new ArgumentException("Choose one checkpoint for the submission.");
        if (!clientFeedbackId.HasValue && !checkpointId.HasValue)
            throw new ArgumentException("Open a check-up scheduled by the admin or a client feedback request.");
        if (sources.Count == 0)
            throw new ArgumentException("Add source files or a folder before sending the check-up.");

        var history = project.Checkups ?? [];
        if (revisesVersion is int prior &&
            (!history.Any(item => item.Version == prior && item.Designer == designer && item.CheckpointId == checkpointId
                && item.ClientFeedbackId == clientFeedbackId && item.Decision == ReviewDecision.ChangesRequested)
             || history.Any(item => item.RevisesVersion == prior)))
            throw new ArgumentException("Select a returned check-up that has not already been revised.");

        ScheduledCheckup? checkpoint = null;
        if (checkpointId is Guid id)
        {
            checkpoint = project.Checkpoints?.FirstOrDefault(item => item.Id == id);
            if (checkpoint is null || !CheckpointOpen(project, checkpoint, designer))
                throw new ArgumentException("This scheduled check-up is awaiting review or has already been approved.");
            var latest = LatestCheckpointSubmission(project, id);
            if (latest?.Version != revisesVersion)
                throw new ArgumentException("Select the latest returned submission before sending a revision.");
        }
        ClientFeedbackRound? feedback = null;
        if (clientFeedbackId is Guid feedbackId)
        {
            feedback = project.ClientFeedback?.FirstOrDefault(item => item.Id == feedbackId);
            if (feedback is null || !ClientFeedbackOpen(project, feedback, designer))
                throw new ArgumentException("This feedback is awaiting review or its revision has already been approved.");
            if (LatestClientRevision(project, feedbackId)?.Version != revisesVersion)
                throw new ArgumentException("Select the latest returned revision before submitting updated files.");
        }

        int version = (history.LastOrDefault()?.Version ?? 0) + 1;
        var packageId = Guid.NewGuid();
        return SaveSubmissionPackage(packageId, sources, () =>
        {
            var now = DateTimeOffset.UtcNow;
            var checkup = new ProjectCheckup(version, designer, DateOnly.FromDateTime(InCairo(now).DateTime), notes.Trim(),
                packageId, $"{project.Id}-{(feedback is null ? "Checkup" : "ClientRevision")}-{version}.zip",
                RevisesVersion: revisesVersion, CheckpointId: checkpointId, ClientFeedbackId: clientFeedbackId);
            string message = feedback is not null ? $"{designer} submitted revised files for {feedback.Title}."
                : checkpoint is null ? $"{designer} sent check-up {version} for review."
                : $"{designer} submitted {checkpoint.Title} for review.";
            var notice = new ProjectNotice(Guid.NewGuid(), ProjectNoticeKind.CheckupSubmitted, null,
                message, now, Version: version, CheckpointId: checkpointId, ClientFeedbackId: clientFeedbackId);
            Replace(project with { Checkups = [.. history, checkup], Notices = [.. project.Notices ?? [], notice] });
            return checkup;
        });
    }

    internal void DecideCheckup(string projectId, int version, ReviewDecision decision, string comments)
    {
        RequireSession(P.ReviewCheckups);
        var project = Projects.FirstOrDefault(item => item.Id == projectId) ?? throw new ArgumentException("Select a project.");
        var checkups = project.Checkups ?? [];
        var selected = checkups.FirstOrDefault(checkup => checkup.Version == version)
            ?? throw new ArgumentException("Select a check-up to review.");
        if (selected.Decision is not null)
            throw new ArgumentException("This check-up already has a decision.");
        comments = comments.Trim();
        if (decision == ReviewDecision.ChangesRequested && comments.Length == 0)
            throw new ArgumentException("Enter comments before sending the check-up back.");

        var now = DateTimeOffset.UtcNow;
        var reviewed = selected with
        {
            Decision = decision,
            ReviewComment = comments.Length == 0 ? null : comments,
            ReviewedOn = DateOnly.FromDateTime(InCairo(now).DateTime)
        };
        string result = decision == ReviewDecision.Approved ? "approved" : "sent back";
        string label = selected.ClientFeedbackId.HasValue ? "Client revision" : "Check-up";
        var notice = new ProjectNotice(Guid.NewGuid(), ProjectNoticeKind.CheckupReviewed, selected.Designer,
            $"{label} {version} was {result}.", now, Version: version, Comments: reviewed.ReviewComment,
            CheckpointId: selected.CheckpointId, ClientFeedbackId: selected.ClientFeedbackId);
        Replace(project with
        {
            Checkups = checkups.Select(checkup => checkup.Version == version ? reviewed : checkup).ToArray(),
            Notices = [.. project.Notices ?? [], notice]
        });
    }

    internal string PackagePath(Guid packageId) => Path.Combine(PackageDirectory, packageId.ToString("N") + ".zip");

    private T SaveSubmissionPackage<T>(Guid packageId, IReadOnlyList<CheckupSource> sources, Func<T> commit)
    {
        string destination = PackagePath(packageId);
        string staged = destination + ".tmp";
        Directory.CreateDirectory(PackageDirectory);
        bool saved = false;
        try
        {
            WritePackage(staged, sources);
            File.Move(staged, destination);
            T submission = commit();
            saved = true;
            return submission;
        }
        finally
        {
            if (!saved)
            {
                File.Delete(staged);
                File.Delete(destination);
            }
        }
    }

    private static void WritePackage(string path, IEnumerable<CheckupSource> sources)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        bool hasFiles = false;
        foreach (var source in sources)
        {
            string name = source.Name;
            for (int suffix = 2; !usedNames.Add(name); suffix++)
                name = $"{suffix} - {source.Name}";

            if (!source.IsFolder)
            {
                archive.CreateEntryFromFile(source.Path, name, CompressionLevel.Fastest);
                hasFiles = true;
                continue;
            }

            archive.CreateEntry(name + "/");
            foreach (string entry in Directory.EnumerateFileSystemEntries(source.Path, "*", options))
            {
                string relative = Path.GetRelativePath(source.Path, entry).Replace('\\', '/');
                if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
                {
                    archive.CreateEntry($"{name}/{relative}/");
                    continue;
                }

                archive.CreateEntryFromFile(entry, $"{name}/{relative}", CompressionLevel.Fastest);
                hasFiles = true;
            }
        }
        if (!hasFiles)
            throw new ArgumentException("Add at least one file or a folder containing files.");
    }
}
