using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

internal static partial class ProgressView
{
    private sealed record Lane(int Order,string Name,string Icon,string Fill,string Ink,string Tint);

    private static Lane Category(WorkSlice s) => s.State switch
    {
        "Rendering (reported)" => new(4,"Rendering","\uF158","#FFC761","#754204","#FFF1CE"),
        "Meeting (confirmed)" => new(5,"Meeting","\uE716","#F6A7C5","#89294D","#FDE5EF"),
        "Other interaction" => new(6,"Other apps","\uE8A9","#9BCAD1","#245562","#DFF2F4"),
        "Idle" => new(7,"Idle","\uE769","#FF9379","#8D321B","#FFE5DF"),
        "Away" => new(8,"Away","\uE72E","#CCD4DB","#425466","#ECF0F4"),
        "Design interaction" => s.App.ToLowerInvariant() switch
        {
            "3dsmax" or "3ds max" => new(0,"3ds Max","3D","#63D2BB","#075846","#DBF8EE"),
            "d5render" or "d5 render" => new(1,"D5 Render","D5","#B49AF8","#4C328B","#EFE9FF"),
            "photoshop" => new(2,"Photoshop","Ps","#85BAFF","#163D82","#E2EFFF"),
            _ => new(3,s.App,"\uE790","#90D9C7","#16574B","#E2F6ED")
        },
        _ => new(9,s.State,"?","#D6DEDF","#424E55","#F2F5F3")
    };

    private static string Short(int seconds) => seconds switch
    {
        <60 => $"{seconds}s",
        <3600 => $"{seconds/60}m"+(seconds%60==0?"":$" {seconds%60}s"),
        _ => $"{seconds/3600}h"+(seconds%3600<60?"":$" {seconds/60%60}m")
    };

    private static string Interval(WorkSlice item)
    {
        var format=item.At.Second!=0 || item.Seconds%60!=0?"h:mm:ss tt":"h:mm tt";
        var start=item.At.ToLocalTime();
        var end=start.AddSeconds(item.Seconds).ToLocalTime();
        return start.ToString(format,CultureInfo.InvariantCulture)+" – "+end.ToString(format,CultureInfo.InvariantCulture)
            +(start.Date!=end.Date?" (+1 day)":"");
    }

