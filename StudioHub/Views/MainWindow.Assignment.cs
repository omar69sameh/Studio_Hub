using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private readonly Dictionary<string, DateOnly?> inferredDeadlines = [];
    private CancellationTokenSource? deadlineRequest;
    private DateOnly? unconfirmedDeadline;


    private void ClearAssignmentAnalysis()
    {
        deadlineRequest?.Cancel();
        deadlineRequest = null;
        adviserRequest?.Cancel();
        adviserRequest = null;
        SuggestLeadButton.IsEnabled = AssignmentProject.SelectedItem is Project;
        SetAdviserResult(null);
        LeadSuggestionStatus.Text = "";
    }

    private async Task PrefillDeadlineAsync()
    {
        if (AssignmentProject.SelectedItem is not Project selected
            || store.Projects.FirstOrDefault(item => item.Id == selected.Id) is not Project project || project.Due is not null
            || project.Analysis is not null || project.SuggestedDeadline is not null || DeadlineBox.Date is not null)
            return;

        if (inferredDeadlines.TryGetValue(project.Id, out var cached))
        {
            ShowDeadlineCandidate(cached);
            return;
        }

        using var request = new CancellationTokenSource();
        deadlineRequest?.Cancel();
        deadlineRequest = request;
        DeadlineHint.Text = "Looking for a final deadline in the brief…";
        DeadlineHint.Visibility = Visibility.Visible;
        try
        {
            var date = await Task.Run(async () =>
            {
                var text = BriefSourceReader.Read(project.Brief, project.Attachments, [], request.Token, includePictures: false)
                    .Select(source => source.Text);
                var result = BriefDeadline.Find(text);
                if (result.Date is not null || result.Ambiguous || project.Attachments.Length == 0 || project.BriefSummaryPending)
                    return result.Date;

                var draft = await OllamaBriefSummary.DraftAsync(project.Brief, project.Attachments,
                    new Progress<string>(), request.Token).ConfigureAwait(false);
                return draft.SuggestedDeadline;
            }, request.Token);
            if (ReferenceEquals(deadlineRequest, request))
            {
                inferredDeadlines[project.Id] = date;
                ShowDeadlineCandidate(date);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or ArgumentException
            or InvalidOperationException or OperationCanceledException)
        {
            if (ReferenceEquals(deadlineRequest, request))
                DeadlineHint.Text = "The brief could not provide a deadline automatically. You can enter it here.";
        }
        finally
        {
            if (ReferenceEquals(deadlineRequest, request))
                deadlineRequest = null;
        }
    }

    private void ShowDeadlineCandidate(DateOnly? date)
    {
        if (DeadlineBox.Date is not null)
            return;
        if (date is DateOnly candidate)
        {
            SetAssignmentDeadline(null, candidate);
            return;
        }
        DeadlineHint.Text = "No clear final deadline found. Choose a date in the calendar.";
        DeadlineHint.Visibility = Visibility.Visible;
    }

    private void SetAssignmentDeadline(DateOnly? saved, DateOnly? suggested)
    {
        DeadlineBox.Date = saved ?? suggested;
        unconfirmedDeadline = saved is null ? suggested : null;
        DeadlineHint.Text = "Suggested from the brief. Review it or choose another date.";
        DeadlineHint.Visibility = ConfirmSuggestedDeadlineButton.Visibility = VisibleWhen(unconfirmedDeadline is not null);
    }

    private void DesignDeadlineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeadlineHint is null || DeadlineBox.Date == unconfirmedDeadline)
            return;
        unconfirmedDeadline = null;
        DeadlineHint.Visibility = ConfirmSuggestedDeadlineButton.Visibility = Visibility.Collapsed;
    }

    private void ConfirmSuggestedDeadline(object sender, RoutedEventArgs e)
    {
        if (unconfirmedDeadline is null || DeadlineBox.Date != unconfirmedDeadline)
            return;
        unconfirmedDeadline = null;
        ConfirmSuggestedDeadlineButton.Visibility = Visibility.Collapsed;
        DeadlineHint.Text = "Suggested date selected. Save the assignment to apply it.";
    }
}
