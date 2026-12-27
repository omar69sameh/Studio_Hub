using System.IO;
using System.IO.Compression;

namespace StudioHub;

internal static class BriefFolder
{
    internal static readonly DateTimeOffset EntryTime=new(2000,1,1,0,0,0,TimeSpan.Zero);
    internal static IEnumerable<(string Path, string Name)> FolderFiles(ZipArchive archive, string root, string prefix = "")
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", options))
        {
            var entry = prefix + Path.GetRelativePath(root, path).Replace('\\', '/');
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                archive.CreateEntry(entry + "/").LastWriteTime=EntryTime;
            else
                yield return (path, entry);
        }
    }

    internal static BriefAttachment Archive(string folderPath, long remainingBytes)
    {
        long storedLimit = remainingBytes;
        using var buffer = new MemoryStream();
        bool hasFiles = false;
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, name) in FolderFiles(archive, folderPath))
            {
                using var source = File.OpenRead(path);
                if (source.Length > remainingBytes)
                    throw new ArgumentException("The folder exceeds the remaining space in the 10 MB attachment limit.");

                var content = new byte[(int)source.Length];
                source.ReadExactly(content);
                if (source.ReadByte() != -1)
                    throw new IOException($"The file changed while it was being attached: {name}");

                using var destination = archive.CreateEntry(name).Open();
                destination.Write(content);
                remainingBytes -= content.Length;
                hasFiles = true;
            }
        }

        if (!hasFiles)
            throw new ArgumentException("Choose a folder containing at least one file.");
        if (buffer.Length > storedLimit)
            throw new ArgumentException("The folder ZIP exceeds the remaining space in the 10 MB attachment limit.");

        string nameOfFolder = Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));
        return new BriefAttachment((string.IsNullOrEmpty(nameOfFolder) ? "Attached folder" : nameOfFolder) + ".zip", buffer.ToArray());
    }
}
