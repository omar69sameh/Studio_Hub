using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

internal static partial class ProgressView
{
    private static Brush Paint(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    private static TextBlock Label(string value, double size=13, bool bold=false, string color="#123B39", Thickness margin=default) =>
        new() { Text=value, FontSize=size, FontWeight=bold?FontWeights.Bold:FontWeights.Normal, Foreground=Paint(color),
            VerticalAlignment=VerticalAlignment.Center, TextWrapping=TextWrapping.Wrap, Margin=margin };

    private static Border Sheet(UIElement child, double padding=19) => new()
    {
        Background=Brushes.White, BorderBrush=Paint("#E1E7E4"), BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(24), Padding=new Thickness(padding), Child=child, Margin=new Thickness(0,0,0,14)
    };

    private static Border Badge(string value,string background,string ink,bool glyph=false, int size=31)
    {
        var t=Label(value,glyph?size*.46:12,true,ink);
        t.HorizontalAlignment=HorizontalAlignment.Center;
        if(glyph) t.FontFamily=new FontFamily("Segoe MDL2 Assets");
        return new Border { Background=Paint(background), CornerRadius=new CornerRadius(size*.32),Child=t,
            Width=size, Height=size, VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0) };
    }

    private static Border AttendanceIcon(string path,string bg,string ink)
    {
        var badge=Badge("",bg,ink,false,39);
        badge.Child=new System.Windows.Shapes.Path {
            Width=24,Height=24,Stroke=Paint(ink),StrokeThickness=1.75,
            StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            Data=Geometry.Parse(path)
        };
        return badge;
    }

