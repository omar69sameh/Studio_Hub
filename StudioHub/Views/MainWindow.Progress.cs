using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

public partial class MainWindow
{
    private ProgressSession? progress;

    private void InitProgress()
    {
        if (!store.CanViewProgress(account)) return;
        TeamProgress.Visibility = VisibleWhen(account.Can(P.Team));
        ProgressButton.Visibility = VisibleWhen(account.Role == DemoRole.Designer);
        Closed += (_,_) => progress?.Dispose();
        if (account.Role == DemoRole.Designer && store.ClockRecord(account, DateTime.Now) is { DepartureAt: null } clock &&
            store.CanTrack(account, clock.Date))
        {
            StartProgress(clock.Date);
            // Let the missing-departure dialog finish before asking for today's screenshot.
            void ShowStart(object? sender, EventArgs args)
            {
                ContentRendered -= ShowStart;
                if (IsVisible) ProgressView.Safe(this,()=>OpenProgressPanel());
            }
            ContentRendered += ShowStart;
        }
    }

    private void StartProgress(DateOnly date)
    {
        if (progress?.Running == true) return;
        progress = new ProgressSession(store, account, date, label => ProgressButton.Content = label);
    }

    private void ProgressClick(object sender, RoutedEventArgs e) => ProgressView.Safe(this, () =>
    {
        if (sender == TeamProgress)
        {
            DailyProgressPage.Children.Clear();
            ProgressView.Show(this, store, account, host: DailyProgressPage, back: () => Navigate(TeamNav, new RoutedEventArgs()));
            if (DailyProgressPage.Children.Count == 0) return;
            PageHeading.Visibility = TeamPage.Visibility = Visibility.Collapsed;
            DailyProgressPage.Visibility = Visibility.Visible;
            PageScroll.ScrollToTop();
        }
        else OpenProgressPanel();
    });

