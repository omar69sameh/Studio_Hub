using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Briefcase.Central;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace StudioHub;

public partial class CentralWindow
{
    WebView2? dashboard;
    DateOnly? activityStart,activityEnd;
    AuditRow[] activityRows=[];
    int refreshId;
    static readonly JsonSerializerOptions WebJson=new(JsonSerializerDefaults.Web);

    static string DashboardText(string extension)
    {
        using var input=new StreamReader(typeof(CentralWindow).Assembly.GetManifestResourceStream(
            "StudioHub.Central.Dashboard."+extension)!);
        return input.ReadToEnd();
    }

    static string BrandResource(string filename)
    {
        using var stream=Application.GetResourceStream(new Uri("/StudioHub;component/Brand/"+filename,UriKind.Relative)).Stream;
        using var buffer=new MemoryStream();
        stream.CopyTo(buffer);
        return Convert.ToBase64String(buffer.ToArray());
    }

    void DisposeDashboard()
    {
        activityStart=activityEnd=null;
        activityRows=[];
        Management.Children.Clear();
        dashboard?.Dispose();
        dashboard=null;
    }

    void ShowDashboard()
    {
        Shell.Visibility=Visibility.Collapsed;
        Management.Visibility=Visibility.Visible;
        WindowState=WindowState.Maximized;
    }

    async Task OpenDashboard()
    {
        var view=dashboard=new WebView2();
        Management.Children.Add(view);
        await LoadDashboard(view, json=>{if(view==dashboard)_=DashboardAction(view,json);},
            status=>{if(view==dashboard){ReturnToLogin();Message.Text="The dashboard could not load. "+status;}},ShowDashboard);
    }

