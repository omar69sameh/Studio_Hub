using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StudioHub;
public partial class MainWindow
{
    Task DownloadNewAssignments()=>RunPackageOperation("Checking project folders…",
        ()=>store.DownloadAssignments(account,DemoStore.DesignerRoot(account)),
        count=>StatusText.Text=count==0?"":$"Downloaded {count} project(s) to your project folder.");

    void StartSync()
    {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
        const string offline="Connection interrupted. Changes need a server confirmation. Reconnecting…";
        bool busy=false;
        int failures=0;
        void Reconnect()
        {
            if(failures==0)StatusText.Text=offline;
            failures=Math.Min(4,failures+1);
            timer.Interval=TimeSpan.FromSeconds(Math.Min(30,3<<failures));
        }
        HashSet<string> Assigned() => store.Projects.Where(p=>p.DeliveredOn==null && p.IsDesignAvailableTo(account.Name))
            .Select(p=>p.Id).ToHashSet();
        var downloads=account.Can(P.Downloads) && !App.Practicing &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BRIEFCASE_UI_PROFILE"));
        var assignments=downloads ? Assigned() : [];
        bool DeferRefresh()=>!IsLoaded||!IsEnabled||OwnedWindows.Count!=0||packageOperationRunning||
            System.Windows.Input.Keyboard.FocusedElement is TextBox { IsReadOnly:false };
        async void Updated()
        {
            if(!IsLoaded)return;
            if(account.Can(P.Projects))RefreshAssignmentProjects((ProjectsGrid.SelectedItem as Project)?.Id);
            if(account.Can(P.Work))LoadDesignerProjects((DesignerGrid.SelectedItem as DesignerRow)?.Project.Id);
            if(account.CanViewFinance)RefreshAccountingMonths();
            if(account.Can(P.Notifications))LoadNotifications();
            if(HomeNav.IsChecked==true)LoadHome();
            if(MyDayNav.IsChecked==true)LoadMyDay();
            if(CreativeNav.IsChecked==true)LoadCreativeWorkspace();
            if(MyCheckupsNav.IsChecked==true)LoadMyCheckups(null);
            if(MeetingsNav.IsChecked==true)LoadMeetings();
            if(LeaveRequestsNav.IsChecked==true)LoadLeaveRequests();
            if(TeamNav.IsChecked==true)OpenTeam();
            reports?.SyncReport();
            RefreshAttendanceStatus();
            if(downloads)
            {
                var current=Assigned();
                if(!current.IsSubsetOf(assignments))
                {
                    await DownloadNewAssignments();
                }
                assignments=current;
            }
        }
        if(downloads)Loaded+=async (_,_)=>await DownloadNewAssignments();
        timer.Tick+=async (_,_)=>{
            if(busy||!IsLoaded||packageOperationRunning)return;
            busy=true;
            try
            {
                if(!await store.SessionActive()){if(IsLoaded)store.Expire();return;}
                if(!DeferRefresh())await store.Poll(DeferRefresh);
                failures=0;
                timer.Interval=TimeSpan.FromSeconds(3);
                if(StatusText.Text==offline)StatusText.Text="";
            }
            catch(HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.Unauthorized)
            {if(IsLoaded)store.Expire();}
            catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or System.IO.IOException or
                UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
            {Reconnect();}
            finally{busy=false;}
        };
        store.RemoteChanged+=Updated;
        Closed+=(_,_)=>{timer.Stop();store.RemoteChanged-=Updated;};
        timer.Start();
    }
}
