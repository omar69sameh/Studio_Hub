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
        ProgressButton.Visibility = Visibility.Visible;
        ProgressButton.Content = account.Role == DemoRole.Designer ? "Progress off" : "Daily progress";
        Closed += (_,_) => progress?.Dispose();
        if (account.Role == DemoRole.Designer && store.ClockRecord(account, DateTime.Now) is { DepartureAt: null } clock &&
            store.CanTrack(account, clock.Date))
        {
            StartProgress(clock.Date);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsVisible) ProgressView.Safe(this,()=>OpenProgressPanel());
            }));
        }
    }

    private void StartProgress(DateOnly date)
    {
        if (progress?.Running == true) return;
        progress = new ProgressSession(store, account, date, label => ProgressButton.Content = label);
    }

    private void ProgressClick(object sender, RoutedEventArgs e) => ProgressView.Safe(this,()=>OpenProgressPanel());

    private void OpenProgressPanel(bool departure = false)
    {
        if (account.Role != DemoRole.Designer || store.ClockRecord(account, DateTime.Now) is not { DepartureAt: null } clock ||
            !store.CanTrack(account,clock.Date))
        {
            ProgressView.Show(this, store, account);
            return;
        }
        var window = DialogWindow(this, "Daily progress", 740, 735);
        var body = ProgressView.Body(window);
        var policy = store.LocalPolicy()!;
        var log = progress?.Running == true ? progress.Log : store.ReadProgress(account, account.PersonId, clock.Date);
        bool end = departure || log.Shots.Any(s => !s.End);
        ProgressView.Text(body, departure ? "Wrap up your day" : "Your daily progress", 28);
        ProgressView.Text(body, $"Studio PC · {Environment.MachineName} · {policy.Days} days of local history",16);
        ProgressView.Text(body, departure ? "Tracking has stopped. Sharing an end image is optional." :
            progress?.Running == true ? "Tracking is on for this shift. Departure stops tracking." : "Tracking is paused.", 16);
        ProgressView.Text(body, $"While on, Briefcase estimates interaction every 15 seconds, even minimized. It groups apps outside the design list as Other. Idle starts after {policy.IdleMinutes} minutes. File types and change times come from assigned desktop folders. No typing, window titles or automatic screenshots. You, your leader and authorized managers{(policy.DeveloperView ? " and the developer" : "")} can view these records.");
        var tools = new WrapPanel();
        body.Children.Add(tools);
        if (!departure)
            ProgressView.Button(tools, progress?.Running == true ? "Pause tracking" : "Resume tracking", () => {
                if (progress?.Running == true) progress.Stop();
                else StartProgress(clock.Date);
                window.Close();
            }, "Primary");
        if (store.ProgressPeople(account).Length > 1) ProgressView.Button(tools,"Team progress",()=>ProgressView.Show(window,store,account));
        ProgressView.Button(tools,"My day & month",()=>ProgressView.Show(window,store,account));
        var projects = store.Projects.Where(p => p.IsDesignAvailableTo(account.Name) && (p.DeliveredOn == null || log.Shots.Any(s => s.Project == p.Id))).ToArray();
        var project = new ComboBox { ItemsSource = projects, DisplayMemberPath="Title", SelectedIndex=projects.Length > 0 ? 0 : -1 };
        FormField(body,"Project",project);
        var start = new Image { Height=148, Stretch=Stretch.Uniform };
        var preview = new Image { Height=148, Stretch=Stretch.Uniform };
        var frames = new System.Windows.Controls.Primitives.UniformGrid { Columns=2, Margin=new Thickness(0,8,0,8) };
        foreach (var (label,img) in new[]{("Starting point",start),("Preview before sharing",preview)})
        {
            var side = new StackPanel();
            ProgressView.Text(side,label,15);
            side.Children.Add(img);
            frames.Children.Add(side);
        }
        void Refresh()
        {
            start.Source = null;
            preview.Source = null;
            if (project.SelectedItem is Project p && log.Shots.LastOrDefault(s=>s.Project==p.Id && !s.End) is { } shot)
                start.Source = ProgressView.Decode(store.ReadProgressImage(account, account.PersonId, clock.Date, shot.Image));
        }
        project.SelectionChanged += (_,_)=>ProgressView.Safe(window,Refresh);
        ProgressView.Safe(window,Refresh);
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
                foreach (var p in projects)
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
            ProgressView.Text(body,"Use a timer while rendering or confirm an ongoing scheduled meeting. These intervals replace interaction estimates.");
        }
        body.Children.Add(frames);
        var actions = new WrapPanel();
        body.Children.Add(actions);
        ProgressView.Button(actions,"Upload image",()=> {
            var pick = new OpenFileDialog {Filter="Images|*.png;*.jpg;*.jpeg;*.bmp"};
            if (pick.ShowDialog(window)!=true) return;
            if (new FileInfo(pick.FileName).Length > 25000000) throw new ArgumentException("Choose an image under 25 MB.");
            preview.Source = ProgressView.Decode(File.ReadAllBytes(pick.FileName));
        });
        ProgressView.Button(actions,"Paste screenshot",()=> {
            if (!Clipboard.ContainsImage()) throw new ArgumentException("Use Windows + Shift + S to capture the design first.");
            preview.Source = Clipboard.GetImage();
        });
        ProgressView.Text(body,"Use Windows + Shift + S to select only your artwork. Check the preview before sharing.");
        var note = FormText(body,"Progress or blockers (optional)","");
        note.MaxLength = 500;
        var save = new WrapPanel{Margin=new Thickness(0,14,0,0)};
        body.Children.Add(save);
        void Share(bool finish)
        {
            if (project.SelectedItem is not Project p || preview.Source is not BitmapSource picture)
                throw new ArgumentException("Select a project and an image to share.");
            if (!store.CanTrack(account,clock.Date)) throw new ArgumentException("The shift has ended.");
            var bytes = ProgressView.Encode(picture);
            var shot = new ProgressShot(DateTimeOffset.Now,p.Id,finish,note.Text.Trim(),Guid.NewGuid());
            log.Shots.Add(shot);
            try { store.SaveProgress(account,log,bytes); }
            catch { log.Shots.Remove(shot); throw; }
            window.Close();
        }
        if (!departure) ProgressView.Button(save,"Share start",()=>Share(false),end?"Mint":"Primary");
        ProgressView.Button(save,"Share end",()=>Share(true),end?"Primary":"Mint");
        ProgressView.Button(save,departure?"Continue to departure":"Close",window.Close,"Quiet");
        ProgressView.Safe(this,()=>window.ShowDialog());
    }
}

