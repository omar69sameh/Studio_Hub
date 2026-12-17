using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;

[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<TeamRole>))]
public enum TeamRole { Design = 1, Creative = 2, Reviewer = 4, Accounting = 8, Management = 16 }

public sealed record TeamLeave(Guid Id, DateOnly From, DateOnly Through, string Note)
{
    public string Label => $"{Project.FormatDate(From)} – {Project.FormatDate(Through)}  {Note}";
}

public sealed record TeamProfile(string Id, string Name, string? DesignKey, string Contact, TeamRole Roles,
    bool Active = true, string Department = "", string Level = "", string Skills = "", string Experience = "",
    TeamLeave[]? Leave = null, LeaveRequest[]? LeaveRequests = null)
{
    public string Label => Active ? Name : $"{Name} (inactive)";
    public string Status => Active ? "Active" : "Inactive";
}

internal sealed partial class DemoStore
{
    private string TeamPath => filePath + ".team.json";
    internal IReadOnlyList<TeamProfile> Team { get; private set; } = [];

    private void LoadTeam()
    {
        using var data = File.Exists(TeamPath) ? File.OpenRead(TeamPath) : null;
        var profiles = data is null ? [] : JsonSerializer.Deserialize<TeamProfile[]>(data, JsonOptions) ?? [];
        var managed = access.Members.Where(member => !member.Account.IsSuperAdmin).GroupBy(member => member.Account.PersonId).Select(group =>
        {
            var member = group.FirstOrDefault(item => !item.Removed && item.Account.Role == DemoRole.Designer) ?? group.First();
            var account = member.Account;
            var role = group.Aggregate((TeamRole)0, (roles, entry) => roles | ProfileRole(entry.Account.Role));
            if (account.Can(P.Work)) role |= TeamRole.Design;
            if (account.Can(P.SubmitCreative)) role |= TeamRole.Creative;
            if (account.Can(P.ReviewCreative) && !account.Can(P.Projects)) role |= TeamRole.Reviewer;
            string? key = account.Can(P.Work) || account.Role == DemoRole.Designer ? account.Name : null;
            var profile = profiles.FirstOrDefault(item => item.Id == account.PersonId)
                ?? new TeamProfile(account.PersonId, account.Name, key, account.Email, role, Department: role.ToString());
            return profile with { Roles = profile.Roles | role, DesignKey = key ?? profile.DesignKey,
                Active = !member.Removed && (account.Role == DemoRole.Admin || profile.Active) };
        }).ToArray();
        Team = managed.Concat(profiles.Where(profile => profile.Id is not (DemoAccount.DeveloperId or DemoAccount.LegacyDeveloperId
                or "person-accounting" or "person-mariam" or "person-nour" or "person-omar" or "person-reviewer") && managed.All(person => person.Id != profile.Id))
                .Select(profile => profile with { Active = false }))
            .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal TeamProfile? ProfileForDesignKey(string key) => Team.FirstOrDefault(person => person.DesignKey == key);
    internal string DesignPersonId(string key) => ProfileForDesignKey(key)?.Id ?? DemoAccount.DesignerId(key);
    internal bool IsActiveDesigner(string key) => ProfileForDesignKey(key) is { Active: true } person && person.Roles.HasFlag(TeamRole.Design);
    internal string PersonName(string? id) => Team.FirstOrDefault(person => person.Id == id)?.Name ?? DemoAccount.PersonName(id);

    internal bool CanSelectPerson(string id, TeamRole role) => Team.Any(person => person.Id == id && person.Active && person.Roles.HasFlag(role));

    internal DemoPerson[] RoutingChoices(TeamRole role, IEnumerable<string> keep) =>
        Team.Where(person => keep.Contains(person.Id) || person.Active && person.Roles.HasFlag(role))
            .Select(person => new DemoPerson(person.Id, person.Label)).ToArray();

    internal DemoPerson[] DesignChoices(IEnumerable<string> keep) =>
        Team.Where(person => person.DesignKey is string key && (keep.Contains(key) || person.Active && person.Roles.HasFlag(TeamRole.Design)))
            .Select(person => new DemoPerson(person.DesignKey!, person.Label)).ToArray();

    internal static IEnumerable<string> AssignedDesignNames(Project? project) =>
        project?.Lead is string lead ? (project.Contributors ?? []).Prepend(lead) : project?.Contributors ?? [];

    internal TeamProfile SaveProfile(TeamProfile input, DemoAccount actor)
    {
        actor.Require(P.EditTeam);
        ProtectDeveloper(input.Id);
        var existing = Team.FirstOrDefault(profile => profile.Id == input.Id);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Roles == 0)
            throw new ArgumentException("Enter a name and select at least one role.");
        var id = existing?.Id ?? $"person-{Guid.NewGuid():N}";
        var key = existing?.DesignKey;
        if (key is null && input.Roles.HasFlag(TeamRole.Design))
        {
            key = input.Name.Trim();
            if (Team.Any(person => string.Equals(person.DesignKey, key, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Use a distinct name for this designer.");
        }
        var saved = input with { Id = id, Name = input.Name.Trim(), DesignKey = key, Leave = existing?.Leave ?? [],
            LeaveRequests = existing?.LeaveRequests ?? [] };
        SaveTeam(saved);
        return saved;
    }

    internal void SaveLeave(string personId, Guid? leaveId, DateOnly from, DateOnly through, string note, DemoAccount actor)
    {
        actor.Require(P.ApproveLeave);
        ProtectDeveloper(personId);
        var person = Team.FirstOrDefault(item => item.Id == personId) ?? throw new ArgumentException("Select a team member.");
        if (through < from)
            throw new ArgumentException("The last day of leave must be on or after the first day.");
        var entry = new TeamLeave(leaveId ?? Guid.NewGuid(), from, through, note.Trim());
        SaveTeam(person with { Leave = [.. (person.Leave ?? []).Where(item => item.Id != entry.Id), entry] });
    }

    internal void RemoveLeave(string personId, Guid leaveId, DemoAccount actor)
    {
        actor.Require(P.ApproveLeave);
        ProtectDeveloper(personId);
        var person = Team.FirstOrDefault(item => item.Id == personId) ?? throw new ArgumentException("Select a team member.");
        SaveTeam(person with { Leave = (person.Leave ?? []).Where(item => item.Id != leaveId).ToArray() });
    }

    private void SaveTeam(TeamProfile saved, [System.Runtime.CompilerServices.CallerMemberName] string action = "")
    {
        var profiles = Team.Where(person => person.Id != saved.Id).Append(saved)
            .OrderBy(person => person.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        WriteData(TeamPath, profiles);
        if (action is not (nameof(SetAccess) or nameof(EditMember))) Audit($"{ActionLabel(action)} · {saved.Name}",
            changes: Changes(Team.FirstOrDefault(item => item.Id == saved.Id), saved));
        LoadTeam();
    }

    private static void RequireTeamAdmin(DemoAccount actor)
    {
        if (actor.Role != DemoRole.Admin)
            throw new ArgumentException("Only the admin can change team records or estimates.");
    }
}
