using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private BriefAttachment? leaveEvidence;

    private void LoadLeaveRequests(Guid? selectedId = null)
    {
        var requests = store.LeaveRequestsFor(account);
        var isAdmin = account.Role == DemoRole.Admin;
        LeaveRequestForm.Visibility = VisibleWhen(!isAdmin && store.Team.Any(person => person.Id == account.PersonId && person.Active));
        LeaveQueueTitle.Text = isAdmin ? "Team requests" : "My requests";
        LeaveRequestsGrid.ItemsSource = requests;
        LeaveRequestsGrid.SelectedItem = requests.FirstOrDefault(row => row.Request.Id == selectedId) ?? requests.FirstOrDefault();
        LeaveRequestsGrid.Visibility = VisibleWhen(requests.Length > 0);
        LeaveRequestsEmpty.Visibility = VisibleWhen(requests.Length == 0);
        if (requests.Length == 0)
            LeaveRequestDetails.Visibility = Visibility.Collapsed;
    }

    private void AttachLeaveReason(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Attach the reason for your days-off request" };
        if (picker.ShowDialog(this) == true)
            TryAction(() =>
            {
                LoadLeaveReasonFile(picker.FileName);
                return "";
            });
    }

    private void LoadLeaveReasonFile(string path)
    {
        var files = new ObservableCollection<BriefAttachment>();
        AttachFiles(files, [path]);
        leaveEvidence = files.Single();
        LeaveEvidenceLabel.Text = leaveEvidence.Name;
        RemoveEvidenceButton.Visibility = Visibility.Visible;
    }

    private void SubmitLeaveRequest(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var from = RequestLeaveFrom.Date ?? throw new ArgumentException("Choose the first day off.");
        var through = RequestLeaveThrough.Date ?? throw new ArgumentException("Choose the last day off.");
        var request = store.RequestLeave(account, from, through, RequestLeaveNote.Text, leaveEvidence);
        RequestLeaveFrom.Date = RequestLeaveThrough.Date = null;
        RequestLeaveNote.Clear();
        RemoveLeaveEvidence(sender, e);
        LoadLeaveRequests(request.Id);
        return "Request sent to the admin.";
    });

    private void RemoveLeaveEvidence(object sender, RoutedEventArgs e)
    {
        leaveEvidence = null;
        LeaveEvidenceLabel.Text = "Up to 10 MB";
        RemoveEvidenceButton.Visibility = Visibility.Collapsed;
    }

    private void LeaveRequestChanged(object sender, SelectionChangedEventArgs e)
    {
        var request = (LeaveRequestsGrid.SelectedItem as LeaveRequestRow)?.Request;
        LeaveRequestDetails.Visibility = VisibleWhen(request is not null);
        LeaveReviewActions.Visibility = VisibleWhen(account.Role == DemoRole.Admin && request is { DecidedAt: null });
        LeaveDecisionNote.Clear();
        DownloadEvidenceButton.Visibility = VisibleWhen(request?.Evidence is not null);
        if (request is null)
            return;
        var parts = new List<string> { $"{request.Period} · {request.Status}" };
        if (!string.IsNullOrWhiteSpace(request.Note))
            parts.Add(request.Note);
        if (!string.IsNullOrWhiteSpace(request.DecisionNote))
            parts.Add($"Admin note · {request.DecisionNote}");
        LeaveRequestNotes.Text = string.Join(Environment.NewLine, parts);
    }

    private void DownloadLeaveReason(object sender, RoutedEventArgs e)
    {
        if (LeaveRequestsGrid.SelectedItem is LeaveRequestRow row
            && store.LeaveRequestsFor(account).FirstOrDefault(item => item.Request.Id == row.Request.Id) is LeaveRequestRow allowed
            && allowed.Request.Evidence is BriefAttachment file)
            SaveAttachment(file, "Save a copy of the days-off reason file");
    }

    private void ApproveLeaveRequest(object sender, RoutedEventArgs e) => DecideSelectedLeave(true);
    private void DeclineLeaveRequest(object sender, RoutedEventArgs e) => DecideSelectedLeave(false);

    private void DecideSelectedLeave(bool approve) => TryAction(() =>
    {
        var id = (LeaveRequestsGrid.SelectedItem as LeaveRequestRow)?.Request.Id
            ?? throw new ArgumentException("Select a pending request.");
        store.DecideLeave(account, id, approve, LeaveDecisionNote.Text);
        LoadLeaveRequests(id);
        LoadNotifications();
        return approve ? "Days off approved and added to Capacity." : "Request declined.";
    });
}
