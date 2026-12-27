using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Briefcase.Central;

namespace StudioHub;

public partial class App
{
    internal static Uri StudioOrigin(object? address)
    {
        if(address is not string value || !Uri.TryCreate(value,UriKind.Absolute,out var uri) ||
            uri.Scheme!="https" || uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="" ||
            uri.AbsolutePath!="/" || uri.Host=="" || uri.IsLoopback)
            throw new ArgumentException("Ask IT to configure a trusted HTTPS studio address.");
        return uri;
    }

    private string? diagnosticsDirectory;
    void InstallSharedDiagnostics()
    {
        void Record(Exception error)
        {
            if(diagnosticsDirectory!=null)SharedDiagnostics.Record(diagnosticsDirectory,error,true);
        }
        DispatcherUnhandledException+=(_,args)=>{
            if(args.Exception is IOException or HttpRequestException or TaskCanceledException)
            {
                if(diagnosticsDirectory!=null)SharedDiagnostics.Record(diagnosticsDirectory,args.Exception,false);
                args.Handled=true;
                MessageBox.Show("The operation could not be confirmed. Check your connection and the latest project before retrying.","Briefcase");
                return;
            }
            Record(args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException+=(_,args)=>{
            if(args.ExceptionObject is Exception error)Record(error);
        };
    }
}

internal static class SharedDiagnostics
{
    static readonly object Gate=new();
    internal const int Limit=256*1024;
    internal static string Folder(Uri service,string name)
    {
        string id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(service.AbsoluteUri+"\n"+name)));
        var root=Guid.TryParse(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"),out var test)
            ?Path.Combine(Path.GetTempPath(),"briefcase-ui-"+test.ToString("N"))
            :Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Briefcase","Diagnostics");
        return Path.Combine(root,id);
    }

    // Only frame names compiled into Briefcase. No messages, arguments, file paths or user data.
    internal static void Record(string directory,Exception error,bool fatal)
    {
        try
        {
            lock(Gate)
            {
                Directory.CreateDirectory(directory);
                if(fatal)File.WriteAllText(Path.Combine(directory,"pending"),Guid.NewGuid().ToString("N"));
                var frames=new StackTrace(error,false).GetFrames().Select(f=>f.GetMethod())
                    .Where(m=>m?.DeclaringType?.Assembly==typeof(App).Assembly).Take(8)
                    .Select(m=>m!.DeclaringType!.Name+"."+m.Name);
                var line=$"{DateTimeOffset.UtcNow:O} {typeof(App).Assembly.GetName().Version} {error.GetType().Name} {error.HResult:X8} {string.Join(" > ",frames)}\n";
                var log=Path.Combine(directory,"desktop.log");
                if(File.Exists(log)&&new FileInfo(log).Length+Encoding.UTF8.GetByteCount(line)>Limit)
                    File.Move(log,log+".previous",true);
                File.AppendAllText(log,line);
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
    }

    internal static async Task Flush(Workspace client,string folder)
    {
        try
        {
            var marker=Path.Combine(folder,"pending");
            if(!File.Exists(marker))return;
            var id=File.ReadAllText(marker);
            await client.Report(new("Application","Desktop"));
            lock(Gate)if(File.ReadAllText(marker)==id)File.Delete(marker);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or HttpRequestException or
            TaskCanceledException or ObjectDisposedException or System.Text.Json.JsonException){}
    }
}