    internal static async Task LoadDashboard(WebView2 view,Action<string> receive,Action<string> failed,Action ready,string? profile=null)
    {
        var folder=profile??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BriefcaseCentralLab","Dashboard");
        if (Guid.TryParse(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"),out var test))
            folder=Path.Combine(Path.GetTempPath(),"briefcase-ui-"+test.ToString("N"),"Dashboard");
        var environment=await CoreWebView2Environment.CreateAsync(userDataFolder:folder);
        await view.EnsureCoreWebView2Async(environment);
        var core=view.CoreWebView2;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.AreDefaultContextMenusEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.AreBrowserAcceleratorKeysEnabled=false;
        core.Settings.IsZoomControlEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.NewWindowRequested+=(_,args)=>args.Handled=true;
        bool initial=true;
        core.NavigationStarting+=(_,args)=>
        {
            args.Cancel=!initial;
            initial=false;
        };
        core.NavigationCompleted+=(_,e)=>
        {
            if (!e.IsSuccess) failed(e.WebErrorStatus.ToString());
        };
        core.WebMessageReceived+=(_,args)=>
        {
            if(args.Source=="about:blank" && args.WebMessageAsJson is {Length:<=4194304} message)receive(message);
        };
        var html=DashboardText("html").Replace("LOGODATA",BrandResource("Briefcase.png"))
            .Replace("DASHBOARD_JS",DashboardText("js")+"\n"+DashboardText("monitor.js")).Replace("ICONDATA",DashboardText("json"));
        foreach (var weight in new[]{400,600,700,800})
            html=html.Replace("FONT"+weight,BrandResource($"Jakarta{weight}.ttf"));
        ready();
        core.NavigateToString(html);
    }

    async Task DashboardAction(WebView2 view,string json)
    {
        if (session is not { Role:"Developer",MustChange:false } || Management.Visibility!=Visibility.Visible) return;
        void Reply(object value)
        {
            if (dashboard==view) view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(value,WebJson));
        }
        try
        {
            using var doc=JsonDocument.Parse(json);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object ||
               !doc.RootElement.TryGetProperty("data",out var data))return;
            var action=doc.RootElement.GetProperty("action").GetString();
            if(action=="export" ? data.ValueKind!=JsonValueKind.Array :
                action is not ("refresh" or "logout" or "password" or "diagnostics") && data.ValueKind!=JsonValueKind.Object)
                throw new ArgumentException();
            if (action=="range")
            {
                activityStart=data.GetProperty("from").Deserialize<DateOnly>();
                activityEnd=data.GetProperty("to").Deserialize<DateOnly>();
                action="refresh";
            }
            if (action=="refresh")
            {
                var request=++refreshId;
                var today=DateOnly.FromDateTime(DateTime.Today);
                var panelTask=client.Panel();
                var healthTask=client.HealthReport();
                var auditTask=client.Activity(activityStart??today,activityEnd??today);
                await Task.WhenAll(panelTask,healthTask,auditTask);
                if(view!=dashboard || request!=refreshId)return;
                activityRows=await auditTask??[];
                Reply(new { panel=await panelTask,health=await healthTask,auditRows=activityRows,localCode=client.DeviceCode,version=typeof(CentralWindow).Assembly.GetName().Version?.ToString() });
                return;
            }
            if (action is "export" or "diagnostics")
            {
                var excel=action=="export";
                var keys=excel ? data.Deserialize<string[]>()!.ToHashSet() : [];
                var rows=activityRows.Where(x=>keys.Contains(x.Key)).ToArray();
                if(excel && (keys.Count!=rows.Length || rows.Length==0))
                {
                    Reply(new {error="Refresh your selection before exporting."});
                    return;
                }
                var save=new Microsoft.Win32.SaveFileDialog {
                    FileName=$"Briefcase-{(excel?"Activity":"Diagnostics")}-{DateTime.Now:yyyyMMdd-HHmmss}",
                    Filter=excel?"Excel workbook|*.xlsx":"Diagnostics archive|*.zip"};
                if(save.ShowDialog(this)!=true){Reply(new {message="Export cancelled"});return;}
                if(view!=dashboard || !await client.Active()) {ReturnToLogin();return;}
                using var stream=new MemoryStream();
                if(excel) AttendanceWorkbook.WriteAudit(stream,rows);
                else Diagnostics.Write(stream,(await client.HealthReport())!,(await client.Panel())!.DatabaseBytes,shared:true);
                if(view!=dashboard)return;
                await File.WriteAllBytesAsync(save.FileName,stream.ToArray());
                Reply(new {message=excel?"Workbook saved":"Diagnostics saved"});
                return;
            }
            if (action=="logout") { await client.Logout(); ReturnToLogin(); return; }
            if (action=="password") { PasswordPage(this,new RoutedEventArgs()); return; }
            Receipt receipt;
            if(action=="issue") receipt=await client.ChangeIssue(data.Deserialize<IssueChange>(WebJson)!);
            else if (action=="device")
            {
                var device=data.Deserialize<DeviceEdit>(WebJson)!;
                receipt=await client.SaveDevice(device);
                if (!await client.Active()) { ReturnToLogin(); return; }
            }
            else
            {
                var member=data.Deserialize<Profile>(WebJson)!;
                receipt=action switch
                {
                    "save"=>await client.SaveMember(member),
                    "reset"=>await client.Reset(member),
                    "signout"=>await client.SignOutMember(member),
                    _=>throw new ArgumentException()
                };
            }
            Reply(new { receipt });
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            if (view==dashboard) ReturnToLogin();
        }
        catch (HttpRequestException ex)
        {
            Reply(new { error=ex.StatusCode switch
            {
                HttpStatusCode.Conflict=>"An account already exists or the record changed. Close this form and refresh.",
                HttpStatusCode.BadRequest=>"Check the account, team leader and access rules.",
                _=>"Server unavailable. Refresh to check what was saved."
            }});
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or TaskCanceledException or KeyNotFoundException or InvalidOperationException or FormatException)
        { Reply(new { error="Unable to complete this action. Refresh and try again." }); }
    }
}