    private void OpenProgressPanel(bool departure = false)
    {
        if (account.Role != DemoRole.Designer || store.ClockRecord(account, DateTime.Now) is not { DepartureAt: null } clock ||
            !store.CanTrack(account,clock.Date))
        {
            ProgressView.Show(this, store, account);
            return;
        }
        var window = DialogWindow(this, "Daily progress", 740, 735);
        var body = WorkspaceDialogs.Body(window);
        var policy = store.LocalPolicy()!;
        var log = progress?.Running == true ? progress.Log : store.ReadProgress(account, account.PersonId, clock.Date);
        bool required = store.NeedsDailyPair(account, log);
        bool Active(Project p) => DemoStore.ActiveAssignment(p, account);
        WorkspaceDialogs.Text(body, departure ? "Wrap up your day" : "Your daily progress", 28);
        WorkspaceDialogs.Text(body, App.Practicing ? "Test session · Temporary screenshots only" : $"Studio PC · {Environment.MachineName} · {policy.Days} days of local history",16);
        WorkspaceDialogs.Text(body, departure ? "Tracking has stopped. If you cancel departure, you can resume tracking from Daily progress." :
            progress?.Running == true ? "Tracking is on for this shift. Departure stops tracking." : "Tracking is paused.", 16);
        WorkspaceDialogs.Text(body, App.Practicing ? "App activity is simulated. Share sample images, then sign out to review them as an admin." : $"While on, Briefcase estimates interaction every 15 seconds, even minimized. It groups apps outside the design list as Other. Idle starts after {policy.IdleMinutes} minutes. File types and change times come from assigned desktop folders. No typing, window titles or automatic screenshots. You, your leader and authorized managers{(policy.DeveloperView ? " and the developer" : "")} can view these records.");
        var tools = new WrapPanel();
        body.Children.Add(tools);
        if (!departure)
            ProgressView.Button(tools, progress?.Running == true ? "Pause tracking" : "Resume tracking", () => {
                if (progress?.Running == true) progress.Stop();
                else StartProgress(clock.Date);
                window.Close();
            }, "Primary");
        var historyLabel = store.ProgressPeople(account).Length > 1 ? "My day & team progress" : "My day & month";
        ProgressView.Button(tools,historyLabel,()=>ProgressView.Show(window,store,account));
        var available = store.Projects.Where(p => p.IsDesignAvailableTo(account.Name) &&
                (p.DeliveredOn == null || log.Shots.Any(s => s.Project == p.Id))).ToArray();
        var projects = available.Where(p => !required || Active(p))
            .OrderByDescending(p => log.Pair(p.Id) is { Start: not null, End: null })
            .ThenByDescending(Active).ToArray();
        if (required) WorkspaceDialogs.Text(body,
            "Share a start and an end image of the same project today. Both are required before departure.",16);
        var project = new ComboBox { ItemsSource = projects, DisplayMemberPath="Title", SelectedIndex=projects.Length > 0 ? 0 : -1 };
        FormField(body,"Project",project);
        var start = new Image { Height=148, Stretch=Stretch.Uniform };
        var preview = new Image { Height=148, Stretch=Stretch.Uniform };
        var frames = new System.Windows.Controls.Primitives.UniformGrid { Columns=2, Margin=new Thickness(0,8,0,8) };
        foreach (var (label,img) in new[]{("Starting point",start),("Preview before sharing",preview)})
        {
            var side = new StackPanel();
            WorkspaceDialogs.Text(side,label,15);
            side.Children.Add(img);
            frames.Children.Add(side);
        }
        Button? shareEnd = null;
        Button? shareStart = null;
        void Refresh()
        {
            bool started = project.SelectedItem is Project selected && log.Pair(selected.Id).Start != null;
            if (shareEnd != null) shareEnd.Visibility = VisibleWhen(started);
            if (shareStart != null)
            {
                shareStart.Visibility = VisibleWhen(!departure || !started);
                shareStart.Content = started ? "Replace start" : "Share start";
            }
            start.Source = null;
            preview.Source = null;
            if (project.SelectedItem is Project p && log.Shots.LastOrDefault(s=>s.Project==p.Id && !s.End) is { } shot)
                start.Source = WorkspaceDialogs.DecodeScreenshot(store.ReadProgressImage(account, account.PersonId, clock.Date, shot.Image));
        }
        project.SelectionChanged += (_,_)=>ProgressView.Safe(window,Refresh);
        if (progress?.Running == true)
        {
            var modes = new WrapPanel();
            body.Children.Add(modes);
            if (progress.Context != null)
                ProgressView.Button(modes,"End " + progress.Context,()=>{progress.SetContext(null,null,0);window.Close();});
            else
            {
                ProgressView.Button(modes,"Rendering · 60 min",()=> {
                    if (project.SelectedItem is not Project p) throw new ArgumentException("Choose a project.");
                    progress.SetContext("Rendering (reported)",p.Id,60);
                    window.Close();
                });
                var now = DemoStore.InCairo(DateTimeOffset.Now).DateTime;
                foreach (var p in available)
                foreach (var m in p.Meetings ?? [])
                {
                    var begin = m.Day.ToDateTime(m.Time);
                    var remaining = (int)Math.Ceiling((begin.AddMinutes(m.Minutes) - now).TotalMinutes);
                    if (m.Confirmed && !m.Cancelled && m.Attendees.Contains(account.PersonId) && now >= begin && remaining > 0)
                        ProgressView.Button(modes,"Join · " + m.Title,()=> {
                            progress.SetContext("Meeting (confirmed)",p.Id,remaining); window.Close();
                        });
                }
            }
            WorkspaceDialogs.Text(body,"Use a timer while rendering or confirm an ongoing scheduled meeting. These intervals replace interaction estimates.");
        }
        body.Children.Add(frames);
        var actions = new WrapPanel();
        body.Children.Add(actions);
        ProgressView.Button(actions,"Upload image",()=> {
            var pick = new OpenFileDialog {Filter="Images|*.png;*.jpg;*.jpeg;*.bmp"};
            if (pick.ShowDialog(window)!=true) return;
            if (new FileInfo(pick.FileName).Length > 25000000) throw new ArgumentException("Choose an image under 25 MB.");
            preview.Source = WorkspaceDialogs.DecodeScreenshot(File.ReadAllBytes(pick.FileName));
        });
        ProgressView.Button(actions,"Paste screenshot",()=> {
            if (!Clipboard.ContainsImage()) throw new ArgumentException("Use Windows + Shift + S to capture the design first.");
            preview.Source = Clipboard.GetImage();
        });
        WorkspaceDialogs.Text(body,"Use Windows + Shift + S to select only your artwork. Check the preview before sharing.");
        var note = FormText(body,"Progress or blockers (optional)","");
        note.MaxLength = 500;
        var save = new WrapPanel{Margin=new Thickness(0,14,0,0)};
        body.Children.Add(save);
        void Share(bool finish)
        {
            if (project.SelectedItem is not Project p || preview.Source is not BitmapSource picture)
                throw new ArgumentException("Select a project and an image to share.");
            if (!store.CanTrack(account,clock.Date)) throw new ArgumentException("The shift has ended.");
            if (!finish && log.Pair(p.Id).End != null &&
                MessageBox.Show(window,"A new start needs a new end image and review. Keep the old pair in history and continue?",
                    "Replace start",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var bytes = WorkspaceDialogs.EncodeScreenshot(picture);
            var shot = new ProgressShot(DateTimeOffset.Now,p.Id,finish,note.Text.Trim(),Guid.NewGuid());
            log.Shots.Add(shot);
            try { store.SaveProgress(account,log,bytes); }
            catch { log.Shots.Remove(shot); throw; }
            if (departure && !finish)
            {
                note.Clear();
                Refresh();
                return;
            }
            window.Close();
        }
        shareEnd = ProgressView.Button(save,departure ? "Share end & depart" : "Share end",()=>Share(true),"Primary");
        shareStart = ProgressView.Button(save,"Share start",()=>Share(false),"Mint");
        ProgressView.Button(save,departure ? (required ? "Cancel departure" : "Continue to departure") : "Close",window.Close,"Quiet");
        ProgressView.Safe(window,Refresh);
        ProgressView.Safe(this,()=>window.ShowDialog());
    }
}

internal static partial class ProgressView
{
    internal static void Safe(Window parent, Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(parent,ex.Message,"Daily progress",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }

    internal static Button Button(Panel panel,string label,Action run,string style="Mint")
    {
        var button = new Button {Content=label,Margin=new Thickness(0,4,8,4)};
        button.SetResourceReference(FrameworkElement.StyleProperty,style);
        button.Click+=(_,_)=>Safe(Window.GetWindow(panel),run);
        panel.Children.Add(button);
        return button;
    }

    private static string Duration(int seconds) => $"{seconds/3600}h {seconds%3600/60:00}m {seconds%60:00}s";
    private static string Time(DateTimeOffset stamp) => stamp.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture);
    private static IEnumerable<(WorkDay Record, AttendanceRecord? Attendance)> WithAttendance(
        DemoStore store, WorkDay[] records) =>
        records.Select(record => (record, store.Attendance.FirstOrDefault(a =>
            a.PersonId == record.Person && a.Date == record.Day)));

    private static string Hours(TimeSpan? value) => value is { } time
        ? Duration((int)time.TotalSeconds) : "—";

    private static void ExportMonth(DemoStore store, DemoAccount viewer, DateOnly date, string path)
    {
        if (!viewer.IsSuperAdmin) viewer.Require(P.Team | P.ReportExport);
        var period = store.ReadProgressPeriod(viewer, date, true);
        if (period.Count == 0 && !store.CanViewProgress(viewer)) throw new ArgumentException("Report unavailable.");
        var attendance = store.BuildAttendanceReport(date, DemoStore.DefaultShiftStart, DemoStore.DefaultAttendanceDays)
            .Days.ToDictionary(d => (d.PersonId,d.Date));
        using var output=new StreamWriter(path,false,new System.Text.UTF8Encoding(true));
        output.WriteLine("Designer,Date,Arrival,Departure,Design interaction seconds,Other interaction seconds,Idle seconds,Away seconds,Reported rendering seconds,Confirmed meeting seconds,Unclassified seconds,Start images,End images,File signals,Render output signals,Worked seconds,Overtime seconds,Late seconds,Activity source");
        foreach(var (p, records) in period)
        {
            foreach(var (record,clock) in WithAttendance(store, records))
            {
                if(clock==null && record.Activity.Count+record.Shots.Count+record.Changes.Count==0)continue;
                var row = attendance.GetValueOrDefault((p.PersonId,record.Day));
                var counts=new[]{"Design interaction","Other interaction","Idle","Away","Rendering (reported)","Meeting (confirmed)","Unclassified"}
                    .Select(state=>record.Activity.Where(a=>a.State==state).Sum(a=>a.Seconds));
                var name=p.Name.Replace('"',' ').Replace('\n',' ').Replace('\r',' ').Trim();
                if(name.Length>0 && "=+-@".Contains(name[0]))name="'"+name;
                output.WriteLine($"\"{name}\",{record.Day:yyyy-MM-dd},{clock?.ArrivalLabel},{clock?.DepartureLabel},{string.Join(",",counts)},{record.Shots.Count(s=>!s.End)},{record.Shots.Count(s=>s.End)},{record.Changes.Count},{record.Changes.Count(change=>change.RenderOutput)},{(long?)row?.Worked?.TotalSeconds},{(long?)row?.Overtime?.TotalSeconds},{(long?)row?.Late?.TotalSeconds},{(App.Practicing?"Simulated":"Studio") }");
            }
        }
    }

    private static void CompareImages(Window window, string title, BitmapSource first, BitmapSource last)
    {
        var compare=DialogWindow(window,title,920,670);
        var layout=Body(compare);
        var frame=new Grid {Height=490,ClipToBounds=true};
        frame.Children.Add(new Image {Source=last});
        var layer=new Image {Source=first};
        frame.Children.Add(layer);
        var slider=new Slider {Minimum=0,Maximum=1,Value=.5,Margin=new Thickness(0,16,0,0)};
        void Split()=>layer.Clip=new RectangleGeometry(new Rect(0,0,slider.Value*layer.ActualWidth,layer.ActualHeight));
        slider.ValueChanged+=(_,_)=>Split();
        layer.SizeChanged+=(_,_)=>Split();
        Text(layout,"Start on the left   ·   End on the right",18);
        layout.Children.Add(frame);layout.Children.Add(slider);compare.ShowDialog();
    }

    internal static void Show(Window owner, DemoStore store, DemoAccount viewer, bool monthly=false, StackPanel? host=null, Action? back=null)
    {
        var people = store.ProgressPeople(viewer);
        if (people.Length==0 && !store.CanViewProgress(viewer)) return;
        var window=host == null ? DialogWindow(owner,"Daily progress",1360,900) : owner;
        if (host == null) window.WindowState=WindowState.Maximized;
        var body=host ?? Body(window);
        var bar=new WrapPanel { Margin=new Thickness(0,0,0,10) };
        var top=new DockPanel();
        body.Children.Add(top);
        var heading=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,0,16,10) };
        top.Children.Add(heading);
        if (back != null) Button(heading,"‹ Team",back,"Quiet");
        heading.Children.Add(Label("Daily progress",30,true));
        bar.HorizontalAlignment=HorizontalAlignment.Right;
        top.Children.Add(bar);
        top.SizeChanged+=(_,_)=>DockPanel.SetDock(heading,top.ActualWidth<(App.Practicing?1180:1000)?Dock.Top:Dock.Left);
        if (people.Length == 0)
        {
            Text(body,"No designer accounts are available in this workspace.");
            if(host==null) window.ShowDialog();
            return;
        }
        if (viewer.Role == DemoRole.Admin && store.LocalPolicy() == null)
            Text(body,"Tracking is off on this device. Records from other PCs are not synced.");
        bool listMode=false;
        var person=new ComboBox {ItemsSource=people,DisplayMemberPath="Name",SelectedIndex=0,Width=148,Margin=new Thickness(0,4,10,4)};
        var day=new CalendarDatePicker {Date=DateOnly.FromDateTime(DateTime.Today),Width=156,Margin=new Thickness(0,4,10,4)};
        bar.Children.Add(person);
        bar.Children.Add(day);
        var content=new StackPanel();
        body.Children.Add(content);
        StackPanel Card(string title,string tint="White")
        {
            var inner=new StackPanel();
            var card=new Border {Child=inner, CornerRadius=new CornerRadius(22),Padding=new Thickness(20),Margin=new Thickness(0,0,0,13)};
            card.Background=tint=="White"?Brushes.White:(Brush)window.FindResource(tint);
            content.Children.Add(card);
            Text(inner,title,19);
            return inner;
        }
        string Title(string id)=>store.Projects.FirstOrDefault(p=>p.Id==id)?.Title??"Former project";
        void Refresh()
        {
            content.Children.Clear();
            if (person.SelectedItem is not DemoAccount member || day.Date is not DateOnly date) return;
            var period = store.ReadProgressPeriod(viewer, date, monthly);
            if (!period.TryGetValue(member, out var records)) throw new ArgumentException("No access to these records.");
            var days = WithAttendance(store, records).ToArray();
            var activity=days.SelectMany(d=>d.Record.Activity).ToArray();
            var changes=days.SelectMany(d=>d.Record.Changes).ToArray();
            var attendance = store.BuildAttendanceReport(date,DemoStore.DefaultShiftStart,DemoStore.DefaultAttendanceDays)
                .Days.Where(d => d.PersonId == member.PersonId).ToDictionary(d => d.Date);
            if (!monthly)
            {
                ShowDashboard(content,window,store,viewer,member,records[0],attendance.GetValueOrDefault(date),
                    Title,Refresh,listMode,value=>listMode=value);
                if(App.Practicing) Text(content,"Simulated activity · Sample day shows a full shift. Today shows your test screenshots.");
            }
            if (period.Count>1)
            {
                var team=Card("Designers · "+date.ToString(monthly?"MMMM yyyy":"d MMM yyyy",CultureInfo.InvariantCulture));
                foreach(var (p, entries) in period)
                {
                    var recent=entries.SelectMany(d=>d.Activity).LastOrDefault();
                    var latest=recent==null?"No samples":monthly?Duration(entries.Sum(d=>d.Activity.Sum(a=>a.Seconds)))+" sampled":
                        $"Last sample · {Time(recent.At.AddSeconds(recent.Seconds))} · {recent.State}";
                    Button(team,$"{p.Name}   ·   {latest}   ·   {(monthly ? entries.Sum(d=>d.Shots.Count)+" images" : entries[0].CheckpointStatus())}",()=>person.SelectedItem=p,p==member?"Primary":"Mint");
                }
            }
            if (!monthly) return;
            var summary=Card(member.Name+"  ·  Month","LinkMint");
            var measured=days.Where(d=>d.Attendance is { ArrivalAt:not null,DepartureAt:not null })
                .Sum(d=>(d.Attendance!.DepartureAt!.Value-d.Attendance.ArrivalAt!.Value).TotalSeconds);
            Text(summary,$"{days.Count(d=>d.Attendance?.ArrivalAt!=null)} days present · {Duration((int)measured)} closed shifts · {days.Count(d=>d.Record.Shots.Any(s=>s.End))} days with end images");
            if(activity.Length==0) Text(summary,"No activity samples for this period.");
            foreach(var g in activity.GroupBy(a=>a.State)) Text(summary,$"{g.Key}    {Duration(g.Sum(a=>a.Seconds))}",15);
            if (activity.Any(a=>a.App!="—"))
            {
                var apps=Card("Applications · Foreground / recent interaction");
                foreach(var g in activity.Where(a=>a.App!="—").GroupBy(a=>a.App).OrderByDescending(g=>g.Sum(a=>a.Seconds)))
                    Text(apps,$"{g.Key}     {Duration(g.Sum(a=>a.Seconds))}   /   {Duration(g.Where(a=>a.State.EndsWith("interaction")).Sum(a=>a.Seconds))}");
            }
            int renderCount = changes.Count(c=>c.RenderOutput);
            if(renderCount>0) Text(summary,$"{renderCount} render or video output signals in final submission folders · file changes only");
            {
                var outcomes=store.ProgressOutcomes(viewer,member,date);
                Text(summary,$"{outcomes.Delivered} assigned projects delivered  ·  {outcomes.Checkpoints} checkpoint submissions" +
                    (outcomes.Reviewed is > 0 ? $"  ·  {outcomes.Positive}/{outcomes.Reviewed} positive reviews" : ""),15);
                var list=Card("Daily breakdown");
                foreach(var d in days.Where(d=>d.Attendance!=null||d.Record.Activity.Count+d.Record.Shots.Count>0))
                    Button(list,$"{d.Record.Day:dd MMM}   ·   {Hours(attendance.GetValueOrDefault(d.Record.Day)?.Worked)} worked   ·   {Duration(d.Record.Activity.Sum(a=>a.Seconds))} sampled   ·   {d.Record.Shots.Count} images   ·   {d.Record.Changes.Count} file signals",()=>{
                        monthly=false;
                        if (day.Date == d.Record.Day) Refresh();
                        else day.Date = d.Record.Day;
                    });
                return;
            }
        }
        if (App.Practicing)
        {
            void GoTo(DateOnly target)
            {
                monthly=false;
                if (day.Date == target) Refresh();
                else day.Date=target;
            }
            Button(bar,"Sample day",()=>GoTo(PracticeSession.SampleDate),"Primary");
            Button(bar,"Today",()=>GoTo(DateOnly.FromDateTime(DateTime.Today)));
        }
        Button(bar,"Day",()=>{monthly=false;Refresh();});
        Button(bar,"Month",()=>{monthly=true;Refresh();});
        if(viewer.Role==DemoRole.Admin && viewer.Can(P.Team) && viewer.Can(P.ReportExport) || viewer.IsSuperAdmin)
            Button(bar,"Export month",()=>{
                if(day.Date is not DateOnly date)return;
                var picker=new SaveFileDialog{FileName=$"Daily progress {date:yyyy-MM}.csv",Filter="CSV|*.csv"};
                if(picker.ShowDialog(window)!=true)return;
                ExportMonth(store,viewer,date,picker.FileName);
                monthly=true;
                Refresh();
            },"Primary");
        person.SelectionChanged+=(_,_)=>Safe(window,Refresh);
        day.SelectedDateChanged+=(_,_)=>Safe(window,Refresh);
        Safe(window,Refresh);
        if(host==null) window.ShowDialog();
    }
}
