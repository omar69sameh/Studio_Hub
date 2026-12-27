using System.IO;
using Microsoft.Win32;

namespace StudioHub;

internal sealed partial class DemoStore
{
    internal static readonly string[] FinalFolders =
        ["data", "models", "3max file", "D5", "cat (technical drawings, site-floorplan)", "renders(images)", "videos"];

    internal static string DesignerRoot(DemoAccount designer) =>
#if BRIEFCASE_PILOT && !BRIEFCASE_STUDIO
        Path.Combine(Path.GetDirectoryName(DefaultPath)!, "Downloads", SafePart(designer.Name));
#else
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Studio Hub", SafePart(designer.Name));
#endif

    private static string SafePart(string text)
    {
        string value = string.Concat(text.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim().TrimEnd('.');
        if (value.Length > 80) value = value[..80].TrimEnd(' ', '.');
        if (value.Length == 0) return "File";
        if (System.Text.RegularExpressions.Regex.IsMatch(value, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])($|[.])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "_" + value;
        return value;
    }

    internal static string DesktopProjectPath(string root, Project project) =>
        Path.Combine(root, $"{SafePart(project.Id)} - {SafePart(project.Title)}");

    internal int DownloadAssignments(DemoAccount designer, string root)
    {
        if (!designer.Can(P.Downloads) || !Accounts.Contains(designer))
            throw new ArgumentException("An active designer account is required.");
        int count = 0;
        var failed = new List<string>();
        foreach (var project in Projects.Where(item => item.DeliveredOn is null && item.IsDesignAvailableTo(designer.Name)))
        {
            string destination = DesktopProjectPath(root, project);
            string staging = Path.Combine(root, $".download-{Guid.NewGuid():N}");
            try
            {
                if (Directory.Exists(destination)) continue;
                Directory.CreateDirectory(staging);
                foreach (string folder in FinalFolders)
                    Directory.CreateDirectory(Path.Combine(staging, "final submission", folder));

                void SaveFiles(string directory, IEnumerable<BriefAttachment> files)
                {
                    foreach (var file in files)
                    {
                        Directory.CreateDirectory(directory);
                        string name = SafePart(file.Name);
                        string path = Path.Combine(directory, name);
                        for (int i = 2; File.Exists(path); i++)
                            path = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
                        file.SaveCopy(path);
                    }
                }

                var brief = Directory.CreateDirectory(Path.Combine(staging, "Brief")).FullName;
                File.WriteAllText(Path.Combine(brief, "Project brief.txt"),
                    string.Join(Environment.NewLine, project.Title, project.ClientLabel, project.Brief, project.BriefSummary, project.MissingDetails));
                SaveFiles(brief, project.Attachments);
                foreach (var version in project.BriefVersions ?? [])
                    if (version.Status != BriefVersionStatus.Proposed)
                        SaveFiles(Path.Combine(brief, $"Version {version.Version}"), version.Attachments ?? []);
                int index = 0;
                foreach (var update in project.Updates ?? [])
                {
                    string folder = Directory.CreateDirectory(Path.Combine(staging, "Updates", $"{++index} - {SafePart(update.Title)}")).FullName;
                    File.WriteAllText(Path.Combine(folder, "Update.txt"), update.Details);
                    SaveFiles(folder, update.Attachments);
                }
                if (project.ApprovedCreativeDirection is CreativeDirection direction)
                {
                    var creative = Directory.CreateDirectory(Path.Combine(staging, "Creative")).FullName;
                    File.WriteAllText(Path.Combine(creative, "Direction.txt"), direction.Direction + Environment.NewLine + direction.DesignerBrief);
                    File.Copy(PackagePath(direction.Id), Path.Combine(creative, "Creative files.zip"));
                }
                Directory.Move(staging, destination);
                count++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                failed.Add($"{project.Id} ({error.Message})");
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
        }
        if (failed.Count > 0) throw new IOException("Download failed for " + string.Join(", ", failed));
        return count;
    }
}

internal static class DesignerStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "StudioHubDesignerDownloads";
    internal const string Command = "--download-assignments";

    internal static void Register(DemoAccount account)
    {
        if (Environment.GetEnvironmentVariable("STUDIO_HUB_DEMO_DATA") is not null) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {Command} {account.PersonId}");
    }
}
