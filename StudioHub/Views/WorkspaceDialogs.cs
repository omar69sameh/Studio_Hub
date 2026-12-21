using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

internal static class WorkspaceDialogs
{
    internal static Window DialogWindow(Window owner, string title, double width, double height) =>
        new() { Title = title, Owner = owner, Width = width, Height = height, Background = (System.Windows.Media.Brush)owner.FindResource("Paper"), MinWidth = Math.Min(width, 450),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontSize = 14, FontFamily = owner.FontFamily };

    internal static void WorkspaceForm(Window owner, string title, Func<StackPanel, Action> configure)
    {
        var window = DialogWindow(owner, title, 540, 630);
        var panel = new StackPanel();
        ScrollViewer body = owner is DeveloperWindow ? new PageScrollViewer() : new ScrollViewer();
        body.Content = new Border { Style = (Style)owner.FindResource("Card"), Margin = new Thickness(16,16,16,8), Child = panel };
        body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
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