    private static Brush Fill(Lane lane)
    {
        if(lane.Order is not (4 or 7 or 8)) return Paint(lane.Fill);
        var bg=new GeometryDrawing(Paint(lane.Fill),null,new RectangleGeometry(new Rect(0,0,10,10)));
        var stripes=new GeometryDrawing(Paint("#60FFFFFF"),null,Geometry.Parse("M0,0H4L0,4Z M10,0V4L4,10H0Z"));
        return new DrawingBrush(new DrawingGroup {Children={bg,stripes}}) {
            TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,10,10)};
    }

    private static void DrawTimeline(StackPanel panel,WorkDay day,AttendanceReportDay? clock,Func<string,string> title,
        bool list,Action<bool> setList,bool compact)
    {
        var items=day.Activity.Where(a=>a.Seconds>0).OrderBy(a=>a.At).ToArray();
        var head=new DockPanel();
        panel.Children.Add(head);
        var modes=new WrapPanel();
        DockPanel.SetDock(modes,Dock.Right);
        head.Children.Add(modes);
        var headings=new StackPanel();
        head.Children.Add(headings);
        headings.Children.Add(Label("Activity timeline",20,true));
        var hint=Label("",13,false,"#536C6B",new Thickness(0,3,0,9));
        headings.Children.Add(hint);
        var chart=new StackPanel();
        panel.Children.Add(chart);
        var detail=new Border {Padding=new Thickness(13),CornerRadius=new CornerRadius(16),Margin=new Thickness(0,12,0,10)};
        panel.Children.Add(detail);
        panel.Children.Add(Label("App activity is estimated. Gaps are unknown. Rendering is reported by the designer.",12,false,"#536C6B"));
        var selection=items.FirstOrDefault(s=>s.State=="Rendering (reported)")??items.FirstOrDefault();
        var bars=new Dictionary<WorkSlice,Border>();
        void Select(WorkSlice s)
        {
            if(selection!=null && bars.TryGetValue(selection,out var old)) old.BorderThickness=new Thickness(0);
            selection=s;
            var lane=Category(s);
            if(bars.TryGetValue(s,out var current)) current.BorderThickness=new Thickness(2);
            detail.Background=Paint(lane.Tint);
            var info=new StackPanel();
            detail.Child=info;
            info.Children.Add(Label($"{lane.Name}   ·   {Interval(s)}   ·   {Duration(s.Seconds)}",15,true,lane.Ink));
            string description=s.State switch {
                "Rendering (reported)" => "The designer marked this time as rendering.",
                "Meeting (confirmed)" => "The designer joined a scheduled meeting.",
                "Idle" => $"{s.App} was open with no recent input.",
                "Away" => "Workstation locked.",
                "Design interaction" => "Recent interaction in "+s.App+".",
                "Other interaction" => "Activity outside the design app list.",
                _ => s.State
            };
            info.Children.Add(Label(description+(s.Project==null?"":"   ·   "+title(s.Project)),13,false,lane.Ink));
        }
        void Timeline()
        {
            if(items.Length==0) {Text(chart,"No activity samples for this period.");return;}
            var start=items[0].At.ToLocalTime();
            if(clock?.Arrival is {} a && a<start) start=a.ToLocalTime();
            start=new DateTimeOffset(start.Year,start.Month,start.Day,start.Hour,0,0,start.Offset);
            var end=items.Max(s=>s.At.AddSeconds(s.Seconds));
            if(clock?.Departure is {} d && d>end) end=d;
            int hours=Math.Max(1,(int)Math.Ceiling((end-start).TotalHours));
            Grid Row(int height)
            {
                var grid=new Grid {Height=height};
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(132)});
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(75)});
                return grid;
            }
            var axis=Row(32);
            chart.Children.Add(axis);
            var scale=new Canvas();
            Grid.SetColumn(scale,1);
            axis.Children.Add(scale);
            var total=Label("Total",12,true,"#536C6B");
            total.HorizontalAlignment=HorizontalAlignment.Right;
            Grid.SetColumn(total,2);
            axis.Children.Add(total);
            scale.SizeChanged+=(_,_)=>{
                scale.Children.Clear();
                int step=Math.Max(1,(int)Math.Ceiling(hours*50/Math.Max(1,scale.ActualWidth)));
                for(int h=0;h<=hours;h+=step)
                {
                    var t=Label(start.AddHours(h).ToLocalTime().ToString("h tt",CultureInfo.InvariantCulture),11,true,"#536C6B");
                    t.Width=52;t.TextAlignment=TextAlignment.Center;
                    Canvas.SetLeft(t,scale.ActualWidth*h/hours-26);
                    Canvas.SetTop(t,8);
                    scale.Children.Add(t);
                }
            };
            int rowHeight=compact?35:43;
            foreach(var group in items.GroupBy(Category).OrderBy(g=>g.Key.Order).ThenBy(g=>g.Key.Name))
            {
                var lane=group.Key;
                var grid=Row(rowHeight);
                chart.Children.Add(new Border {Child=grid,BorderBrush=Paint("#EEF1EF"),BorderThickness=new Thickness(0,0,0,1)});
                var name=new DockPanel {Margin=new Thickness(0,0,9,0)};
                name.Children.Add(Badge(lane.Icon,lane.Tint,lane.Ink,lane.Icon[0]>=0xE000,27));
                var caption=Label(lane.Name,13,true);
                caption.TextTrimming=TextTrimming.CharacterEllipsis;
                name.Children.Add(caption);
                var samples=group.ToArray();
                var label=Button(grid,lane.Name,()=>{
                    int index=selection==null?-1:Array.IndexOf(samples,selection);
                    Select(samples[(index+1)%samples.Length]);
                },"Quiet");
                label.Content=name;
                label.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                label.Margin=label.Padding=new Thickness(0);
                label.ToolTip=lane.Name+" · Select to cycle through intervals";
                AutomationProperties.SetName(label,lane.Name);
                var sum=Label(Short(group.Sum(s=>s.Seconds)),13,true);
                sum.HorizontalAlignment=HorizontalAlignment.Right;
                sum.ToolTip=Duration(group.Sum(s=>s.Seconds));
                Grid.SetColumn(sum,2);
                grid.Children.Add(sum);
                var track=new Canvas {ClipToBounds=true};
                Grid.SetColumn(track,1);
                grid.Children.Add(track);
                var lines=Paint("#E3EAE6");
                var ticks=Enumerable.Range(0,hours+1).Select(_=>new Border {Width=1,Height=rowHeight,Background=lines}).ToArray();
                foreach(var tick in ticks)track.Children.Add(tick);
                var fill=Fill(lane);
                foreach(var s in samples)
                {
                    var bar=new Border {Height=compact?23:27,CornerRadius=new CornerRadius(7),Background=fill,BorderBrush=Paint(lane.Ink),
                        ToolTip=$"{lane.Name} · {Interval(s)} · {Duration(s.Seconds)}",Cursor=System.Windows.Input.Cursors.Hand};
                    bars[s]=bar;
                    bar.MouseLeftButtonUp+=(_,_)=>Select(s);
                    Canvas.SetTop(bar,(rowHeight-bar.Height)/2);
                    track.Children.Add(bar);
                }
                track.SizeChanged+=(_,_)=>{
                    var width=track.ActualWidth/hours;
                    for(int h=0;h<=hours;h++)Canvas.SetLeft(ticks[h],width*h);
                    foreach(var s in samples)
                    {
                        var bar=bars[s];
                        Canvas.SetLeft(bar,(s.At-start).TotalHours*width);
                        bar.Width=Math.Max(2,s.Seconds*width/3600);
                        if(bar.Width>67)
                        {
                            var t=Label(Short(s.Seconds),12,true,lane.Ink);
                            t.TextAlignment=TextAlignment.Center;
                            bar.Child=t;
                        }
                        else bar.Child=null;
                    }
                };
            }
            if(selection!=null)Select(selection);
        }
        var timeline=new Button {Content="Timeline"};
        var chronological=new Button {Content="List"};
        modes.Children.Add(timeline);
        modes.Children.Add(chronological);
        timeline.Click+=(_,_)=>Safe(Window.GetWindow(panel),()=>Switch(false));
        chronological.Click+=(_,_)=>Safe(Window.GetWindow(panel),()=>Switch(true));
        void Switch(bool showList)
        {
            setList(showList);
            timeline.SetResourceReference(FrameworkElement.StyleProperty,showList?"Quiet":"Primary");
            chronological.SetResourceReference(FrameworkElement.StyleProperty,showList?"Primary":"Quiet");
            hint.Text=showList?"Activity and file changes in time order.":"Select a row or bar to see exact times.";
            detail.Visibility=showList||items.Length==0?Visibility.Collapsed:Visibility.Visible;
            chart.Children.Clear();
            bars.Clear();
            if(!showList) { Timeline();return; }
            var signals=day.Changes.Select(c=>(c.At,Label:$"{Time(c.At)}    {title(c.Project)} · {c.Extension} {(c.RenderOutput?"render output signal":"file change")}"));
            var entries=items.Select(a=>(a.At,Label:$"{Interval(a)}    {Category(a).Name} · {a.State} · {a.App} · {Duration(a.Seconds)}"+(a.Project==null?"":" · "+title(a.Project))));
            foreach(var entry in entries.Concat(signals).OrderBy(x=>x.At)) Text(chart,entry.Label);
            if(chart.Children.Count==0)Text(chart,"No activity samples for this period.");
        }
        Switch(list);
    }
}
