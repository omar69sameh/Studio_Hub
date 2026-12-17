using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class MainWindow
{
    private CapacityAssignment[] capacityAssignments = [];
    private bool refreshingCapacity;
    private bool loadingTeam;

    private void OpenTeam()
    {
        if (TeamProfilesBox.ItemsSource is not null)
            return;
        TeamRolesBox.ItemsSource = Enum.GetValues<TeamRole>();
        TeamLevelBox.ItemsSource = new[] { "", "Junior", "Mid-level", "Senior" };
        LoadTeamProfiles();
    }

    private void LoadTeamProfiles(string? selectedId = null)
    {
        loadingTeam = true;
        var ids = store.Accounts.Select(member => member.PersonId).ToHashSet();
        var members = store.Team.Where(person => ids.Contains(person.Id)).ToArray();
        TeamProfilesBox.ItemsSource = members;
        TeamProfilesBox.SelectedItem = members.FirstOrDefault(person => person.Id == selectedId) ?? members.FirstOrDefault();
        loadingTeam = false;
        LoadTeamProfile(TeamProfilesBox.SelectedItem as TeamProfile);
    }

    private void TeamProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loadingTeam)
            LoadTeamProfile(store.Team.FirstOrDefault(person => person.Id == (TeamProfilesBox.SelectedItem as TeamProfile)?.Id));
    }

    private void LoadTeamProfile(TeamProfile? person)
    {
        TeamEditorTitle.Text = person?.Name ?? "New team member";
        TeamNameBox.Text = person?.Name ?? "";
        TeamContactBox.Text = person?.Contact ?? "";
        TeamDepartmentBox.Text = person?.Department ?? "";
        TeamLevelBox.SelectedItem = person?.Level ?? "";
        TeamSkillsBox.Text = person?.Skills ?? "";
        TeamExperienceBox.Text = person?.Experience ?? "";
        TeamActiveBox.IsChecked = person?.Active ?? true;
        TeamActiveBox.IsEnabled = account.Can(P.EditTeam) && person is not null && store.Accounts.Any(member => member.PersonId == person.Id && member.Role != DemoRole.Admin);
        TeamRolesBox.SelectedItems.Clear();
        foreach (var role in Enum.GetValues<TeamRole>().Where(role => person?.Roles.HasFlag(role) == true))
            TeamRolesBox.SelectedItems.Add(role);
        LoadTeamLeave(person);
    }

    private void SaveTeamProfile(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var person = TeamProfilesBox.SelectedItem as TeamProfile;
        var roles = TeamRolesBox.SelectedItems.OfType<TeamRole>().Aggregate((TeamRole)0, (selected, role) => selected | role);
        var profile = new TeamProfile(person?.Id ?? "", TeamNameBox.Text, person?.DesignKey, TeamContactBox.Text.Trim(),
            roles, TeamActiveBox.IsChecked == true, TeamDepartmentBox.Text.Trim(), TeamLevelBox.SelectedItem as string ?? "",
            TeamSkillsBox.Text.Trim(), TeamExperienceBox.Text.Trim());
        var saved = store.SaveProfile(profile, account);
        RefreshSessionName();
        LoadTeamProfiles(saved.Id);
        LoadAssignmentProject();
        return $"Changes saved for {saved.Name}.";
    });

    private void LoadTeamLeave(TeamProfile? person)
    {
        TeamLeavePanel.Visibility = VisibleWhen(person is not null);
        TeamLeaveBox.ItemsSource = (person?.Leave ?? []).OrderByDescending(item => item.From).ToArray();
        TeamLeaveBox.SelectedIndex = -1;
        ShowTeamLeave(null);
    }

    private void TeamLeaveChanged(object sender, SelectionChangedEventArgs e) =>
        ShowTeamLeave(TeamLeaveBox.SelectedItem as TeamLeave);

    private void ShowTeamLeave(TeamLeave? leave)
    {
        LeaveFromBox.Date = leave?.From;
        LeaveThroughBox.Date = leave?.Through;
        LeaveNoteBox.Text = leave?.Note ?? "";
        SaveLeaveButton.Content = leave is null ? "_Add leave" : "_Save leave changes";
        NewLeaveButton.Visibility = RemoveLeaveButton.Visibility = VisibleWhen(leave is not null);
    }

    private void StartTeamLeave(object sender, RoutedEventArgs e) => TeamLeaveBox.SelectedIndex = -1;

    private void SaveTeamLeave(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var person = TeamProfilesBox.SelectedItem as TeamProfile ?? throw new ArgumentException("Select a team member.");
        var from = LeaveFromBox.Date ?? throw new ArgumentException("Choose the first day off.");
        var through = LeaveThroughBox.Date ?? throw new ArgumentException("Choose the last day off.");
        store.SaveLeave(person.Id, (TeamLeaveBox.SelectedItem as TeamLeave)?.Id, from, through, LeaveNoteBox.Text, account);
        LoadTeamLeave(store.Team.First(item => item.Id == person.Id));
        return "Leave saved.";
    });

    private void RemoveTeamLeave(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (TeamProfilesBox.SelectedItem is not TeamProfile person || TeamLeaveBox.SelectedItem is not TeamLeave leave)
            return "";
        store.RemoveLeave(person.Id, leave.Id, account);
        LoadTeamLeave(store.Team.First(item => item.Id == person.Id));
        return "Leave removed.";
    });

    private void OpenCapacity()
    {
        if (CapacityFrom.Date is null)
        {
            refreshingCapacity = true;
            var month = StartOfMonth(DemoStore.CairoToday());
            CapacityFrom.Date = month;
            CapacityThrough.Date = month.AddMonths(1).AddDays(-1);
            refreshingCapacity = false;
        }
        LoadCapacity();
    }

    private void CapacityPeriodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingCapacity)
            LoadCapacity();
    }

    private void LoadCapacity(CapacityAssignment? selected = null)
    {
        if (CapacityFrom.Date is not DateOnly from || CapacityThrough.Date is not DateOnly through)
            return;
        if (through < from)
        {
            CapacityOverview.Text = "Choose an end date on or after the start date.";
            CapacityPeopleGrid.ItemsSource = null;
            return;
        }
        selected ??= CapacityAssignmentsGrid.SelectedItem as CapacityAssignment;
        var personId = (CapacityPeopleGrid.SelectedItem as CapacityMember)?.Profile.Id;
        capacityAssignments = store.CapacityAssignments();
        var people = store.Team.Where(person => (person.Roles & (TeamRole.Design | TeamRole.Creative)) != 0
            || capacityAssignments.Any(row => row.PersonId == person.Id))
            .Select(person => DemoStore.MeasureCapacity(person, capacityAssignments, from, through))
            .OrderBy(member => !member.Profile.Active).ThenByDescending(member => member.ActiveProjects)
            .ThenBy(member => member.Name).ToArray();
        int projects = capacityAssignments.Select(row => row.ProjectId).Distinct().Count();
        CapacityOverview.Text = $"{projects} distinct assigned projects in history. Leave uses the selected calendar dates.";
        refreshingCapacity = true;
        CapacityPeopleGrid.ItemsSource = people;
        CapacityPeopleGrid.SelectedItem = people.FirstOrDefault(person => person.Profile.Id == personId) ?? people.FirstOrDefault();
        refreshingCapacity = false;
        LoadCapacityPerson(selected);
    }

    private void CapacityPersonChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingCapacity)
            LoadCapacityPerson();
    }

    private void LoadCapacityPerson(CapacityAssignment? selected = null)
    {
        var person = CapacityPeopleGrid.SelectedItem as CapacityMember;
        var rows = capacityAssignments.Where(row => row.PersonId == person?.Profile.Id)
            .OrderByDescending(row => row.Active).ThenByDescending(row => row.AssignedOn).ThenBy(row => row.Title).ToArray();
        CapacityPersonTitle.Text = person is null ? "" : $"{person.Profile.Name} · Project history";
        CapacityPersonInfo.Text = person?.Roles ?? "";
        CapacityAssignmentsGrid.ItemsSource = rows;
        CapacityAssignmentsGrid.SelectedItem = rows.FirstOrDefault(row => selected is not null
            && row.ProjectId == selected.ProjectId && row.PersonId == selected.PersonId
            && row.Stage == selected.Stage && row.AssignedAt == selected.AssignedAt) ?? rows.FirstOrDefault();
    }

    private void CapacityAssignmentChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = CapacityAssignmentsGrid.SelectedItem as CapacityAssignment;
        CapacityAssignmentDetail.Visibility = VisibleWhen(row is not null);
        CapacityAssignmentDates.Text = row is null ? "" :
            $"{row.ProjectId} · {row.AssignmentRole} · Submitted {row.SubmittedLabel} · Creative handoff {row.HandoffLabel}"
            + $" · Final delivered {row.DeliveredLabel}"
            + (row.RemovedOn is DateOnly removed ? $" · Reassigned {Project.FormatDate(removed)}" : "");
    }
}