internal static class ProgressView
{
    internal static void Safe(Window parent, Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(parent,ex.Message,"Daily progress",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }

    internal static StackPanel Body(Window window)
    {
        var body = new StackPanel { Margin=new Thickness(22) };
        window.Background = (Brush)window.FindResource("Paper");
        ScrollViewer scroll = window.Owner is DeveloperWindow ? new PageScrollViewer() : new ScrollViewer();
        scroll.Content = body;
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        window.Content = scroll;
        return body;
    }

    internal static void Text(Panel panel,string value,double size=14) =>
        panel.Children.Add(new TextBlock {Text=value, FontSize=size,FontWeight=size>=15?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,9),Foreground=(Brush)Application.Current.FindResource("Ink")});

    internal static Button Button(Panel panel,string label,Action run,string style="Mint")
    {
        var button = new Button {Content=label,Margin=new Thickness(0,4,8,4)};
        button.SetResourceReference(FrameworkElement.StyleProperty,style);
        button.Click+=(_,_)=>Safe(Window.GetWindow(panel),run);
        panel.Children.Add(button);
        return button;
    }

    internal static BitmapSource Decode(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes);
        var bmp=new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption=BitmapCacheOption.OnLoad;
        var frame=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
        if (frame.PixelWidth < 1 || frame.PixelHeight < 1 || (long)frame.PixelWidth * frame.PixelHeight > 65000000)
            throw new ArgumentException("Choose a smaller screenshot.");
        if (frame.PixelWidth >= frame.PixelHeight) bmp.DecodePixelWidth=Math.Min(1600,frame.PixelWidth);
        else bmp.DecodePixelHeight=Math.Min(1600,frame.PixelHeight);
        stream.Position=0;
        bmp.StreamSource=stream;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
    internal static byte[] Encode(BitmapSource source)
    {
        var scale=Math.Min(1,1600d/Math.Max(source.PixelWidth,source.PixelHeight));
        var jpeg=new JpegBitmapEncoder {QualityLevel=86};
        jpeg.Frames.Add(BitmapFrame.Create(scale<1?new TransformedBitmap(source,new ScaleTransform(scale,scale)):source));
        using var output=new MemoryStream();
        jpeg.Save(output);
        return output.ToArray();
    }
    private static string Duration(int seconds) => $"{seconds/3600}h {seconds%3600/60:00}m {seconds%60:00}s";
    private static string Time(DateTimeOffset stamp) => stamp.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture);
    internal static void Show(Window owner, DemoStore store, DemoAccount viewer, bool monthly=false)
    {
        var people = store.ProgressPeople(viewer);
        if (people.Length==0 && !store.CanViewProgress(viewer)) return;
        var window=DialogWindow(owner,"Daily progress",950,755);
        var body=Body(window);
        Text(body,"Daily progress",29);
        if (people.Length == 0)
        {
            Text(body,"No designer accounts are available in this workspace.");
            window.ShowDialog();
            return;
        }
        if (viewer.Role == DemoRole.Admin && store.LocalPolicy() == null)
            Text(body,"Tracking is off on this device. Records from other PCs are not synced.");
        Text(body,"This PC only · Interaction estimates and shared evidence. Gaps are unknown. Timers are reported by the designer.");
        var bar=new WrapPanel();
        body.Children.Add(bar);
        var person=new ComboBox {ItemsSource=people,DisplayMemberPath="Name",SelectedIndex=0,Width=180,Margin=new Thickness(0,4,10,4)};
        var day=new CalendarDatePicker {Date=DateOnly.FromDateTime(DateTime.Today),Width=175,Margin=new Thickness(0,4,10,4)};
        bar.Children.Add(person);
        bar.Children.Add(day);
        var content=new StackPanel {Margin=new Thickness(0,14,0,0)};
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
        IEnumerable<WorkDay> Read(DemoAccount member,DateOnly date)
        {
            if (!monthly) {yield return store.ReadProgress(viewer,member.PersonId,date);yield break;}
            for(int i=1;i<=DateTime.DaysInMonth(date.Year,date.Month);i++)
                yield return store.ReadProgress(viewer,member.PersonId,new(date.Year,date.Month,i));
        }
        IEnumerable<(WorkDay Record,AttendanceRecord? Attendance)> Days(DemoAccount member,DateOnly date) =>
            Read(member,date).Select(x=>(x,store.Attendance.FirstOrDefault(a=>a.PersonId==member.PersonId && a.Date==x.Day)));
        void Refresh()
        {
            content.Children.Clear();
            if (person.SelectedItem is not DemoAccount member || day.Date is not DateOnly date) return;
            var days=Days(member,date).ToArray();
            var activity=days.SelectMany(d=>d.Record.Activity).ToArray();
            var shots=days.SelectMany(d=>d.Record.Shots).ToArray();
            var changes=days.SelectMany(d=>d.Record.Changes).ToArray();
            if (people.Length>1)
            {
                var team=Card("Designers · "+date.ToString(monthly?"MMMM yyyy":"d MMM yyyy",CultureInfo.InvariantCulture));
                foreach(var p in people)
                {
                    var entries=Read(p,date).ToArray();
                    var recent=entries.SelectMany(d=>d.Activity).LastOrDefault();
                    var latest=recent==null?"No samples":monthly?Duration(entries.Sum(d=>d.Activity.Sum(a=>a.Seconds)))+" sampled":
                        $"Last sample · {Time(recent.At.AddSeconds(recent.Seconds))} · {recent.State}";
                    Button(team,$"{p.Name}   ·   {latest}   ·   {entries.Sum(d=>d.Shots.Count)} images",()=>person.SelectedItem=p,p==member?"Primary":"Mint");
                }
            }
            var summary=Card(member.Name+"  ·  "+(monthly?"Month":"Day"),"LinkMint");
            var measured=days.Where(d=>d.Attendance is { ArrivalAt:not null,DepartureAt:not null })
                .Sum(d=>(d.Attendance!.DepartureAt!.Value-d.Attendance.ArrivalAt!.Value).TotalSeconds);
            var clock=days[0].Attendance;
            Text(summary,monthly?$"{days.Count(d=>d.Attendance?.ArrivalAt!=null)} days present · {Duration((int)measured)} closed shifts · {days.Count(d=>d.Record.Shots.Any(s=>s.End))} days with end images":
                $"Arrival  {clock?.ArrivalLabel??"—"}    Departure  {clock?.DepartureLabel??"—"}    ·    {shots.Length} images    ·    {changes.Length} file signals");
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
            if(monthly)
            {
                var outcomes=store.ProgressOutcomes(viewer,member,date);
                Text(summary,$"{outcomes.Delivered} assigned projects delivered  ·  {outcomes.Checkpoints} checkpoint submissions" +
                    (outcomes.Reviewed is > 0 ? $"  ·  {outcomes.Positive}/{outcomes.Reviewed} positive reviews" : ""),15);
                var list=Card("Daily breakdown");
                foreach(var d in days.Where(d=>d.Attendance!=null||d.Record.Activity.Count+d.Record.Shots.Count>0))
                    Button(list,$"{d.Record.Day:dd MMM}   ·   {Duration(d.Record.Activity.Sum(a=>a.Seconds))} sampled   ·   {d.Record.Shots.Count} images   ·   {d.Record.Changes.Count} file signals",()=>{
                        monthly=false;day.Date=d.Record.Day;Refresh();
                    });
                return;
            }
            if(shots.Length==0) Text(Card("Shared work"),"No screenshots shared for this day.");
            foreach(var g in shots.GroupBy(s=>s.Project))
            {
                var box=Card(Title(g.Key));
                var pair=new System.Windows.Controls.Primitives.UniformGrid {Columns=2};
                box.Children.Add(pair);
                BitmapSource? first=null,last=null;
                foreach(var end in new[]{false,true})
                {
                    var side=new StackPanel {Margin=new Thickness(5)};
                    pair.Children.Add(side);
                    var shot=g.LastOrDefault(s=>s.End==end);
                    Text(side,(end?"End":"Start")+" · "+(shot==null?"Missing":Time(shot.At)),16);
                    if(shot==null)continue;
                    var image=Decode(store.ReadProgressImage(viewer,member.PersonId,date,shot.Image));
                    if(end)last=image;else first=image;
                    side.Children.Add(new Image {Source=image,Height=184});
                    Text(side,shot.Note);
                }
                if(first!=null && last!=null)
                    Button(box,"Compare images",()=>{
                        var compare=DialogWindow(window,Title(g.Key),920,670);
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
                    });
                foreach(var s in g)
                    Button(box,$"{Time(s.At)} · {(s.End?"End":"Start")}",()=>{
                        var preview=DialogWindow(window,Title(s.Project),840,630);
                        var layout=Body(preview);
                        layout.Children.Add(new Image {Height=460,Source=Decode(store.ReadProgressImage(viewer,member.PersonId,date,s.Image))});
                        Text(layout,s.Note);preview.ShowDialog();
                    },"Quiet");
            }
            var outputChanges=changes.Count(c=>c.Extension is ".png" or ".jpg" or ".jpeg" or ".exr" or ".tif" or ".tiff" or ".mp4" or ".mov");
            if (outputChanges>0) Text(Card("Image & video output","LinkPeach"), $"{outputChanges} file change signals. These can include exports, edits and autosaves. They do not verify render time.");
            var timeline=Card("Timeline");
            var signals=changes.Select(c=>(c.At,Label:$"{Title(c.Project)} · {c.Extension} {(c.RenderOutput ? "render output signal" : "file change")}"));
            foreach(var item in activity.Select(a=>(a.At,Label:$"{a.State} · {(a.Project==null?a.App:Title(a.Project))} · {Duration(a.Seconds)}"))
                .Concat(signals).OrderByDescending(a=>a.At))
                Text(timeline,$"{Time(item.At)}     {item.Label}");
        }
        Button(bar,"Day",()=>{monthly=false;Refresh();});
        Button(bar,"Month",()=>{monthly=true;Refresh();});
        if(viewer.Role==DemoRole.Admin && viewer.Can(P.Team) && viewer.Can(P.ReportExport) || viewer.IsSuperAdmin)
            Button(bar,"Export month",()=>{
                if(day.Date is not DateOnly date)return;
                var picker=new SaveFileDialog{FileName=$"Daily progress {date:yyyy-MM}.csv",Filter="CSV|*.csv"};
                if(picker.ShowDialog(window)!=true)return;
                using var output=new StreamWriter(picker.FileName,false,new System.Text.UTF8Encoding(true));
                output.WriteLine("Designer,Date,Arrival,Departure,Design interaction seconds,Other interaction seconds,Idle seconds,Away seconds,Reported rendering seconds,Confirmed meeting seconds,Unclassified seconds,Start images,End images,File signals,Render output signals");
                foreach(var p in people)
                {
                    monthly=true;
                    foreach(var (record,clock) in Days(p,date))
                    {
                        if(clock==null && record.Activity.Count+record.Shots.Count+record.Changes.Count==0)continue;
                        var counts=new[]{"Design interaction","Other interaction","Idle","Away","Rendering (reported)","Meeting (confirmed)","Unclassified"}
                            .Select(state=>record.Activity.Where(a=>a.State==state).Sum(a=>a.Seconds));
                        var name=p.Name.Replace('"',' ').Replace('\n',' ').Replace('\r',' ').Trim();
                        if(name.Length>0 && "=+-@".Contains(name[0]))name="'"+name;
                        output.WriteLine($"\"{name}\",{record.Day:yyyy-MM-dd},{clock?.ArrivalLabel},{clock?.DepartureLabel},{string.Join(",",counts)},{record.Shots.Count(s=>!s.End)},{record.Shots.Count(s=>s.End)},{record.Changes.Count},{record.Changes.Count(change=>change.RenderOutput)}");
                    }
                }
                Refresh();
            },"Primary");
        person.SelectionChanged+=(_,_)=>Safe(window,Refresh);
        day.SelectedDateChanged+=(_,_)=>Safe(window,Refresh);
        Safe(window,Refresh);
        window.ShowDialog();
    }
}
