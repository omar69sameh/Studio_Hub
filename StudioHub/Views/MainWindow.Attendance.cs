using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private void RefreshAttendanceStatus()
    {
        var today = store.ClockRecord(account, DateTime.Now);
        DepartureButton.IsEnabled = today?.ArrivalAt is not null && today?.DepartureAt is null;

        AttendanceStatusText.Text = today switch
        {
            null => "Today: Not clocked in",
            { DepartureAt: not null } => $"In: {today.ArrivalLabel} · Out: {today.DepartureLabel}",
            _ => $"In: {today.ArrivalLabel} · Out: —"
        };
    }

    private void RecordDeparture(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var departureTime = DateTimeOffset.Now;
        progress?.Stop();
        if (account.Role == DemoRole.Designer && store.LocalPolicy() != null && store.ClockRecord(account,DateTime.Now) is { } shift && store.CanTrack(account,shift.Date))
        {
            var day = store.ReadProgress(account, account.PersonId, shift.Date);
            if (!store.NeedsDailyPair(account, day))
                ProgressView.Safe(this,()=>OpenProgressPanel(true));
            else
            {
                OpenProgressPanel(true);
                if (store.NeedsDailyPair(account, store.ReadProgress(account, account.PersonId, shift.Date)))
                    return "Departure cancelled. Your shift is still open.";
                departureTime = DateTimeOffset.Now;
            }
        }
        var record = store.RecordDeparture(account, departureTime);
        RefreshAttendanceStatus();
        return $"Departure recorded at {record.DepartureLabel} (local time).";
    });

    private void ExportAttendanceWorkbook(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (!account.Can(P.AttendanceExport))
            throw new ArgumentException("Only Admin or Accountant can export the monthly attendance sheet.");

        var month = account.Role == DemoRole.Accountant && AccountingMonthBox.SelectedItem is DateOnly selectedMonth
            ? selectedMonth
            : StartOfMonth(DateOnly.FromDateTime(DateTime.Now));
        var report = ChooseAttendanceReport(month);
        if (report is null)
            return "";
        var picker = new SaveFileDialog
        {
            Title = "Save monthly attendance workbook",
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            FileName = $"studiohub-attendance-{report.Month:yyyy-MM}.xlsx"
        };
        if (picker.ShowDialog(this) != true)
            return "";

        AttendanceWorkbook.Write(picker.FileName, report);
        return $"Saved attendance for {report.Month:MMMM yyyy} ({report.Summary.Length} team members).";
    });

    private AttendanceReport? ChooseAttendanceReport(DateOnly initialMonth)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var window = new Window
        {
            Title = "Monthly attendance",
            Owner = this,
            Width = 470, FontSize = 14, FontFamily = FontFamily,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel
        };
        panel.Children.Add(new TextBlock { Text = "Monthly attendance", Style = (Style)FindResource("SectionTitle") });
        var date = new CalendarDatePicker { Date = initialMonth };
        var start = new TextBox { Text = DemoStore.DefaultShiftStart.ToString("h:mm tt", CultureInfo.InvariantCulture) };
        panel.Children.Add(new Label { Margin = new Thickness(0, 8, 0, 0), Content = "Choose a date in the report month", Target = date });
        panel.Children.Add(date);
        panel.Children.Add(new Label { Margin = new Thickness(0, 8, 0, 0), Content = "Scheduled arrival (e.g. 9:30 AM)", Target = start });
        panel.Children.Add(start);
        panel.Children.Add(new TextBlock { Text = "Overtime starts after 8 hours worked on any day.", Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new Label { Margin = new Thickness(0, 8, 0, 0), Content = "Scheduled workdays" });
        var weekdays = new WrapPanel();
        var choices = Enum.GetValues<DayOfWeek>().Select(day => new CheckBox
        {
            Content = day.ToString()[..3],
            Tag = day,
            IsChecked = DemoStore.DefaultAttendanceDays.Contains(day),
            Margin = new Thickness(0, 4, 9, 6)
        }).ToArray();
        foreach (var choice in choices)
            weekdays.Children.Add(choice);
        panel.Children.Add(weekdays);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(feedback);
        var export = new Button { Content = "Export Excel…", Style = (Style)FindResource("Primary"), IsDefault = true, Margin = new Thickness(0, 10, 0, 0) };
        panel.Children.Add(export);
        AttendanceReport? result = null;
        export.Click += (_, _) =>
        {
            var workdays = choices.Where(choice => choice.IsChecked == true).Select(choice => (DayOfWeek)choice.Tag).ToHashSet();
            if (date.Date is not DateOnly dayInMonth || !TimeOnly.TryParseExact(start.Text.Trim(), ["h:mm tt", "hh:mm tt", "HH:mm", "H:mm"], CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var shift) || workdays.Count == 0)
            {
                feedback.Text = "Choose a month, enter an arrival time like 9:30 AM and select at least one workday.";
                return;
            }
            result = store.BuildAttendanceReport(dayInMonth, shift, workdays);
            window.DialogResult = true;
        };
        return window.ShowDialog() == true ? result : null;
    }
}
