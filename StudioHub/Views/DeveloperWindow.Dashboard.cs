using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Briefcase.Central;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace StudioHub;

public partial class DeveloperWindow
{
    private WebView2? browser;
    private readonly CancellationTokenSource dashboardLifetime=new();
    private static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Probe=new(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})
        {Timeout=TimeSpan.FromSeconds(2),MaxResponseContentBufferSize=1024*1024};
    private readonly MachineHealth machine=new();
    private Health? health;
    private AuditRow[] auditRows=[];
    private DateOnly? firstDay,lastDay;
    private int request;
    private readonly DateTime started=System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();

    private async void StartDashboard(object sender,RoutedEventArgs e)
    {
        Loaded-=StartDashboard;
        try
        {
            var view=browser=new WebView2();
            DashboardHost.Children.Add(view);
            await CentralWindow.LoadDashboard(view,Receive,DashboardFailed,()=>
            {
                if(browser!=null) Go(OverviewNav);
            },store.DashboardFolder);
        }
        catch(Exception ex) { DashboardFailed(ex.GetType().Name); }
    }

    private void DashboardFailed(string reason)
    {
        if(browser==null)return;
        var view=browser;
        browser=null;
        DashboardHost.Children.Clear();
        Dispatcher.InvokeAsync(view.Dispose);
        DashboardHost.Visibility=Visibility.Collapsed;
        Classic.Visibility=Visibility.Visible;
        Go(OverviewNav);
        feedback.Text="The dashboard could not load. Your management tools are available here. "+reason;
        feedback.Visibility=Visibility.Visible;
    }

    private void Reply(object data)
    {
        if(browser?.CoreWebView2!=null && DashboardHost.IsVisible)
            browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data,Web));
    }

    private void Tool(string tool,string? id)
    {
        var nav=tool switch {
            "overview"=>OverviewNav,"accounts"=>AccountsButton,"support"=>DiagnosticsNav,"backups"=>BackupsNav,
            "settings"=>SystemNav,"updates"=>UpdatesNav,"history"=>ActivityNav,
            _=>throw new ArgumentException("Unknown tool.")};
        DashboardHost.Visibility=Visibility.Collapsed;
        Classic.Visibility=Visibility.Visible;
        Go(nav,false);
        if(nav==AccountsButton && id!=null)
        {
            AccountsGrid.SelectedItem=AccountsGrid.Items.OfType<AccountRow>().FirstOrDefault(r=>r.Account.PersonId==id);
            if(AccountsGrid.SelectedItem!=null)AccountsGrid.ScrollIntoView(AccountsGrid.SelectedItem);
        }
    }

    private async void Receive(string json)
    {
        if(browser==null || !DashboardHost.IsVisible)return;
        try
        {
            store.RequireDeveloper(account);
            using var doc=JsonDocument.Parse(json);
            var data=doc.RootElement.GetProperty("data");
            switch(doc.RootElement.GetProperty("action").GetString())
            {
                case "logout":signOut();return;
                case "password":WorkspaceDialogs.ChangePasswordForm(this,store,account);break;
                case "departure":ClockAttendance(this,new RoutedEventArgs());break;
                case "tool":
                    Tool(data.GetProperty("page").GetString()!,data.GetProperty("id").GetString());return;
                case "add":
                    AddMemberForm(this);
                    reloadAccounts();
                    break;
                case "range":
                    var from=data.GetProperty("from").Deserialize<DateOnly>();
                    var to=data.GetProperty("to").Deserialize<DateOnly>();
                    if(from>to || from<DemoStore.CairoToday().AddDays(-367) || to>DemoStore.CairoToday().AddDays(1))
                        throw new ArgumentException("Check the selected dates.");
                    firstDay=from;lastDay=to;
                    break;
                case "export":ExportDashboard(data.Deserialize<string[]>()??[]);return;
                case "diagnostics":ExportDashboard(null);return;
                case "issue":
                    store.ChangeIncident(account,data.Deserialize<IssueChange>(Web)??throw new ArgumentException());
                    Reply(new {receipt=new Receipt()});
                    return;
                case "refresh":break;
                default:throw new ArgumentException("Unknown dashboard request.");
            }
            await RefreshDashboard();
        }
        catch(OperationCanceledException) when(dashboardLifetime.IsCancellationRequested) { }
        catch(Exception ex) when(ex is ArgumentException or IOException or JsonException or UnauthorizedAccessException
            or InvalidOperationException or KeyNotFoundException or FormatException or System.Runtime.InteropServices.COMException)
        {
            if(browser==null)return;
            if(health==null)DashboardFailed(ex.GetType().Name);
            else Reply(new {error="Could not complete the request. Refresh and try again."});
        }
    }

    private void ExportDashboard(string[]? keys)
    {
        if(health==null)return;
        var ids=keys?.ToHashSet();
        var rows=auditRows.Where(x=>ids?.Contains(x.Key)==true).ToArray();
        if(ids!=null && (ids.Count!=rows.Length || rows.Length==0))
            throw new ArgumentException("Refresh before exporting.");
        var dialog=new SaveFileDialog{
            FileName=$"Briefcase-{(ids==null?"Diagnostics":"Activity")}-{DateTime.Now:yyyyMMdd-HHmmss}",
            Filter=ids==null?"Diagnostics archive|*.zip":"Excel workbook|*.xlsx"};
        if(dialog.ShowDialog(this)!=true){Reply(new{message="Export cancelled"});return;}
        using var output=new MemoryStream();
        if(ids==null)Diagnostics.Write(output,health,store.WorkspaceBytes);
        else AttendanceWorkbook.WriteAudit(output,rows);
        File.WriteAllBytes(dialog.FileName,output.ToArray());
        Reply(new{message="Saved"});
    }

    private async Task RefreshDashboard()
    {
        int current=++request;
        var today=DemoStore.CairoToday();
        var now=DateTime.UtcNow;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        auditRows=store.DashboardRows(account,firstDay??today,lastDay??today);
        timer.Stop();
        if(health?.Latest==null || now-health.Latest.At>=TimeSpan.FromSeconds(14))
        {
            var (cpu,memory,model)=await machine.Read(Probe,dashboardLifetime.Token);
            if(current!=request || browser==null)return;
            var volume=new DriveInfo(store.WorkspaceDrive);
            var latest=new Measurement(now,cpu,memory,volume.AvailableFreeSpace,volume.TotalSize,(int)timer.ElapsedMilliseconds,1,model);
            var values=store.DashboardMetrics(account,cpu,memory,true);
            var m=values.Days.Single(x=>x.Day==today);
            var ai=new AiSummary(m.EnglishCount+m.ArabicCount+m.Failed,m.Failed,
                m.EnglishCount>0?(int)(m.English/m.EnglishCount):null,m.ArabicCount>0?(int)(m.Arabic/m.ArabicCount):null);
            var trend=values.Days.Select(d=>new Trend(d.Day,d.CpuCount>0?d.Cpu/d.CpuCount:null,
                d.MemoryCount>0?d.Memory/d.MemoryCount:null)).ToArray();
            string[] alerts=latest.Free<latest.Total*.15?[latest.Free<latest.Total*.05?"Critical · Less than 5% storage free":"Less than 15% storage free"]:[];
            health=new(latest,started,trend,values.Issues,ai,alerts);
        }
        else health=health with { Issues=store.DashboardMetrics(account,null,null,false).Issues };
        var version=typeof(App).Assembly.GetName().Version!.ToString();
        var members=store.Accounts.Select(a=>new {id=a.PersonId,name=a.Name,role=a.Role.ToString(),
            lead=store.LeadershipFor(a.PersonId)!=null,suspended=store.Suspended(a.PersonId),
            leaderId=store.SupervisorOf(a.PersonId)?.PersonId}).ToArray();
        var backup=store.BackupHistory(account).FirstOrDefault()?.LastWriteTimeUtc;
        var support=store.Tickets(account).Count(t=>t.Status!="Resolved");
        var local=new {name=account.Name,backup,support,attendance=AttendanceStatus.Text,departure=DepartureButton.IsEnabled};
        var device=new Device(Guid.Empty,Environment.MachineName+" · LOCAL-PC0001",account.Name,
            "Local",account.Name,true,1,now,false,Environment.OSVersion.VersionString,version,[account.Name]);
        Reply(new{local,panel=new{members,devices=new[]{device},events=Array.Empty<string>(),databaseBytes=store.WorkspaceBytes},
            auditRows,health,version,localCode="Local"});
    }
}
