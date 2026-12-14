using System.Windows;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private void RefreshAttendanceStatus()
    {
        var today = store.TodayAttendanceFor(account);
        ArrivalButton.IsEnabled = today?.ArrivalAt is null;
        DepartureButton.IsEnabled = today?.ArrivalAt is not null && today?.DepartureAt is null;

        AttendanceStatusText.Text = today switch
        {
            null => "Today: Not clocked in",
            { DepartureAt: not null } => $"In: {today.ArrivalLabel} · Out: {today.DepartureLabel}",
            _ => $"In: {today.ArrivalLabel} · Out: —"
        };
    }

    private void RecordArrival(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var record = store.RecordArrival(account);
        RefreshAttendanceStatus();
        return $"Arrival recorded at {record.ArrivalLabel} (local time).";
    });

    private void RecordDeparture(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var record = store.RecordDeparture(account);
        RefreshAttendanceStatus();
        return $"Departure recorded at {record.DepartureLabel} (local time).";
    });

    private void ExportAttendanceCsv(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (account.Role is not (DemoRole.Admin or DemoRole.Accountant))
            throw new ArgumentException("Only Admin or Accountant can export the monthly attendance sheet.");

        var month = account.Role == DemoRole.Accountant && AccountingMonthBox.SelectedItem is DateOnly selectedMonth
            ? selectedMonth
            : StartOfMonth(DemoStore.CairoToday());

        var summary = store.MonthlyAttendanceSummary(month.Year, month.Month);
        var logs = store.MonthlyAttendanceLogs(month.Year, month.Month);

        var picker = new SaveFileDialog
        {
            Title = "Save monthly attendance Excel sheet (CSV)",
            Filter = "CSV (Excel) (*.csv)|*.csv",
            FileName = $"studiohub-attendance-{month:yyyy-MM}.csv"
        };
        if (picker.ShowDialog(this) != true)
            return "";

        AttendanceCsv.Write(picker.FileName, month.Year, month.Month, summary, logs);
        return $"Saved attendance sheet for {month:MMMM yyyy} ({summary.Length} team members).";
    });
}
