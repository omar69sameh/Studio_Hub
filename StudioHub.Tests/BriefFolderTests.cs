using System.IO;
using System.IO.Compression;
using Xunit;

namespace StudioHub.Tests;

public class BriefFolderTests
{
    [Fact]
    public void Archive_PreservesNestedSubfoldersAndContents()
    {
        string root = Path.Combine(Path.GetTempPath(), $"studiohub-folder-{Guid.NewGuid():N}");
        string sub = Path.Combine(root, "References", "Moodboard");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(root, "brief.txt"), "Main brief");
        File.WriteAllText(Path.Combine(sub, "notes.txt"), "Visual notes");

        try
        {
            var attachment = BriefFolder.Archive(root, DemoStore.AttachmentLimit);

            Assert.EndsWith(".zip", attachment.Name);
            using var stream = new MemoryStream(attachment.Content);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var names = zip.Entries.Select(e => e.FullName).ToHashSet();

            Assert.Contains("brief.txt", names);
            Assert.Contains("References/Moodboard/notes.txt", names);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Archive_ThrowsWhenFolderHasNoFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), $"studiohub-empty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "EmptySub"));

        try
        {
            var ex = Assert.Throws<ArgumentException>(() => BriefFolder.Archive(root, DemoStore.AttachmentLimit));
            Assert.Contains("at least one file", ex.Message);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Archive_ThrowsWhenFileExceedsRemainingBytes()
    {
        string root = Path.Combine(Path.GetTempPath(), $"studiohub-limit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "big.bin"), new byte[1024]);

        try
        {
            var ex = Assert.Throws<ArgumentException>(() => BriefFolder.Archive(root, 512));
            Assert.Contains("exceeds the remaining space", ex.Message);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
