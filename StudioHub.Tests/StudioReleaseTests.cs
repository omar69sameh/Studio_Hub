using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Xunit;

namespace StudioHub.Tests;

public class StudioReleaseTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("http://example.test")]
    [InlineData("https://localhost")]
    [InlineData("https://user@example.test")]
    [InlineData("https://example.test/projects")]
    [InlineData("https://example.test/?token=example")]
    [InlineData("https://example.test/#section")]
    public void InvalidManagedAddressIsRejected(string? value)
        => Assert.Throws<ArgumentException>(()=>App.StudioOrigin(value));

    [Fact]
    public void TrustedOriginOnly()
        => Assert.Equal("https://example.test:8443/",App.StudioOrigin("https://example.test:8443").AbsoluteUri);

    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
    static extern bool CredDeleteW(string name,uint type,uint flags);

    [Fact]
    public void IsolatedDeviceMigrationKeepsItsIdentity()
    {
        var dir=Directory.CreateTempSubdirectory("Briefcase-VaultTest-");
        var target="Briefcase/IsolatedTest/"+Guid.NewGuid().ToString("N");
        try
        {
            var file=Path.Combine(dir.FullName,"device.bin");
            var key=RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(file,ProtectedData.Protect(key,null,DataProtectionScope.CurrentUser));
            var original=DeviceVault.Load(target,file);
            Assert.Equal(Convert.ToHexString(key),original);
            Assert.False(File.Exists(file));
            Assert.Equal(original,DeviceVault.Load(target,file));
        }
        finally
        {
            CredDeleteW(target,1,0);
            dir.Delete(true);
        }
    }

    [Fact]
    public void SharedDiagnosticsRotateAndExcludePrivateText()
    {
        var dir=Directory.CreateTempSubdirectory("Briefcase-LogTest-");
        try
        {
            var log=Path.Combine(dir.FullName,"desktop.log");
            File.WriteAllText(log,new string('a',SharedDiagnostics.Limit));
            SharedDiagnostics.Record(dir.FullName,new IOException("Sensitive client document"),true);
            Assert.True(File.Exists(log+".previous"));
            Assert.True(File.Exists(Path.Combine(dir.FullName,"pending")));
            var report=File.ReadAllText(log);
            Assert.Contains("IOException",report);
            Assert.DoesNotContain("Sensitive",report);
            Assert.DoesNotContain(dir.FullName,report);
        }
        finally{dir.Delete(true);}
    }
}