    private static void ShowHours(StackPanel panel, AttendanceReportDay? row)
    {
        var worked=row?.Worked;
        bool open=row is {Status:"In progress",Arrival:not null};
        if(open && DateTimeOffset.Now >= row!.Arrival) worked=DateTimeOffset.Now-row.Arrival;
        var strip=new UniformGrid { Columns=5 };
        strip.SizeChanged+=(_,_)=>strip.Columns=strip.ActualWidth<580?2:strip.ActualWidth<860?3:5;
        panel.Children.Add(Sheet(strip,10));
        void Metric(string title,string value,string icon,string bg,string ink,string? exact=null)
        {
            var cell=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(8,4,0,4),ToolTip=exact};
            cell.Children.Add(AttendanceIcon(icon,bg,ink));
            var labels=new StackPanel();
            labels.Children.Add(Label(title,12,false,"#526B69"));
            labels.Children.Add(Label(value,19,true));
            cell.Children.Add(labels);
            strip.Children.Add(new Border {Child=cell,BorderBrush=Paint("#E1E7E4"),
                BorderThickness=new Thickness(strip.Children.Count==0?0:1,0,0,0)});
        }
        Metric("Arrival",row?.Arrival is {} a?Time(a):"—","M14 3H20V21H14 M3 12H15 M10 7L15 12L10 17","#D6F4E7","#00735D",row?.Arrival?.ToString("h:mm:ss tt"));
        Metric("Departure",row?.Departure is {} d?Time(d):"—","M10 3H4V21H10 M9 12H21 M16 7L21 12L16 17","#E6EAFA","#526AB0",row?.Departure?.ToString("h:mm:ss tt"));
        string Value(TimeSpan? span)=>span is {} t?Short((int)t.TotalSeconds):"—";
        Metric(open?"Worked so far":"Hours worked",Value(worked),"M12 2A10 10 0 1 1 11.99 2 M12 6V12H17","#D6F4E7","#00735D");
        Metric("Overtime",Value(DemoStore.DailyOvertime(worked)),"M12 6A8 8 0 1 1 11.99 6 M12 14L16 10 M9 2H15 M12 2V6","#EFE6FF","#7455AC");
        Metric("Lateness",Value(row?.Late),"M12 5A8 8 0 1 1 11.99 5 M12 9V13L15 15 M2 6L6 2 M18 2L22 6 M5 22L7 19 M19 22L17 19","#FFE6D4","#AD5227");
        if(row is { Departure:null,Arrival:not null } && !open) Text(panel,$"{row.Status} · Hours pending confirmation.");
    }

    private static void ShowDashboard(StackPanel panel,Window window,DemoStore store,DemoAccount viewer,DemoAccount member,
        WorkDay day,AttendanceReportDay? clock,Func<string,string> title,Action refresh,bool list,Action<bool> setList)
    {
        ShowHours(panel,clock);
        var layout=new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(2.38,GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star),MinWidth=365 });
        layout.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        var chart=new StackPanel();
        var left=Sheet(chart);
        layout.Children.Add(left);
        var right=new StackPanel();
        layout.Children.Add(right);
        void Arrange(bool narrow)
        {
            Grid.SetColumnSpan(left,narrow?2:1);
            Grid.SetColumn(right,narrow?0:1);
            Grid.SetRow(right,narrow?1:0);
            Grid.SetColumnSpan(right,narrow?2:1);
            right.Margin=new Thickness(narrow?0:16,0,0,0);
        }
        Arrange(false);
        layout.SizeChanged+=(_,_)=>Arrange(layout.ActualWidth<1000);
        panel.Children.Add(layout);
        bool compact = (window.ActualHeight>0 ? window.ActualHeight : SystemParameters.WorkArea.Height)<890;
        DrawTimeline(chart,day,clock,title,list,setList,compact);
        ShowEvidence(right,window,store,viewer,member,day,refresh,title,compact);
        var signals=day.Changes.OrderByDescending(c=>c.At).ToArray();
        var details=new StackPanel();
        var expander=new Expander {Header=$"Activity details   ·   {day.Shots.Count} images   ·   {signals.Length} file signals",Content=details};
        panel.Children.Add(expander);
        Text(details,"Applications · Foreground / recent interaction",16);
        foreach(var g in day.Activity.GroupBy(a=>a.State)) Text(details,$"{g.Key}    {Duration(g.Sum(a=>a.Seconds))}");
        foreach(var g in day.Activity.Where(a=>a.App!="—").GroupBy(a=>a.App))
            Text(details,$"{g.Key}     {Duration(g.Sum(a=>a.Seconds))}   /   {Duration(g.Where(a=>a.State.EndsWith("interaction")).Sum(a=>a.Seconds))}");
        var outputs=signals.Count(c=>c.Extension is ".png" or ".jpg" or ".jpeg" or ".exr" or ".tif" or ".tiff" or ".mp4" or ".mov");
        if(outputs>0) Text(details,$"{outputs} image or video signals · {signals.Count(c=>c.RenderOutput)} in final submission folders. Changes do not verify render time.");
        Text(panel,"Overtime after 8 hours · Lateness from 10 AM, Sun–Thu except approved leave. Records are local to this PC.");
    }

    private static void ShowEvidence(StackPanel panel,Window window,DemoStore store,DemoAccount viewer,DemoAccount member,
        WorkDay day,Action refresh,Func<string,string> title,bool compact)
    {
        StackPanel Section()
        {
            var inner=new StackPanel();
            panel.Children.Add(Sheet(inner,16));
            return inner;
        }
        if(day.Shots.Count==0)
        {
            var empty=Section();
            Text(empty,"Daily screenshots",19);
            Text(empty,"No screenshots shared for this day.");
        }
        foreach(var group in day.Shots.GroupBy(s=>s.Project))
        {
            var box=Section();
            var pair=day.Pair(group.Key);
            bool ready=pair.Start!=null && pair.End!=null;
            var heading=new DockPanel();
            var badge=new Border { CornerRadius=new CornerRadius(18),Padding=new Thickness(10,5,10,5),
                Background=Paint(pair.Review!=null?"#CCF4E2":"#FFEAD4"),
                Child=Label(pair.Review!=null?"Reviewed":ready?"To review":"Pending",12,true,pair.Review!=null?"#005B48":"#854416")};
            DockPanel.SetDock(badge,Dock.Right);
            heading.Children.Add(badge);
            heading.Children.Add(Label("Daily screenshots",18,true));
            box.Children.Add(heading);
            Text(box,title(group.Key));
            void Enlarge(ProgressShot s)
            {
                var preview=DialogWindow(window,title(s.Project),840,630);
                var layout=Body(preview);
                layout.Children.Add(new Image {Height=460,Source=DecodeScreenshot(store.ReadProgressImage(viewer,member.PersonId,day.Day,s.Image))});
                Text(layout,s.Note);preview.ShowDialog();
            }
            BitmapSource? Picture(ProgressShot? shot,string label)
            {
                if(shot==null) { Text(box,label+" · Missing",16); return null; }
                var image=DecodeScreenshot(store.ReadProgressImage(viewer,member.PersonId,day.Day,shot.Image));
                var stamp=label+"   "+Time(shot.At);
                var frame=new Grid {Height=compact?139:181,Background=new ImageBrush(image){Stretch=Stretch.UniformToFill}};
                frame.SizeChanged+=(_,_)=>frame.Clip=new RectangleGeometry(new Rect(frame.RenderSize),15,15);
                frame.Children.Add(new Border {Child=Label(stamp,12,true),Background=Brushes.White,Padding=new Thickness(10,5,10,5),
                    VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(18),Margin=new Thickness(10)});
                var zoom=Badge("\uE740","#FFFFFF","#123B39",true,28);
                zoom.HorizontalAlignment=HorizontalAlignment.Right;
                zoom.VerticalAlignment=VerticalAlignment.Top;
                zoom.Margin=new Thickness(10);
                frame.Children.Add(zoom);
                var open=Button(box,stamp,()=>Enlarge(shot),"Quiet");
                open.Padding=new Thickness(0);
                open.Margin=new Thickness(0,3,0,8);
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                open.Content=frame;
                AutomationProperties.SetName(open,stamp);
                if(!string.IsNullOrWhiteSpace(shot.Note)) Text(box,shot.Note);
                return image;
            }
            var first=Picture(pair.Start,"Start");
            var last=Picture(pair.End,"End");
            var actions=new WrapPanel();
            box.Children.Add(actions);
            if(first!=null && last!=null)
                Button(actions,"Compare",()=>CompareImages(window,title(group.Key),first,last));
            if(pair.Review is {} review)
            {
                var name=store.Accounts.FirstOrDefault(a=>a.PersonId==review.Reviewer)?.Name??review.Reviewer;
                Text(box,$"Reviewed by {name} · {review.At.ToLocalTime():dd MMM yyyy} · {Time(review.At)}",15);
            }
            else if(pair.Start!=null && pair.End!=null && store.CanReviewProgress(viewer))
                Button(actions,"Mark reviewed",()=>{
                    store.ReviewProgress(viewer,member.PersonId,day.Day,group.Key,pair.Start.Image,pair.End.Image);
                    refresh();
                },"Primary");
            var older=group.Where(s=>s!=pair.Start && s!=pair.End).ToArray();
            if(older.Length>0)
            {
                var history=new WrapPanel();
                box.Children.Add(new Expander {Header="Earlier screenshots",Content=history});
                foreach(var s in older) Button(history,$"{Time(s.At)} · {(s.End?"End":"Start")}",()=>Enlarge(s),"Quiet");
            }
        }
    }
}
