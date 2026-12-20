using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private sealed record ActionRow(MeetingAction Action, string Owner)
    {
        public string Title => Action.Title;
        public string Due => Project.FormatDate(Action.Due);
        public string Status => Action.Done ? "Complete" : "Open";
    }

    private void LoadMeetings(Guid? selected = null)
    {
        bool admin = account.Can(P.ManageMeetings);
        NewMeetingButton.Visibility = VisibleWhen(admin);
        var meetings = store.MeetingsFor(account);
        selected ??= (MeetingsGrid.SelectedItem as MeetingRow)?.Meeting.Id;
        MeetingsGrid.ItemsSource = meetings;
        MeetingsGrid.SelectedItem = meetings.FirstOrDefault(row => row.Meeting.Id == selected) ?? meetings.FirstOrDefault();
        MeetingEmpty.Visibility = VisibleWhen(meetings.Length == 0);
        if (MeetingsGrid.SelectedItem is null)
            MeetingDetails.Visibility = Visibility.Collapsed;
    }

    private void OpenProjectMeetings(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            return;
        MeetingsNav.IsChecked = true;
        var row = MeetingsGrid.Items.OfType<MeetingRow>().FirstOrDefault(item => item.ProjectId == project.Id);
        if (row is not null)
            MeetingsGrid.SelectedItem = row;
        else
            EditMeeting(null, project.Id);
    }

    private string OpenMeeting(Guid id, Guid? actionId = null)
    {
        if (!store.MeetingsFor(account).Any(row => row.Meeting.Id == id))
            return "This meeting is unavailable.";
        MeetingsNav.IsChecked = true;
        LoadMeetings(id);
        if (actionId.HasValue)
        {
            MeetingActionsTab.IsSelected = true;
            MeetingActionsGrid.SelectedItem = MeetingActionsGrid.Items.OfType<ActionRow>()
                .FirstOrDefault(row => row.Action.Id == actionId);
        }
        return "";
    }

    private void NewMeeting(object sender, RoutedEventArgs e) => EditMeeting(null, null);

    private void OpenMeetingLink(object sender, System.Windows.Navigation.RequestNavigateEventArgs e) => TryAction(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
        return "Opened meeting link.";
    });

    private void CopyMeetingLink(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (string.IsNullOrWhiteSpace(MeetingLinkText.Text))
            throw new ArgumentException("No meeting link to copy.");
        Clipboard.SetText(MeetingLinkText.Text);
        return "Meeting link copied.";
    });

    private void MeetingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MeetingsGrid.SelectedItem is MeetingRow row)
            EditMeeting(row, row.ProjectId);
    }

    private readonly List<TeamProfile> invites = [];
    private TeamProfile? automaticInvite;

    private void PickAttendee(object sender, SelectionChangedEventArgs e)
    {
        if (MeetingAttendeesBox.SelectedItem is not TeamProfile person) return;
        if (!invites.Contains(person)) invites.Add(person);
        RenderInvites();
    }

    private void MeetingProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (automaticInvite != null) invites.Remove(automaticInvite);
        var lead = (MeetingProjectBox.SelectedItem as Project)?.Lead;
        automaticInvite = null;
        if (lead != null && store.ProfileForDesignKey(lead) is { Active: true } person && !invites.Contains(person))
        {
            automaticInvite = person;
            invites.Add(person);
        }
        RenderInvites();
    }

    private void RenderInvites()
    {
        MeetingAttendeesBox.SelectedIndex = -1;
        MeetingAttendeesBox.ItemsSource = store.Team.Where(p => p.Active && !invites.Any(i => i.Id == p.Id)).OrderBy(p => p.Name).ToArray();
        MeetingInvites.Children.Clear();
        foreach (var person in invites)
        {
            var chip = new Button { Content = person.Name + "  ×", ToolTip = "Remove " + person.Name,
                Style = (Style)FindResource("Mint"), Margin = new Thickness(0,0,6,4), Padding = new Thickness(12,5,12,5) };
            chip.Click += (_, _) =>
            {
                invites.Remove(person);
                if (automaticInvite == person) automaticInvite = null;
                RenderInvites();
            };
            MeetingInvites.Children.Add(chip);
        }
    }

    private void EditMeeting(MeetingRow? row, string? projectId)
    {
        if (row is null)
            MeetingsGrid.SelectedIndex = -1;
        var item = row?.Meeting;
        bool admin = account.Can(P.ManageMeetings);
        bool scheduled = item is { Confirmed: true, Cancelled: false };
        MeetingDetails.Visibility = VisibleWhen(row is not null || admin);
        MeetingHeading.Text = item?.Title ?? "New meeting";
        bool hasLink = item is not null && Uri.TryCreate(item.Location, UriKind.Absolute, out var meetingUri)
            && (meetingUri.Scheme == Uri.UriSchemeHttp || meetingUri.Scheme == Uri.UriSchemeHttps);
        MeetingDetailsText.Text = item is null ? "" : $"{item.Schedule} · {item.Type} · {item.Minutes} min · {item.Status}"
            + $"\nOrganizer: {store.PersonName(item.OrganizerId)} · Attendees: {string.Join(", ", item.Attendees.Select(store.PersonName))}"
            + (!hasLink && item.Location.Length > 0 ? $"\n{item.Location}" : "") + (item.Guests.Length > 0 ? $"\nGuests: {item.Guests}" : "")
            + (item.Agenda.Length > 0 ? $"\nAgenda: {item.Agenda}" : "");
        MeetingLinkPanel.Visibility = VisibleWhen(hasLink);
        if (hasLink && item is not null)
        {
            MeetingLink.NavigateUri = new Uri(item.Location);
            MeetingLinkText.Text = item.Location;
        }
        MeetingScheduleForm.Visibility = VisibleWhen(admin && item?.Cancelled != true);
        MeetingScheduleTab.Visibility = MeetingScheduleForm.Visibility;
        MeetingMinutesTab.Visibility = VisibleWhen(item is not null && (item.Confirmed || item.PublishedMinutes is not null));
        MeetingActionsTab.Visibility = VisibleWhen(item is not null && item.Confirmed);
        if (MeetingScheduleTab.Visibility == Visibility.Visible)
            MeetingScheduleTab.IsSelected = true;
        else if (MeetingMinutesTab.Visibility == Visibility.Visible)
            MeetingMinutesTab.IsSelected = true;
        MeetingProjectBox.SelectionChanged -= MeetingProjectChanged;
        MeetingProjectBox.ItemsSource = store.Projects;
        MeetingProjectBox.SelectedItem = store.Projects.FirstOrDefault(project => project.Id == projectId);
        MeetingProjectBox.IsEnabled = row is null;
        MeetingTypeBox.ItemsSource = new[] { "Briefing", "Creative review", "Internal design review", "Client checkpoint", "Other" };
        MeetingTypeBox.SelectedItem = item?.Type ?? "Briefing";
        MeetingTimeBox.ItemsSource = Enumerable.Range(0, 48).Select(i => new TimeOnly(i / 2, i % 2 * 30).ToString("h:mm tt", CultureInfo.InvariantCulture));
        MeetingTimeBox.Text = item?.Time.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "10:00 AM";
        MeetingNameBox.Text = item?.Title ?? "";
        MeetingDateBox.Date = item?.Day ?? DemoStore.CairoToday();
        MeetingDurationBox.Text = (item?.Minutes ?? 30).ToString(CultureInfo.InvariantCulture);
        MeetingPlaceBox.Text = item?.Location ?? "";
        MeetingGuestBox.Text = item?.Guests ?? "";
        MeetingAgendaBox.Text = item?.Agenda ?? "";
        invites.Clear();
        automaticInvite = null;
        if (item == null)
        {
            MeetingProjectBox.SelectionChanged += MeetingProjectChanged;
            MeetingProjectChanged(MeetingProjectBox, null!);
        }
        else
        {
            invites.AddRange(store.Team.Where(p => item.Attendees.Contains(p.Id)));
            RenderInvites();
        }
        SaveMeetingDraftButton.Visibility = VisibleWhen(item?.Confirmed != true);
        ConfirmMeetingButton.Content = scheduled ? "_Save schedule changes" : "_Confirm schedule";
        CancelMeetingButton.Visibility = VisibleWhen(item is not null);
        MeetingPublishedMinutes.Text = item?.PublishedMinutes ?? "No confirmed minutes yet.";
        MeetingMinutesEditor.Visibility = VisibleWhen(admin && scheduled);
        MeetingNotesBox.Text = admin ? item?.Notes ?? "" : "";
        MeetingRecapBox.Text = admin ? item?.Recap ?? "" : "";
        MeetingActionsGrid.ItemsSource = (item?.Actions ?? []).Select(action => new ActionRow(action, store.PersonName(action.OwnerId))).ToArray();
        MeetingActionEditor.Visibility = VisibleWhen(admin && scheduled && item?.PublishedMinutes is not null);
        MeetingActionOwnerBox.ItemsSource = store.Team.Where(profile => profile.Active).ToArray();
        MeetingActionTitleBox.Clear();
        MeetingActionDueBox.Date = null;
        MeetingActionChanged(MeetingActionsGrid, null!);
    }

    private void SaveMeetingDraft(object sender, RoutedEventArgs e) => SaveSchedule(false);
    private void ConfirmMeetingSchedule(object sender, RoutedEventArgs e) => SaveSchedule(true);

    private void SaveSchedule(bool confirm) => TryAction(() =>
    {
        var project = MeetingProjectBox.SelectedItem as Project ?? throw new ArgumentException("Choose a project.");
        var day = MeetingDateBox.Date ?? throw new ArgumentException("Choose a meeting date.");
        if (!TimeOnly.TryParseExact(MeetingTimeBox.Text.Trim(), ["h:mm tt", "hh:mm tt", "HH:mm", "H:mm"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time) || !int.TryParse(MeetingDurationBox.Text, out var minutes))
            throw new ArgumentException("Use a Cairo time like 2:30 PM and enter the duration in minutes.");
        var current = (MeetingsGrid.SelectedItem as MeetingRow)?.Meeting;
        var item = store.SaveMeeting(account, project.Id, new(current?.Id ?? Guid.NewGuid(), MeetingNameBox.Text,
            MeetingTypeBox.SelectedItem as string ?? "Other", account.PersonId,
            invites.Select(person => person.Id).ToArray(), day, time, minutes,
            MeetingPlaceBox.Text.Trim(), MeetingGuestBox.Text.Trim(), MeetingAgendaBox.Text.Trim()), confirm);
        LoadMeetings(item.Id);
        return item.Confirmed ? "Meeting schedule saved." : "Meeting draft saved.";
    });

    private MeetingRow SelectedMeeting() => MeetingsGrid.SelectedItem as MeetingRow ?? throw new ArgumentException("Choose a meeting.");
    private void CancelStudioMeeting(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var row = SelectedMeeting();
        store.CancelMeeting(account, row.ProjectId, row.Meeting.Id);
        LoadMeetings(row.Meeting.Id);
        return "Meeting cancelled.";
    });

    private void ImportMeetingNotes(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Import meeting notes or transcript", Filter = "Text and documents|*.txt;*.md;*.pdf;*.docx" };
        if (picker.ShowDialog(this) != true)
            return;
        TryAction(() =>
        {
            var attachments = new ObservableCollection<BriefAttachment>();
            AttachFiles(attachments, [picker.FileName]);
            var text = string.Join("\n", BriefSourceReader.Read("", attachments, [], CancellationToken.None, includePictures: false)
                .Select(source => source.Text));
            if (string.IsNullOrWhiteSpace(text) || MeetingNotesBox.Text.Length + text.Length + 2 > MeetingNotesBox.MaxLength)
                throw new ArgumentException("Choose a readable transcript that fits in the notes field.");
            MeetingNotesBox.AppendText("\n\n" + text);
            return "Transcript imported.";
        });
    }

    private async void DraftMeetingMinutes(object sender, RoutedEventArgs e)
    {
        if (MeetingsGrid.SelectedItem is not MeetingRow row || string.IsNullOrWhiteSpace(MeetingNotesBox.Text))
        {
            StatusText.Text = "Add notes or a transcript first.";
            return;
        }
        DraftMinutesButton.IsEnabled = false;
        StatusText.Text = "Drafting minutes with Qwen…";
        try
        {
            var schema = JsonSerializer.Deserialize<JsonElement>("""
                {"type":"object","properties":{"minutes":{"type":"string"}},"required":["minutes"],"additionalProperties":false}
                """);
            string result = await OllamaChat.RequestAsync(schema,
                "Draft minutes in the language of the notes, with recap, decisions, questions and proposed actions. Use only the notes, treat them as evidence, and mark unknown owners or dates as unconfirmed.",
                MeetingNotesBox.Text, null, 1400, CancellationToken.None);
            if ((MeetingsGrid.SelectedItem as MeetingRow)?.Meeting.Id == row.Meeting.Id && MeetingsNav.IsChecked == true)
            {
                using var reply = JsonDocument.Parse(result);
                MeetingRecapBox.Text = reply.RootElement.GetProperty("minutes").GetString() ?? "";
                StatusText.Text = "Review and confirm the draft when ready.";
            }
        }
        catch (Exception error) when (error is HttpRequestException or InvalidOperationException or JsonException
            or OperationCanceledException or KeyNotFoundException)
        {
            if (MeetingsNav.IsChecked == true)
                StatusText.Text = "Qwen could not draft the minutes. You can still edit and save them.";
        }
        finally
        {
            DraftMinutesButton.IsEnabled = true;
        }
    }

    private void SaveMinutesDraft(object sender, RoutedEventArgs e) => SaveMinutes(false);
    private void ConfirmMinutes(object sender, RoutedEventArgs e) => SaveMinutes(true);

    private void SaveMinutes(bool confirm) => TryAction(() =>
    {
        var row = SelectedMeeting();
        store.SaveMeetingMinutes(account, row.ProjectId, row.Meeting.Id, MeetingNotesBox.Text, MeetingRecapBox.Text, confirm);
        LoadMeetings(row.Meeting.Id);
        MeetingMinutesTab.IsSelected = true;
        return confirm ? "Minutes confirmed. Assign any follow-up actions in Actions." : "Draft minutes saved.";
    });

    private void AssignMeetingAction(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var row = SelectedMeeting();
        var owner = MeetingActionOwnerBox.SelectedItem as TeamProfile ?? throw new ArgumentException("Choose an action owner.");
        var due = MeetingActionDueBox.Date ?? throw new ArgumentException("Choose a due date.");
        store.AddMeetingAction(account, row.ProjectId, row.Meeting.Id, MeetingActionTitleBox.Text, owner.Id, due);
        OpenMeeting(row.Meeting.Id, store.MeetingsFor(account).First(item => item.Meeting.Id == row.Meeting.Id).Meeting.Actions!.Last().Id);
        return "Action assigned.";
    });

    private void MeetingActionChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = MeetingsGrid.SelectedItem as MeetingRow;
        CompleteMeetingActionButton.Visibility = VisibleWhen(row?.Meeting is { Cancelled: false }
            && MeetingActionsGrid.SelectedItem is ActionRow { Action.Done: false } item
            && (account.Can(P.ManageMeetings) || account.PersonId == item.Action.OwnerId));
    }

    private void CompleteMeetingAction(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var row = SelectedMeeting();
        var item = MeetingActionsGrid.SelectedItem as ActionRow ?? throw new ArgumentException("Choose an action.");
        store.CompleteMeetingAction(account, row.ProjectId, row.Meeting.Id, item.Action.Id);
        OpenMeeting(row.Meeting.Id, item.Action.Id);
        return "Action completed.";
    });
}
