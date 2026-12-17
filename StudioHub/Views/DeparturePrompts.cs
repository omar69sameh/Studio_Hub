using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace StudioHub;

internal sealed class DeparturePrompts
{
    private readonly Window owner;
    private readonly DemoStore store;
    private readonly DemoAccount account;
    private readonly Action changed;
    private readonly Button missing = new() { Visibility = Visibility.Collapsed };
    private readonly Button review = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock pending = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    private DateOnly? prompted;
    private bool showing;
    private int announced;

    internal DeparturePrompts(Window owner, StackPanel host, DemoStore store, DemoAccount account, Action changed)
    {
        this.owner = owner;
        this.store = store;
        this.account = account;
        this.changed = changed;
        host.Children.Add(missing);
        host.Children.Add(review);
        host.Children.Add(pending);
        review.Style = (Style)owner.FindResource("Primary");
        pending.Style = (Style)owner.FindResource("MutedText");
        missing.Click += (_, _) => Show(false);
        review.Click += (_, _) => Show(true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) => Refresh();
        owner.ContentRendered += (_, _) => { timer.Start(); Refresh(); };
        owner.Activated += (_, _) => { if (owner.IsLoaded) owner.Dispatcher.InvokeAsync(Refresh, DispatcherPriority.Background); };
        owner.Closed += (_, _) => timer.Stop();
    }

    private AttendanceRecord[] Own() => account.IsSuperAdmin || account.Can(P.Attendance)
        ? store.Attendance.Where(r => r.PersonId == account.PersonId && r.Missing(DateTime.Now)).OrderBy(r => r.Date).ToArray()
        : [];

    private void Refresh()
    {
        if (showing || !owner.IsVisible) return;
        var own = Own();
        int requests = own.Count(r => r.ProposedExit != null);
        int count = own.Length - requests;
        missing.Content = $"Fix departure ({count})";
        missing.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        pending.Text = $"Awaiting approval ({requests})";
        pending.Visibility = requests > 0 ? Visibility.Visible : Visibility.Collapsed;
        int reviews = store.PendingReviews(account).Length;
        review.Content = $"Review departures ({reviews})";
        review.Visibility = reviews > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (reviews > announced && account.Can(P.Notifications) && store.Settings.Sound)
            System.Media.SystemSounds.Asterisk.Play();
        announced = reviews;
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (count > 0 && prompted != today && owner.IsActive && owner.IsEnabled) Show(false);
    }

    internal void Review() => Show(true);

    private void Show(bool approve)
    {
        var entries = approve ? store.PendingReviews(account) : Own().Where(r => r.ProposedExit == null).ToArray();
        if (entries.Length == 0 || showing) return;
        showing = true;
        if (!approve) prompted = DateOnly.FromDateTime(DateTime.Now);
        try
        {
            var panel = new StackPanel { Margin = new Thickness(24) };
            var dialog = new Window
            {
                Title = approve ? "Review departure" : "Missing departure",
                Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 410, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                FontFamily = owner.FontFamily, FontSize = 14, Content = panel
            };
            panel.Children.Add(new TextBlock { Text = approve ? "Review departure" : "What time did you leave?",
                Style = (Style)owner.FindResource("SectionTitle") });
            string Label(AttendanceRecord row) => (approve ? row.PersonName + " · " : "") +
                row.Date.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture);
            var choices = new ComboBox { ItemsSource = entries.Select(Label).ToArray(), SelectedIndex = 0,
                Visibility = entries.Length > 1 ? Visibility.Visible : Visibility.Collapsed };
            panel.Children.Add(choices);
            if (entries.Length == 1) panel.Children.Add(new TextBlock { Text = Label(entries[0]), TextWrapping = TextWrapping.Wrap });
            var detail = new TextBlock { Style = (Style)owner.FindResource("MutedText"), Margin = new Thickness(0,6,0,12) };
            panel.Children.Add(detail);
            var time = new TextBox();
            panel.Children.Add(new Label { Target = time, Content = approve ? "Departure · edit if needed" : "Departure time" });
            panel.Children.Add(time);
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,14) };
            panel.Children.Add(hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var submit = new Button { Content = approve ? "Approve" : "Submit", IsDefault = true,
                Style = (Style)owner.FindResource("Primary") };
            actions.Children.Add(new Button { Content = approve ? "Close" : "Later", IsCancel = true, Margin = new Thickness(0,0,8,0) });
            actions.Children.Add(submit);
            panel.Children.Add(actions);
            time.TextChanged += (_, _) =>
            {
                var entry = entries[choices.SelectedIndex];
                if (TimeOnly.TryParse(time.Text, CultureInfo.InvariantCulture, out var parsed) &&
                    parsed.Hour < 7 && parsed < TimeOnly.FromDateTime(entry.ArrivalAt!.Value.DateTime))
                    hint.Text = "After midnight · " + entry.Date.AddDays(1).ToString("ddd, d MMM", CultureInfo.InvariantCulture);
                else hint.Text = approve ? "Approve the time shown or change it first." : "For example, 6:30 PM";
            };
            void Select()
            {
                var row = entries[choices.SelectedIndex];
                detail.Text = $"Arrived at {row.ArrivalLabel}";
                time.Text = row.ProposedExit?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "";
                if (!approve) hint.Text = "For example, 6:30 PM";
            }
            choices.SelectionChanged += (_, _) => Select();
            Select();
            dialog.ContentRendered += (_, _) => { time.Focus(); time.SelectAll(); };
            submit.Click += (_, _) =>
            {
                if (!TimeOnly.TryParseExact(time.Text.Trim(), ["h:mm tt", "hh:mm tt", "h tt", "h:mmtt", "HH:mm", "H:mm"],
                    CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var exit))
                {
                    hint.Text = "Enter a time like 6:30 PM.";
                    return;
                }
                try
                {
                    store.CorrectDeparture(account, entries[choices.SelectedIndex], exit, approve);
                    dialog.DialogResult = true;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                { hint.Text = error.Message; }
            };
            if (dialog.ShowDialog() == true) changed();
        }
        finally { showing = false; Refresh(); }
    }
}
