using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace StudioHub;

// Generic credentials are scoped to the signed-in Windows user on this PC.
// The target is derived from the HTTPS origin, never the member's email.
internal static class DeviceVault
{
    const uint Generic=1,LocalMachine=2;
    const int NotFound=1168;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Credential
    {
        public uint Flags,Type;
        public string? Target,Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME Written;
        public uint Size;
        public IntPtr Blob;
        public uint Persist,Count;
        public IntPtr Attributes,Alias;
        public string? User;
    }

    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredReadW(string target,uint type,uint flags,out IntPtr credential);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredWriteW(ref Credential credential,uint flags);
    [DllImport("advapi32.dll")]
    static extern void CredFree(IntPtr credential);

    static byte[]? Read(string target)
    {
        if(!CredReadW(target,Generic,0,out var pointer))
        {
            if(Marshal.GetLastWin32Error()==NotFound)return null;
            throw new IOException("Windows Credential Manager is unavailable.");
        }
        try
        {
            var value=Marshal.PtrToStructure<Credential>(pointer);
            if(value.Size!=32 || value.Blob==IntPtr.Zero)throw new IOException("Invalid device enrollment.");
            var bytes=new byte[32];
            Marshal.Copy(value.Blob,bytes,0,32);
            return bytes;
        }
        finally{CredFree(pointer);}
    }

    internal static string Load(string target,string legacy)
    {
        var key=Read(target);
        if(key!=null)
        {
            try{return Convert.ToHexString(key);}
            finally{CryptographicOperations.ZeroMemory(key);}
        }
        bool migrate=File.Exists(legacy);
        key=migrate?ProtectedData.Unprotect(File.ReadAllBytes(legacy),null,DataProtectionScope.CurrentUser)
            :RandomNumberGenerator.GetBytes(32);
        if(key.Length!=32)throw new IOException("Invalid device enrollment.");
        var pin=GCHandle.Alloc(key,GCHandleType.Pinned);
        try
        {
            var credential=new Credential{Target=target,Type=Generic,Persist=LocalMachine,
                User="Briefcase device",Size=32,Blob=pin.AddrOfPinnedObject()};
            if(!CredWriteW(ref credential,0))throw new IOException("Windows could not save the device enrollment.");
            var saved=Read(target)??throw new IOException("Unable to verify enrollment.");
            try
            {
                if(!CryptographicOperations.FixedTimeEquals(saved,key))throw new IOException("Device enrollment changed.");
                if(migrate)File.Delete(legacy);
                return Convert.ToHexString(saved);
            }
            finally{CryptographicOperations.ZeroMemory(saved);}
        }
        finally{pin.Free();CryptographicOperations.ZeroMemory(key);}
    }
}
