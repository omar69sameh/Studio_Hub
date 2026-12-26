using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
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

    private AttendanceRecord[] Own() => store.MissingDeparturePrompts(account, DateTime.Now);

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
            var fields = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            panel.Children.Add(fields);
            ComboBox Picker(string title, string id)
            {
                var column = new StackPanel { Margin = new Thickness(0,0,8,0) };
                var picker = new ComboBox { MaxDropDownHeight = 300 };
                AutomationProperties.SetAutomationId(picker, id);
                AutomationProperties.SetName(picker, title);
                column.Children.Add(new Label { Target = picker, Content = title });
                column.Children.Add(picker);
                fields.Children.Add(column);
                return picker;
            }
            var hour = Picker("Hour", "DepartureHour");
            var minute = Picker("Minute", "DepartureMinute");
            minute.ItemsSource = Enumerable.Range(0,60).Select(m => m.ToString("00",CultureInfo.InvariantCulture)).ToArray();
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,14) };
            panel.Children.Add(hint);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var submit = new Button { Content = approve ? "Approve" : "Submit", IsDefault = true,
                Style = (Style)owner.FindResource("Primary") };
            actions.Children.Add(new Button { Content = approve ? "Close" : "Later", IsCancel = true, Margin = new Thickness(0,0,8,0) });
            actions.Children.Add(submit);
            panel.Children.Add(actions);
            TimeOnly? SelectedTime() => hour.SelectedIndex > 0 && minute.SelectedIndex >= 0
                ? new TimeOnly((entries[choices.SelectedIndex].ArrivalAt!.Value.Hour + hour.SelectedIndex - 1) % 24, minute.SelectedIndex)
                : null;

            void UpdateHint()
            {
                var entry = entries[choices.SelectedIndex];
                var selected = SelectedTime();
                submit.IsEnabled = selected.HasValue;
                if (selected is not { } exit)
                {
                    hint.Text = "Choose the hour you left.";
                    return;
                }
                var nextDay = exit.Hour < 7 && exit < TimeOnly.FromDateTime(entry.ArrivalAt!.Value.DateTime);
                var date = nextDay ? entry.Date.AddDays(1) : entry.Date;
                hint.Text = (nextDay ? "After midnight · " : "") +
                    date.ToString("ddd, d MMM", CultureInfo.InvariantCulture) + " at " +
                    exit.ToString("h:mm tt", CultureInfo.InvariantCulture);
            }

            void Select()
            {
                var row = entries[choices.SelectedIndex];
                detail.Text = $"Arrived at {row.ArrivalLabel}";
                var first = row.ArrivalAt!.Value.Hour;
                // Match the correction rule: hours before 7 AM can belong to the following day.
                hour.ItemsSource = Enumerable.Range(first, 24 - first + Math.Min(first,7))
                    .Select(h => new TimeOnly(h % 24,0).ToString("h tt", CultureInfo.InvariantCulture))
                    .Prepend("Select hour").ToArray();
                minute.SelectedIndex = row.ProposedExit?.Minute ?? 0;
                hour.SelectedIndex = row.ProposedExit is { } proposed ? (proposed.Hour - first + 24) % 24 + 1 : 0;
                UpdateHint();
            }
            hour.SelectionChanged += (_, _) => UpdateHint();
            minute.SelectionChanged += (_, _) => UpdateHint();
            choices.SelectionChanged += (_, _) => Select();
            Select();
            dialog.ContentRendered += (_, _) => hour.Focus();
            submit.Click += (_, _) =>
            {
                if (SelectedTime() is not { } exit) return;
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
