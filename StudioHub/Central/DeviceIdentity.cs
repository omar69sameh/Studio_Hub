using System.IO;
using System.Security.Cryptography;

namespace StudioHub;

internal static class DeviceIdentity
{
    // An enrollment per Windows profile. Never use machine names as credentials.
    internal static string Load(Uri? service=null)
    {
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BriefcaseCentralLab","Client");
        if (Guid.TryParse(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"),out var test))
            dir=Path.Combine(Path.GetTempPath(),"briefcase-ui-"+test.ToString("N"));
        if(service!=null)dir=Path.Combine(dir,Convert.ToHexString(SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(service.AbsoluteUri))));
        Directory.CreateDirectory(dir);
        var path=Path.Combine(dir,"device.bin");
        using var gate=new Mutex(false,"Local\\BriefcaseCentralEnrollment");
        try { gate.WaitOne(); }
        catch (AbandonedMutexException) { }
        try
        {
            if(service!=null)
                return DeviceVault.Load("Briefcase/Device/"+Path.GetFileName(dir),path);
            if (!File.Exists(path))
            {
                using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                output.Write(ProtectedData.Protect(RandomNumberGenerator.GetBytes(32),null,DataProtectionScope.CurrentUser));
            }
            return Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
        }
        finally { gate.ReleaseMutex(); }
    }
}
