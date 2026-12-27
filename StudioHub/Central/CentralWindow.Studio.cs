using Briefcase.Central;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.IO;

namespace StudioHub;

public partial class CentralWindow
{
    CancellationTokenSource? lifetime;
    readonly HashSet<(Guid,int)> jobs=[];
    DateOnly period;
    WrapPanel? tools;
    bool Can(Rights right)=>session?.Rights.HasFlag(right)==true;
    Button Link(Panel panel,string label,Func<Task> action, bool primary=false)
    {
        var b=new Button{Content=label,Margin=new Thickness(0,4,8,4),Style=(Style)FindResource(primary?"Primary":"Mint")};
        panel.Children.Add(b);
        b.Click+=async (_,_)=>await Run(action);
        return b;
    }
    static TextBlock Caption(Panel panel,string label,bool heading=false)
    {
        var t=new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,6)};
        if(heading){t.FontSize=21;t.FontWeight=FontWeights.SemiBold;}
        panel.Children.Add(t);
        return t;
    }
    static StackPanel Card(Panel panel)
    {
        var contents=new StackPanel();
        panel.Children.Add(new Border{CornerRadius=new CornerRadius(18),Padding=new Thickness(16,8,16,12),
            Margin=new Thickness(0,4,0,8),Background=Brushes.White,Child=contents});
        return contents;
    }
    void ClearStudio()
    {
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime=null;
        jobs.Clear();
        PageContent.Children.Clear();
        StudioNav.Children.Clear();
        tools=null;
        AiStatus.Text="";
    }
    void StartStudio()
    {
        ClearStudio();
        lifetime=new();
        var today=DemoStore.CairoToday();
        period=new(today.Year,today.Month,1);
        teamReport=false;
        Link(StudioNav,"Projects",()=>Refresh(selected?.Id));
        Link(StudioNav,"Agenda",Agenda);
        Link(StudioNav,"Attendance",Hours);
        if(session!.Role=="Admin" && Can(Rights.AllProjects) || session.Role=="Accountant" && Can(Rights.BillingQueue|Rights.Finance))
            Link(StudioNav,"Reports",Reports);
        if(Can(Rights.BillingQueue|Rights.Finance|Rights.Pay))Link(StudioNav,"Invoices",Invoices);
        Link(StudioNav,"Sign out",async ()=>{await client.Logout();session=null;Close();});
    }
    void Page(string title,Func<Task> reload,bool monthly=false)
    {
        ProjectPage.Visibility=Visibility.Collapsed;
        WorkspacePage.Visibility=Visibility.Visible;
        WorkspacePage.ScrollToTop();
        PageContent.Children.Clear();
        Caption(PageContent,title+(monthly?$"   ·   {period:MMMM yyyy}":""),true);
        tools=new WrapPanel();
        PageContent.Children.Add(tools);
        if(monthly)
        {
            Link(tools,"‹ Previous",async ()=>{period=period.AddMonths(-1);await reload();});
            Link(tools,"Next ›",async ()=>{period=period.AddMonths(1);await reload();});
        }
        Link(tools,"Refresh",reload);
    }

    void BriefPanel(Item row)
    {
        if(!Can(Rights.Files))return;
        if(Can(Rights.AllProjects) && (Can(Rights.Intake)||Can(Rights.Revise)) && row.Analysis?.Arabic==null)
            Link(Actions,row.Analysis==null?"Analyze brief":"Prepare Arabic",()=>{QueueAnalysis(row);return Task.CompletedTask;});
        if(row.Analysis is not {} result)return;
        Caption(History,$"Brief summary   ·   v{result.Source}   ·   Verify against source",true);
        var language=new WrapPanel();
        History.Children.Add(language);
        var text=Caption(History,result.English);
        if(result.Arabic is {} ar)
        {
            Link(language,"English",()=>{text.Text=result.English;text.FlowDirection=FlowDirection.LeftToRight;return Task.CompletedTask;});
            Link(language,"العربية",()=>{text.Text=ar;text.FlowDirection=FlowDirection.RightToLeft;return Task.CompletedTask;});
        }
    }
    async void QueueAnalysis(Item row)
    {
        if(lifetime==null || !Can(Rights.Files))return;
        var token=lifetime.Token;
        var source=row.History.LastOrDefault(x=>x.Action is "create" or "revise");
        if(source==null || !jobs.Add((row.Id,source.Version)))return;
        void Status(string s){if(!token.IsCancellationRequested)AiStatus.Text=row.Plan.Title+"   ·   "+s;}
        try
        {
            Status("Reading brief…");
            var english=row.Analysis?.English;
            if(english==null)
            {
                var bytes=await client.File(row.Id,source.Version);
                token.ThrowIfCancellationRequested();
                var progress=new Progress<string>(Status);
                var draft=await Task.Run(()=>OllamaBriefSummary.DraftAsync("",[new BriefAttachment(source.FileName!,bytes)],progress,token),token);
                token.ThrowIfCancellationRequested();
                if(draft.Analysis.NeedsRetry){Status("Incomplete analysis. Check the source and retry.");return;}
                english=draft.Text;
                await client.Publish(row.Id,new(source.Version,english,null));
            }
            token.ThrowIfCancellationRequested();
            Status("English saved. Preparing Arabic…");
            var arabic=await ArabicSummary.TranslateAsync(english,token);
            token.ThrowIfCancellationRequested();
            await client.Publish(row.Id,new(source.Version,english,arabic));
            Status("Summary ready. Refresh to view both languages.");
        }
        catch(System.Net.Http.HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.Conflict)
        { Status("Brief or summary changed. Refresh to see the latest version."); }
        catch(Exception){Status("Analysis paused. Check local Ollama and the connection, then refresh and retry.");}
        finally{if(!token.IsCancellationRequested)jobs.Remove((row.Id,source.Version));}
    }

    static DateTimeOffset Local(DateTime at)=>DemoStore.InCairo(new DateTimeOffset(at));
    static string Duration(TimeSpan? value)=>value is {} t?$"{(int)t.TotalHours}:{t.Minutes:D2}":"—";
    internal static AttendanceReport BuildHours(DateOnly month,Shift[] shifts)
    {
        var workdays=Enum.GetValues<DayOfWeek>().Take(5).ToHashSet();
        var days=shifts.Select(s=>{
            var start=Local(s.Arrival);
            DateTimeOffset? end=s.Departure is {} d?Local(d):null;
            var worked=end-start;
            var late=start.TimeOfDay-DemoStore.DefaultShiftStart.ToTimeSpan();
            bool scheduled=workdays.Contains(s.Day.DayOfWeek);
            var status=new AttendanceRecord(s.Name,s.Name,s.Day,start,end,s.Proposed,s.ApprovedBy).Status(DemoStore.InCairo(DateTimeOffset.UtcNow).DateTime);
            return new AttendanceReportDay(s.Name,s.Name,s.Day,start,end,scheduled,false,
                scheduled && late>TimeSpan.Zero?late:TimeSpan.Zero,worked,DemoStore.DailyOvertime(worked),status);
        }).ToArray();
        var rows=days.GroupBy(d=>d.PersonId).Select(g=>new MonthlyAttendanceRow(g.Key,g.Key,g.Count(),0,
            g.Count(x=>x.Late>TimeSpan.Zero),TimeSpan.FromTicks(g.Sum(x=>x.Late?.Ticks??0)),
            TimeSpan.FromTicks(g.Sum(x=>x.Worked?.Ticks??0)),TimeSpan.FromTicks(g.Sum(x=>x.Overtime?.Ticks??0)),
            g.Count(x=>x.Status is "Missing departure" or "Pending approval"))).ToArray();
        return new(month,DemoStore.DefaultShiftStart,workdays,rows,days,rows.ToDictionary(x=>x.PersonId,x=>x.PersonId));
    }
    async Task Hours()
    {
        var shifts=await client.Attendance(period)??[];
        var report=BuildHours(period,shifts);
        Page("Attendance",Hours,true);
        if(report.Days.Any(x=>x.PersonId==session!.Name && x.Status=="In progress"))
            Link(tools!,"Departure",async ()=>{await client.Clock("departure");await Hours();},true);
        if(session!.Role=="Admin" && Can(Rights.AllProjects))
            Link(tools!,"Attendance Excel",()=>{SaveExcel("Attendance",path=>AttendanceWorkbook.Write(path,report));return Task.CompletedTask;});
        Caption(PageContent,"Cairo time   ·   10 AM start, Sunday–Thursday   ·   Overtime after 8 hours");
        if(report.Days.Length==0)Caption(PageContent,"No attendance recorded this month.");
        foreach(var d in report.Days)
        {
            var card=Card(PageContent);
            Caption(card,$"{d.PersonName}   ·   {d.Date:ddd d MMM}   ·   {d.Arrival:h:mm tt} – {d.Departure:h:mm tt}   ·   {d.Status}",true);
            Caption(card,$"Worked {Duration(d.Worked)}      Overtime {Duration(d.Overtime)}      Late {Duration(d.Late)}");
            bool approve=d.Status=="Pending approval" && session.Role=="Admin" && d.PersonId!=session.Name;
            if(!approve && !(d.Status=="Missing departure" && d.PersonId==session.Name && session.Role is "Designer" or "Creative"))continue;
            var shift=shifts.Single(s=>s.Day==d.Date && s.Name==d.PersonId);
            var value=Local(shift.Proposed??shift.Arrival.AddHours(8));
            var bar=new WrapPanel();
            card.Children.Add(bar);
            var hour=new ComboBox{ItemsSource=Enumerable.Range(0,24).Select(h=>new DateTime(2000,1,1,h,0,0).ToString("h tt")),SelectedIndex=value.Hour};
            var minute=new ComboBox{ItemsSource=Enumerable.Range(0,60).Select(i=>i.ToString("D2")),SelectedIndex=value.Minute};
            bar.Children.Add(hour);bar.Children.Add(minute);
            Link(bar,approve?"Approve departure":"Request correction",async ()=>{
                var time=d.Date.ToDateTime(new TimeOnly(hour.SelectedIndex,minute.SelectedIndex));
                if(time<d.Arrival!.Value.DateTime && time.Hour<7)time=time.AddDays(1);
                var utc=TimeZoneInfo.ConvertTimeToUtc(time,TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"));
                await client.Correct(new(d.PersonId,d.Date,utc,approve));
                await Hours();
            });
        }
    }
    void SaveExcel(string label,Action<string> write)
    {
        var dialog=new SaveFileDialog{Filter="Excel|*.xlsx",FileName=$"{label} {period:yyyy-MM}.xlsx"};
        if(dialog.ShowDialog(this)==true)write(dialog.FileName);
    }
}
