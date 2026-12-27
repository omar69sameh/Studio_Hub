using System.IO;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;

namespace StudioHub;

internal sealed record MemberAccess(DemoAccount Account, string Salt, string PasswordHash, bool Removed = false, bool MustChangePassword = false, int EmployeeNumber = 0, bool Suspended = false);
internal sealed record TeamLeader(string PersonId, string[] MemberIds);
internal sealed record TeamAccess(MemberAccess[] Members, TeamLeader[] Leaders, bool StudioReportsMigrated = false);

internal sealed partial class DemoStore
{
    private const int PasswordIterations = 600_000;
    private string AccessPath => filePath + ".accounts.json";
    private TeamAccess access = new([], []);

#if !BRIEFCASE_STUDIO
    // Only new standalone sample workspaces use this process-local credential.
    internal static class LocalSeed
    {
        internal static readonly string Password = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        internal static readonly MemberAccess[] Members =
        [
            CreateCredential(new("bassel@studiohub.example", "Bassel", DemoRole.Designer, "person-bassel"), LocalSeed.Password),
            CreateCredential(new("bassem@studiohub.example", "Bassem", DemoRole.Designer, "person-bassem"), LocalSeed.Password),
            CreateCredential(new("ruba@studiohub.example", "Ruba", DemoRole.Designer, "person-ruba"), LocalSeed.Password),
            CreateCredential(new("aliaa@studiohub.example", "Aliaa", DemoRole.Designer, "person-aliaa"), LocalSeed.Password),
            CreateCredential(new("domdom@studiohub.example", "Domdom", DemoRole.Designer, "person-domdom"), LocalSeed.Password),
            CreateCredential(new("harhash@studiohub.example", "Harhash", DemoRole.Creative, "person-harhash"), LocalSeed.Password),
            CreateCredential(new("hossny@studiohub.example", "Hossny", DemoRole.Accountant, "person-hossny"), LocalSeed.Password),
            CreateCredential(new("ziad@studiohub.example", "Ziad", DemoRole.Admin, "person-ziad"), LocalSeed.Password),
            CreateCredential(new("rashidi@studiohub.example", "Rashidi", DemoRole.Admin, "person-rashidi"), LocalSeed.Password)
        ];
    }
    internal bool CreatedLocalAccounts { get; private set; }
#endif
    internal IReadOnlyList<DemoAccount> Accounts => AllAccounts.Where(account => !account.IsSuperAdmin).ToArray();
    private IReadOnlyList<DemoAccount> AllAccounts => access.Members.Where(member => !member.Removed)
        .Select(member => member.Account).OrderBy(member => member.Name).ToArray();

    private void LoadAccess()
    {
        if (File.Exists(AccessPath))
        {
            access = JsonSerializer.Deserialize<TeamAccess>(File.ReadAllText(AccessPath), JsonOptions)
                ?? throw new InvalidDataException("The account file is empty.");
            // Upgrade the existing studio accountant once. Later developer overrides remain authoritative.
            if (!access.StudioReportsMigrated)
            {
                SaveAccess(access with { Members = access.Members.Select(m =>
                    !m.Removed && m.Account is { Role: DemoRole.Accountant, PersonId: "person-hossny", CustomPermissions: P permissions }
                        && permissions.HasFlag(P.FinanceReports)
                        ? m with { Account = m.Account with { CustomPermissions = permissions | P.Reports } }
                        : m).ToArray() });
            }
            if (access.Members.Any(m => m.Account.PersonId == DemoAccount.LegacyDeveloperId ||
                m.Account.PersonId == DemoAccount.DeveloperId && m.Account.Role == DemoRole.Admin))
            {
                SaveAccess(access with { Members = access.Members.Select(m => m.Account.PersonId is DemoAccount.DeveloperId or DemoAccount.LegacyDeveloperId
                    ? m with { Account = m.Account with { PersonId = DemoAccount.DeveloperId, Role = DemoRole.Developer, FinanceViewer = false } } : m).ToArray() });
                Audit("Developer account separated from studio roles");
            }
            if (access.Members.Any(item => item.EmployeeNumber == 0)) SaveAccess(access);
            return;
        }

#if BRIEFCASE_STUDIO
        throw new IOException("Studio sign-in is required.");
#else
        CreatedLocalAccounts = true;
        SaveAccess(new(LocalSeed.Members,
            [new("person-bassem", ["person-aliaa"]), new("person-ruba", ["person-domdom"])]));
#endif
    }

