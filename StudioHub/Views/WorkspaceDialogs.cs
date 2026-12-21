using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

internal static class WorkspaceDialogs
{
    private static ScrollViewer DialogScroll(Window owner)
    {
        ScrollViewer scroll = owner is DeveloperWindow ? new PageScrollViewer() : new ScrollViewer();
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        return scroll;
    }

    internal static StackPanel Body(Window window)
    {
        var body = new StackPanel { Margin=new Thickness(22) };
        window.Background = (Brush)window.FindResource("Paper");
        var scroll = DialogScroll(window.Owner);
        scroll.Content = body;
        window.Content = scroll;
        return body;
    }

    internal static void Text(Panel panel,string value,double size=14) =>
        panel.Children.Add(new TextBlock {Text=value, FontSize=size,FontWeight=size>=15?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,9),Foreground=(Brush)Application.Current.FindResource("Ink")});

    internal static BitmapSource DecodeScreenshot(byte[] bytes)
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
    internal static byte[] EncodeScreenshot(BitmapSource source)
    {
        var scale=Math.Min(1,1600d/Math.Max(source.PixelWidth,source.PixelHeight));
        var jpeg=new JpegBitmapEncoder {QualityLevel=86};
        jpeg.Frames.Add(BitmapFrame.Create(scale<1?new TransformedBitmap(source,new ScaleTransform(scale,scale)):source));
        using var output=new MemoryStream();
        jpeg.Save(output);
        return output.ToArray();
    }

    internal static void ConnectProfile(Window owner, FrameworkElement panel, Button trigger, Action refresh)
    {
        owner.PreviewMouseDown += (_, _) =>
        {
            if (panel.IsVisible && !panel.IsMouseOver && !trigger.IsMouseOver)
                panel.Visibility = Visibility.Collapsed;
        };
        owner.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape || !panel.IsVisible) return;
            panel.Visibility = Visibility.Collapsed;
            trigger.Focus();
            e.Handled = true;
        };
        trigger.Click += (_, _) =>
        {
            if (panel.IsVisible)
            {
                panel.Visibility = Visibility.Collapsed;
                return;
            }
            refresh();
            panel.Visibility = Visibility.Visible;
            panel.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
        };
    }

    internal static Window DialogWindow(Window owner, string title, double width, double height) =>
        new() { Title = title, Owner = owner, Width = width, Height = height, Background = (System.Windows.Media.Brush)owner.FindResource("Paper"), MinWidth = Math.Min(width, 450),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontSize = 14, FontFamily = owner.FontFamily };

    internal static void WorkspaceForm(Window owner, string title, Func<StackPanel, Action> configure)
    {
        var window = DialogWindow(owner, title, 540, 630);
        var panel = new StackPanel();
        var body = DialogScroll(owner);
        body.Content = new Border { Style = (Style)owner.FindResource("Card"), Margin = new Thickness(16,16,16,8), Child = panel };
        panel.Children.Add(new TextBlock { Text = title, Style = (Style)owner.FindResource("SectionTitle") });
        var save = configure(panel);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var footer = new DockPanel { Margin = new Thickness(20, 4, 20, 10) };
        var button = WorkspaceButton("Save");
        button.Style = (Style)owner.FindResource("Primary");
        DockPanel.SetDock(button, Dock.Right);
        footer.Children.Add(button);
        footer.Children.Add(feedback);
        var layout = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        window.Content = layout;
        layout.Children.Add(body);
        button.Click += (_, _) =>
        {
            try { save(); window.DialogResult = true; }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            { feedback.Text = error.Message; }
        };
        window.ShowDialog();
    }

    internal static Button WorkspaceButton(string label) =>
        new() { Content = label, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left };

    internal static T FormField<T>(Panel panel, string label, T field) where T : Control
    {
        panel.Children.Add(new Label { Content = label, Target = field, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(field);
        return field;
    }

    internal static ComboBox FormSelect<T>(Panel panel, string label, IEnumerable<T> choices) =>
        FormField(panel, label, new ComboBox { ItemsSource = choices.ToArray(), SelectedIndex = 0 });
    internal static CalendarDatePicker FormDate(Panel panel, string label, DateOnly? day = null) =>
        FormField(panel, label, new CalendarDatePicker { Date = day });
    internal static DateOnly RequiredDate(CalendarDatePicker picker) => picker.Date ?? throw new ArgumentException("Choose a date.");
    internal static TextBox FormText(Panel panel, string label, string value = "", double height = 0) =>
        FormField(panel, label, new TextBox { Text = value, Height = height > 0 ? height : double.NaN,
            AcceptsReturn = height > 0, TextWrapping = height > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap });

    internal static PasswordBox PasswordField(Panel panel, string label) =>
        FormField(panel, label, new PasswordBox { MaxLength = 128, Padding = new Thickness(10, 8, 10, 8) });

    internal static void ChangePasswordForm(Window owner, DemoStore store, DemoAccount account, Action? onSaved = null) =>
        WorkspaceForm(owner, "Change password", panel =>
        {
            var current = PasswordField(panel, "Current password");
            var replacement = PasswordField(panel, account.IsSuperAdmin ? "New password (at least 12 characters)" : "New password");
            var confirmation = PasswordField(panel, "Repeat new password");
            return () =>
            {
                if (replacement.Password != confirmation.Password)
                    throw new ArgumentException("The new passwords must match.");
                store.ChangePassword(account, current.Password, replacement.Password);
                onSaved?.Invoke();
            };
        });
}
