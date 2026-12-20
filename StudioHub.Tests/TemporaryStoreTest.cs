using System.IO;

namespace StudioHub.Tests;

public abstract class TemporaryStoreTest : IDisposable
{
    protected readonly string tempDir = Directory.CreateTempSubdirectory("studiohub-tests-").FullName;
    protected string storePath => Path.Combine(tempDir, "projects.json");

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }
}