    private void SaveAccess(TeamAccess updated)
    {
        // Assign once per person, including retired numbers so they are never reused.
        var numbers = access.Members.Concat(updated.Members).Where(item => item.EmployeeNumber > 0)
            .GroupBy(item => item.Account.PersonId).ToDictionary(group => group.Key, group => group.First().EmployeeNumber);
        int next = numbers.Values.DefaultIfEmpty().Max();
        updated = updated with { StudioReportsMigrated = true, Members = updated.Members.Select(item =>
        {
            if (!numbers.TryGetValue(item.Account.PersonId, out int number))
                numbers[item.Account.PersonId] = number = ++next;
            return item with { EmployeeNumber = number };
        }).ToArray() };
        WriteData(AccessPath, updated);
        access = updated;

    }

    internal string EmployeeId(string personId) =>
        $"EMP-{access.Members.First(item => item.Account.PersonId == personId).EmployeeNumber:D3}";

    private static byte[] HashPassword(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32);

    internal static MemberAccess CreateCredential(DemoAccount account, string password)
    {
        if (password.Length is < 8 or > 128 || string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Enter a password with 8 to 128 characters.");
        var salt = RandomNumberGenerator.GetBytes(16);
        return new(account, Convert.ToBase64String(salt), Convert.ToBase64String(HashPassword(password, salt)));
    }

    internal DemoAccount? Authenticate(string email, string password)
    {
        if (password.Length > 128) return null;
        var member = access.Members.FirstOrDefault(item => !item.Removed &&
            item.Account.Email.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase));
        var credential = member ?? access.Members.FirstOrDefault();
        if(credential==null)return null;
        var digest = HashPassword(password, Convert.FromBase64String(credential.Salt));
        bool matches = CryptographicOperations.FixedTimeEquals(digest, Convert.FromBase64String(credential.PasswordHash));
        var result = matches && member?.Suspended == false ? member.Account : null;
        Audit(result is null ? "Authentication failed" : "Authenticated", result?.PersonId);
        return result;
    }

    private void RequireAccessAdmin(DemoAccount actor)
    {
        if (!actor.Can(P.Agencies) || !Accounts.Contains(actor))
            throw new ArgumentException("Agency management is unavailable.");
    }

