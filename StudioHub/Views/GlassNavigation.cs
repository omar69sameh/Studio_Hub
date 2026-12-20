using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace StudioHub;

public sealed class GlassNavigation : WrapPanel
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(
        nameof(Page), typeof(FrameworkElement), typeof(GlassNavigation));
    public FrameworkElement? Page
    {
        get => (FrameworkElement?)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }
    private ButtonBase? active, pressed;
    private Rect start, end;
    private Point down;
    private double shine = .35;
    private bool dragging;
    private Window? owner;
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(GlassNavigation),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public GlassNavigation()
    {
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this);
            owner.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(Checked), true);
            foreach (var item in Items(this).OfType<RadioButton>())
                item.SetResourceReference(StyleProperty, "GlassItem");
            Sync();
        };
        Unloaded += (_, _) => owner?.RemoveHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(Checked));
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(AfterClick), true);
    }

    private static IEnumerable<ButtonBase> Items(Panel panel)
    {
        foreach (UIElement child in panel.Children)
            if (child is ButtonBase b) yield return b;
            else if (child is Panel group)
                foreach (var item in Items(group)) yield return item;
    }

    private Rect Bounds(ButtonBase b) => new(b.TranslatePoint(new Point(), this), b.RenderSize);
    private void Sync()
    {
        if (Items(this).OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true && b.IsVisible) is {} selected)
            Move(selected, false);
    }
    protected override Size ArrangeOverride(Size size)
    {
        var result = base.ArrangeOverride(size);
        if (IsLoaded && !IsMouseCaptured && active != null && active.IsVisible && Bounds(active) != end)
            Move(active, false);
        return result;
    }
    private void Checked(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not RadioButton b) return;
        var target = Items(this).FirstOrDefault(x => x == b);
        if (target == null && b.GroupName == "Views")
        {
            var parent = b.Name switch {
                "IntakeNav" or "UnassignedNav" or "CreativeNav" => "ProjectsNav",
                "LeaveRequestsNav" => "TeamNav", "MeetingsNav" => "MyDayNav", _ => "" };
            target = Items(this).FirstOrDefault(x => x.Name == parent && parent.Length > 0);
            if (target == null) { active = null; InvalidateVisual(); return; }
        }
        if (target != null && target.IsVisible) Move(target, true);
    }

    private static DoubleAnimation Tween(double from, double to, int ms, double x, double y, double z, double w)
        => new(from,to,TimeSpan.FromMilliseconds(ms)) {
            EasingFunction = new Curve(x,y,z,w), FillBehavior = FillBehavior.Stop };
    private sealed class Curve(double x,double y,double z,double w) : IEasingFunction
    {
        private readonly KeySpline spline = new(x,y,z,w);
        public double Ease(double t) => spline.GetSplineProgress(t);
    }

    private void Move(ButtonBase b, bool animate)
    {
        var previous = active;
        start = Lens();
        var direction = Math.Sign(Bounds(b).Left-end.Left);
        active = b;
        end = Bounds(b);
        animate &= previous != null && SystemParameters.ClientAreaAnimation;
        BeginAnimation(ProgressProperty, animate ? Tween(0,1,940,.33,0,.16,1) : null);
        InvalidateVisual();
        if (!animate || Page == null || previous == b || b is Button) return;
        var slide = new TranslateTransform();
        Page.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty,Tween(direction*22,0,680,0,0,.58,1));
        Page.BeginAnimation(OpacityProperty,Tween(.15,1,680,0,0,.58,1));
    }

    private Rect Lens()
    {
        double t = (double)GetValue(ProgressProperty);
        if (t>=1) return end;
        double stretch = Math.Min(54,Math.Abs(end.X-start.X)*.3);
        Rect middle = new((start.X+end.X-stretch)/2,(start.Y+end.Y)/2,
            (start.Width+end.Width)/2+stretch,end.Height);
        Rect bounce = new(end.X+3*Math.Sign(end.X-start.X),end.Y,Math.Max(1,end.Width-2),end.Height);
        static Rect Mix(Rect a, Rect b,double f) => new(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f,
            a.Width+(b.Width-a.Width)*f,a.Height+(b.Height-a.Height)*f);
        return t<.38 ? Mix(start,middle,t/.38) : t<.69 ? Mix(middle,bounce,(t-.38)/.31) : Mix(bounce,end,(t-.69)/.31);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        down = e.GetPosition(this);
        pressed = Items(this).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && Bounds(b).Contains(down));
        if (active == null || !Lens().Contains(down) || !CaptureMouse()) return;
        start = end = Lens();
        BeginAnimation(ProgressProperty,null);
        dragging = false;
        e.Handled = true;
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            Vector delta = p-down;
            if (delta.Length >= 4) dragging = true;
            if (dragging) end = new Rect(Math.Clamp(start.X+delta.X,0,Math.Max(0,ActualWidth-start.Width)),
                Math.Clamp(start.Y+delta.Y,0,Math.Max(0,ActualHeight-start.Height)),start.Width,start.Height);
        }
        shine = Math.Clamp((p.X-Lens().X)/Math.Max(1,Lens().Width),0,1);
        InvalidateVisual();
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var center = new Point(end.X+end.Width/2,end.Y+end.Height/2);
        var target = dragging ? Items(this).Where(b=>b.IsVisible && b.IsEnabled)
            .MinBy(b=>{var r=Bounds(b);return (center-new Point(r.X+r.Width/2,r.Y+r.Height/2)).LengthSquared;}) : pressed;
        dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;
        if (target == null) { Sync(); return; }
        target.Focus();
        if (target is RadioButton radio)
        {
            if (radio.IsChecked == true) Move(target,true);
            else radio.IsChecked = true;
        }
        else Move(target,true);
        target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,target));
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (dragging && !IsMouseCaptured) { dragging=false; Sync(); }
    }
    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured && e.ChangedButton==MouseButton.Left && pressed is Button b && b.IsMouseOver)
            Move(b,true);
    }
    private void AfterClick(object sender,RoutedEventArgs e)
    {
        if (active is Button && e.OriginalSource is Button && Items(this).OfType<RadioButton>().FirstOrDefault(b=>b.IsChecked==true && b.IsVisible) is {} selected)
            Move(selected,true);
    }

    private static Brush Glass(string stops)
    {
        var colors = stops.Split(' ');
        var brush = new LinearGradientBrush { StartPoint=new Point(.45,0),EndPoint=new Point(.55,1) };
        for(int i=0;i<colors.Length;i++)
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#"+colors[i]),(double)i/(colors.Length-1)));
        brush.Freeze();
        return brush;
    }
    private static readonly Brush Rail = Glass("FFFFFF CFFFFFFF 92FFFFFF BFFFFFFF 99999999 FFFFFF");
    private static readonly Brush Reflection = Glass("00FFFFFF 20FFFFFF 26777777 00FFFFFF");
    private static readonly Brush Crystal = Glass("FFFFFF EEFDFDFD 99DDDDDD 77F1F1F1 BBFFFFFF BDBDBD FFFFFF");
    private static readonly Brush Shade = Glass("02000000 30000000");
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        void Pill(Rect rect, Brush fill)
        {
            var shadow = rect;
            shadow.Offset(0,3);
            dc.DrawRoundedRectangle(Shade,null,shadow,25,25);
            dc.DrawRoundedRectangle(fill,new Pen(Brushes.White,1),rect,25,25);
        }
        var rail = new Rect(-6,-6,ActualWidth+12,ActualHeight+12);
        dc.PushClip(new RectangleGeometry(rail,25,25));
        dc.DrawEllipse(Reflection,null,new Point(ActualWidth*.32,-4),ActualWidth*.39,ActualHeight*.94);
        dc.DrawEllipse(Reflection,null,new Point(ActualWidth*.66,ActualHeight),ActualWidth*.33,ActualHeight*.86);
        dc.Pop();
        Pill(rail,Rail);
        if (active == null || !active.IsVisible) return;
        var r=Lens();
        if (r.Width<10 || r.Height<10) return;
        if(dragging) r.Inflate(r.Width*.0225,r.Height*.055);
        Pill(r,Crystal);
        r.Inflate(-2,-2);
        dc.DrawRoundedRectangle(new RadialGradientBrush(Colors.White,Color.FromArgb(0,255,255,255)){
            Center=new Point(shine,.09), GradientOrigin=new Point(shine,.09),RadiusX=.44,RadiusY=.74
        },new Pen(Brushes.White,1),r,23,23);
    }
}

