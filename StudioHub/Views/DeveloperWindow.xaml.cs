using Microsoft.Win32;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class DeveloperWindow : Window
{
    private readonly DemoStore store;
    private readonly DemoAccount account;
    private readonly Action signOut;
    private ActivityEntry[] entries = [];
    private ActivityEntry[] visible = [];
    private bool loading;

    internal DeveloperWindow(DemoStore store, DemoAccount account, Action signOut)
    {
        store.RequireDeveloper(account);
        this.store = store;
        this.account = account;
        this.signOut = signOut;
        InitializeComponent();
        PreviewMouseDown += (_, _) =>
        {
            if (ProfilePanel.IsVisible && !ProfilePanel.IsMouseOver && !ProfileButton.IsMouseOver)
                ProfilePanel.Visibility = Visibility.Collapsed;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) ProfilePanel.Visibility = Visibility.Collapsed;
        };
        DeveloperName.Text = $"{account.Name} · {store.EmployeeId(account.PersonId)}";
        DeveloperInitial.Text = account.Name[..1];
        InitializeAccounts();
        new DeparturePrompts(this, CorrectionActions, store, account, RefreshActivity);
        RefreshAttendance();
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        clock.Tick += (_, _) => RefreshAttendance();
        Activated += (_, _) => RefreshAttendance();
        Closed += (_, _) => clock.Stop();
        clock.Start();
        Day.SelectedDate = DemoStore.CairoToday().ToDateTime(TimeOnly.MinValue);
        Day.SelectedDateChanged += (_, _) => RefreshActivity();
        People.SelectionChanged += (_, _) => { if (!loading) Filter(); };
        ActivitySearch.TextChanged += (_,_) => Filter();
        ChangesOnly.Checked += (_,_) => Filter();
        ChangesOnly.Unchecked += (_,_) => Filter();
        RefreshActivity();
        OpenPage(OverviewNav, new RoutedEventArgs());
    }

    private void ScrollGrid(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        for (var node = e.OriginalSource as System.Windows.Media.Visual; node != null && node != sender;
             node = System.Windows.Media.VisualTreeHelper.GetParent(node) as System.Windows.Media.Visual)
        {
            if (node is not ScrollViewer viewer) continue;
            PageScrollViewer.ScrollPage(viewer, e);
            return;
        }
    }

    private void ToggleProfile(object sender, RoutedEventArgs e)
    {
        ProfilePanel.Visibility = ProfilePanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (ProfilePanel.IsVisible) RefreshAttendance();
    }

    private void RefreshAttendance()
    {
        var record = store.ClockRecord(account, DateTime.Now);
        DepartureButton.IsEnabled = record?.ArrivalAt != null && record.DepartureAt == null;
        AttendanceStatus.Text = record == null ? "Not clocked in today" :
            $"In {record.ArrivalLabel} · Out {record.DepartureLabel}";
    }

    private void ClockAttendance(object sender, RoutedEventArgs e)
    {
        try
        {
            store.RecordDeparture(account);
            RefreshAttendance();
            RefreshActivity();
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, error.Message, "Attendance"); }
    }

    private void RefreshActivity()
    {
        loading = true;
        try
        {
            var today = DemoStore.CairoToday();
            Day.DisplayDateEnd = today.ToDateTime(TimeOnly.MinValue);
            var date = Day.SelectedDate is DateTime selected ? DateOnly.FromDateTime(selected) : today;
            NextDay.IsEnabled = date < today;
            var health = store.Health(account);
            HealthText.Text = "Local storage   ·   " + health.Split('\n')[0].Split('·').Last().Trim();
            HealthText.ToolTip = health;
            entries = store.ActivityFor(account, date);
            var previous = People.SelectedValue as string ?? "";
            var people = entries.Select(row => new DemoPerson(row.ActorId, row.Actor))
                .Concat(store.Accounts.Select(member => new DemoPerson(member.PersonId, store.PersonName(member.PersonId))))
                .Append(new DemoPerson(account.PersonId, account.Name)).Append(new DemoPerson("system", "System"))
                .DistinctBy(person => person.Id).OrderBy(person => person.Name)
                .Prepend(new DemoPerson("", "All accounts")).ToArray();
            People.ItemsSource = people;
            People.SelectedValue = people.Any(person => person.Id == previous) ? previous : "";
            Filter();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            entries = visible = [];
            ActivityGrid.ItemsSource = visible;
            ExportButton.IsEnabled = false;
            Summary.Visibility = Visibility.Visible;
            Summary.Text = error.Message;
        }
        finally { loading = false; }
    }

    private void Filter()
    {
        var id = People.SelectedValue as string;
        var search = ActivitySearch.Text.Trim();
        visible = entries.Where(row => (string.IsNullOrEmpty(id) || row.ActorId == id)
            && (ChangesOnly.IsChecked != true || row.Changes is { Length: > 0 })
            && (row.Actor.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Action.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
        ActivityGrid.ItemsSource = visible;
        ExportButton.IsEnabled = visible.Length > 0;
        var signIns = visible.Count(row => row.Action == "Signed in");
        EventCount.Text = visible.Length.ToString();
        SignInCount.Text = signIns.ToString();
        FailureCount.Text = visible.Count(row => row.Action == "Authentication failed").ToString();
        Summary.Text = (visible.Length == 0 ? "No activity recorded for this selection." : "") + store.ActivityWarning;
        Summary.Visibility = Summary.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Previous(object sender, RoutedEventArgs e) => Day.SelectedDate = Day.SelectedDate?.AddDays(-1);
    private void Next(object sender, RoutedEventArgs e) => Day.SelectedDate = Day.SelectedDate?.AddDays(1);
    private void Today(object sender, RoutedEventArgs e)
    {
        Day.DisplayDateEnd = DemoStore.CairoToday().ToDateTime(TimeOnly.MinValue);
        Day.SelectedDate = Day.DisplayDateEnd;
        RefreshActivity();
    }
    private void Refresh(object sender, RoutedEventArgs e) => RefreshActivity();
    private void SignOut(object sender, RoutedEventArgs e) => signOut();
    private void ShowActivity(object sender, RoutedEventArgs e) => SelectPage(false);
    private void OpenTeamAccounts(object sender, RoutedEventArgs e) => SelectPage(true);
    private void SelectPage(bool accounts)
    {
        ToolsScroll.Visibility = Visibility.Collapsed;
        PageTitle.Text = accounts ? "Accounts & leaders" : "Daily activity";
        AccountsPanel.Visibility = accounts ? Visibility.Visible : Visibility.Collapsed;
        ActivityPanel.Visibility = accounts ? Visibility.Collapsed : Visibility.Visible;
        if (accounts) reloadAccounts();
        else RefreshActivity();
    }

    private void Roles(object sender, RoutedEventArgs e)
    {
        ManageAccess(this);
        reloadAccounts();
        RefreshActivity();
    }

    private void ChangePassword(object sender, RoutedEventArgs e)
    {
        WorkspaceDialogs.ChangePasswordForm(this, store, account);
        RefreshActivity();
    }

    private void ActivitySelected(object sender, SelectionChangedEventArgs e) =>
        DetailsButton.IsEnabled = ActivityGrid.SelectedItem is ActivityEntry;

    private void OpenActivity(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ActivityGrid, e.OriginalSource as DependencyObject) is DataGridRow)
            ViewDetails(sender, e);
    }

    private string ActivityId(string id) => id == account.PersonId || store.Accounts.Any(member => member.PersonId == id)
        ? store.EmployeeId(id) : id;

    private void ViewDetails(object sender, RoutedEventArgs e)
    {
        if (ActivityGrid.SelectedItem is not ActivityEntry row) return;
        store.RequireDeveloper(account);
        var window = WorkspaceDialogs.DialogWindow(this, "Activity details", 950, 640);
        var layout = new DockPanel { Margin = new Thickness(24) };
        window.Content = layout;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        header.Children.Add(new TextBlock { Text = row.Action, Style = (Style)FindResource("SectionTitle"), TextWrapping = TextWrapping.Wrap });
        header.Children.Add(new TextBlock { Text = $"{row.AccountLabel}   ·   {ActivityId(row.ActorId)}   ·   {DemoStore.InCairo(row.At):dd MMM yyyy}   ·   {row.Time} Cairo",
            Style = (Style)FindResource("MutedText"), TextWrapping = TextWrapping.Wrap });
        if (row.Changes is { Length: > 0 })
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true,
                CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, ItemsSource = row.Changes };
            var wrap = new Style(typeof(TextBlock), (Style)FindResource("TableText"));
            wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            wrap.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.None));
            void Column(string title, string binding, double width) => grid.Columns.Add(new DataGridTextColumn
            {
                Header = title, Binding = new System.Windows.Data.Binding(binding),
                ElementStyle = wrap, Width = new DataGridLength(width, DataGridLengthUnitType.Star)
            });
            Column("Field", nameof(FieldChange.Field), 1);
            Column("Before", nameof(FieldChange.BeforeLabel), 1.35);
            Column("After", nameof(FieldChange.AfterLabel), 1.35);
            layout.Children.Add(grid);
        }
        else layout.Children.Add(new TextBlock { Text = "No before and after values were recorded for this event." });
        window.ShowDialog();
    }

    private void Export(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = $"StudioHub-activity-{Day.SelectedDate:yyyy-MM-dd}.csv", Filter = "CSV files|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        static string Cell(string text)
        {
            if (text.TrimStart().FirstOrDefault() is '=' or '-' or '+' or '@') text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
        try
        {
            store.RequireDeveloper(account);
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
            writer.WriteLine("Cairo date,Cairo time,Account,Email,Account ID,Activity,Field,Before,After");
            foreach (var row in visible)
            {
                var prefix = $"{DemoStore.InCairo(row.At):yyyy-MM-dd},{row.Time},{Cell(row.Actor)},{Cell(row.Email ?? "")},{Cell(ActivityId(row.ActorId))},{Cell(row.Action)}";
                if (row.Changes is not { Length: > 0 }) writer.WriteLine(prefix + ",,,");
                else foreach (var change in row.Changes)
                    writer.WriteLine($"{prefix},{Cell(change.Field)},{Cell(change.BeforeLabel)},{Cell(change.AfterLabel)}");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, error.Message, "Export activity"); }
    }
}