    internal void AddAccount(DemoAccount actor, string name, string email, DemoRole role, string password)
    {
        RequireDeveloper(actor);
        if (!Enum.IsDefined(role) || role == DemoRole.Developer) throw new ArgumentException("Select a studio role.");
        name = name.Trim();
        email = email.Trim();
        if (name.Length == 0 || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw new ArgumentException("Enter a name and a valid email address.");
        if (AllAccounts.Any(member => member.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("That email already has an account.");
        if (role == DemoRole.Designer && Team.Any(person => string.Equals(person.DesignKey, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Use a distinct designer name so assignments stay with the correct person.");
        var credential = CreateCredential(new(email, name, role, $"person-{Guid.NewGuid():N}"), password);
        SaveAccess(access with { Members = [.. access.Members, credential] });
        LoadTeam();
        Audit($"Account created for {name} ({role})", actor.PersonId, Changes(null, credential.Account));
    }

    internal void EditMember(DemoAccount actor, string id, string name, string email)
    {
        RequireDeveloper(actor);
        ProtectDeveloper(id);
        var member = Accounts.SingleOrDefault(item => item.PersonId == id)
            ?? throw new ArgumentException("Select an active member.");
        var profile = Team.Single(item => item.Id == id);
        name = name.Trim();
        email = email.Trim();
        if (name.Length == 0 || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw new ArgumentException("Enter a name and a valid email address.");
        if (AllAccounts.Any(item => item.PersonId != id && item.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("That email already has an account.");
        // Keep the original designer key for assignments and historical submissions.
        var updated = member with { Email = email };
        var revised = profile with { Name = name, Contact = profile.Contact == member.Email ? email : profile.Contact };
        var previous = access;
        SaveAccess(access with { Members = access.Members.Select(item => item.Account == member
            ? item with { Account = updated } : item).ToArray() });
        try { SaveTeam(revised); }
        catch { SaveAccess(previous); throw; }
        Audit($"Member updated · {name}", actor.PersonId, [.. Changes(member, updated), .. Changes(profile, revised)]);
    }

    internal void RemoveAccount(DemoAccount actor, string id)
    {
        RequireDeveloper(actor);
        ProtectDeveloper(id);
        if (actor.PersonId == id)
            throw new ArgumentException("You cannot delete the account you are signed in with.");
        if (Accounts.All(member => member.PersonId != id))
            throw new ArgumentException("Select an active member.");
        var members = access.Members.Select(item => item.Account.PersonId == id ? item with { Removed = true, Salt = "", PasswordHash = "" } : item).ToArray();
        var leaders = access.Leaders.Where(leader => leader.PersonId != id)
            .Select(leader => leader with { MemberIds = leader.MemberIds.Where(member => member != id).ToArray() }).ToArray();
        var details = Changes(Accounts.Single(member => member.PersonId == id), null);
        var links = Changes(access.Leaders, leaders, "Leadership");
        SaveAccess(new(members, leaders));
        Audit($"Account removed for {PersonName(id)}", actor.PersonId, [.. details, .. links]);
        LoadTeam();
    }

    internal void ResetPassword(DemoAccount actor, string id, string password)
    {
        RequireDeveloper(actor);
        ProtectDeveloper(id);
        SavePassword(id, password, preserveRequirement: true);
        Audit($"Password reset for {PersonName(id)}", actor.PersonId);
    }

    internal void ChangePassword(DemoAccount actor, string current, string replacement)
    {
        if(remote!=null)
        {
            Send(c=>c.ChangePassword(current,replacement));
            return;
        }
        if (Authenticate(actor.Email, current) != actor)
            throw new ArgumentException("The current password is incorrect.");
        if ((actor.IsSuperAdmin || NeedsPasswordChange(actor)) && (replacement == current || replacement.Length < 12))
            throw new ArgumentException("Choose a different password of at least 12 characters.");
        SavePassword(actor.PersonId, replacement);
        Audit("Password changed", actor.PersonId);
    }

    private void SavePassword(string id, string password, bool preserveRequirement = false)
    {
        var account = AllAccounts.FirstOrDefault(item => item.PersonId == id) ?? throw new ArgumentException("Select an active member.");
        var credential = CreateCredential(account, password);
        SaveAccess(access with { Members = access.Members.Select(item => item.Account.PersonId == id ? credential with { Suspended = item.Suspended, MustChangePassword = preserveRequirement && item.MustChangePassword } : item).ToArray() });
    }

    internal bool IsTeamLeader(DemoAccount actor) => actor.Can(P.RequestCheckups) && Accounts.Contains(actor)
        && access.Leaders.Any(leader => leader.PersonId == actor.PersonId);

    internal DemoAccount[] DirectReports(DemoAccount actor)
    {
        var leader = IsTeamLeader(actor) ? access.Leaders.First(item => item.PersonId == actor.PersonId) : null;
        return leader is null ? [] : Accounts.Where(member => leader.MemberIds.Contains(member.PersonId)).ToArray();
    }

    internal ScheduledCheckup RequestTeamCheckup(DemoAccount leader, string memberId, string projectId,
        string title, DateOnly due, string expected, TimeOnly? time = null)
    {
        var member = DirectReports(leader).FirstOrDefault(item => item.PersonId == memberId);
        if (member is null || !CanSelectPerson(memberId, TeamRole.Design))
            throw new ArgumentException("Choose an active designer you lead.");
        var project = Projects.FirstOrDefault(item => item.Id == projectId && item.DeliveredOn is null &&
            item.IsDesignAvailableTo(member.Name));
        if (project is null)
            throw new ArgumentException("Choose an open design project assigned to that team member.");
        if (due < CairoToday())
            throw new ArgumentException("Choose a checkpoint due date of today or later.");
        return SaveCheckpoint(project.Id, null, title, member.Name, due, expected, leader.PersonId, time);
    }

    internal TeamLeader? LeadershipFor(string personId) => access.Leaders.FirstOrDefault(item => item.PersonId == personId);
    internal TeamLeader? SupervisorOf(string personId) => access.Leaders.FirstOrDefault(item => item.MemberIds.Contains(personId));

    internal void SetTeamLeader(DemoAccount actor, string id, IEnumerable<string>? reports)
    {
        RequireDeveloper(actor);
        if (Accounts.All(member => member.PersonId != id || member.Role != DemoRole.Designer))
            throw new ArgumentException("Choose an active designer as team leader.");
        var leaders = access.Leaders.Where(leader => leader.PersonId != id).ToArray();
        if (reports is not null)
        {
            string[] members = reports.Distinct().ToArray();
            var designers = Accounts.Where(member => member.Role == DemoRole.Designer).Select(member => member.PersonId).ToHashSet();
            if (members.Any(member => member == id || !designers.Contains(member)))
                throw new ArgumentException("Choose active designers other than the team leader.");
            if (leaders.Any(leader => leader.MemberIds.Intersect(members).Any()))
                throw new ArgumentException("Remove a designer from their current leader before reassigning them.");

            var pending = new Stack<string>(members);
            var seen = new HashSet<string>();
            while (pending.TryPop(out string? member))
            {
                if (member == id)
                    throw new ArgumentException("That assignment would create a reporting loop.");
                if (seen.Add(member) && leaders.FirstOrDefault(leader => leader.PersonId == member) is { } downstream)
                    foreach (var report in downstream.MemberIds)
                        pending.Push(report);
            }
            leaders = [.. leaders, new(id, members)];
        }

        var changes = Changes(LeadershipFor(id), leaders.FirstOrDefault(leader => leader.PersonId == id));
        SaveAccess(access with { Leaders = leaders });
        Audit($"Team leadership updated for {PersonName(id)}", actor.PersonId, changes);
    }
}
