using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudioHub;

internal sealed record ActivityEntry(DateTimeOffset At, string ActorId, string Actor, string Action, FieldChange[]? Changes = null, string? Email = null, string? Device = null)
{
    public string AccountLabel => Email is null ? Actor : $"{Actor} · {Email}";
    public string DetailLabel => Changes is { Length: > 0 } ? Changes.Length == 1 ? "1 field" : $"{Changes.Length} fields" : "Event";
    public string Time => DemoStore.InCairo(At).ToString("h:mm:ss tt", CultureInfo.InvariantCulture);
}

internal sealed partial class DemoStore
{
    private static readonly JsonSerializerOptions ActivityJson = new() { IgnoreReadOnlyProperties = true };
    private string? sessionId;
    private string DailyPath(DateOnly day) => filePath + ".activity-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl";
    internal string? ActivityWarning { get; private set; }

    private void RequireSession(P permission)
    {
        if (sessionId == null) return; // offline maintenance and fixture creation
        var current = AllAccounts.FirstOrDefault(member => member.PersonId == sessionId)
            ?? throw new ArgumentException("Sign in again.");
        current.Require(permission);
    }

    internal void BeginSession(DemoAccount actor)
    {
        if (!AllAccounts.Contains(actor) || Suspended(actor.PersonId) || NeedsPasswordChange(actor)) throw new ArgumentException("Sign in first.");
        sessionId = actor.PersonId;
        Audit("Signed in");
    }

    internal void EndSession()
    {
        if (sessionId is null) return;
        Audit("Session ended");
        sessionId = null;
    }

    private static string ActionLabel(string action) => action switch
    {
        "Create" => "Project created",
        "Assign" => "Design assignment saved",
        "UpdateAccounting" => "Accounting figures saved",
        "SaveProfile" => "Profile updated",
        _ => Regex.Replace(action, "(?<=[a-z])([A-Z])", match => " " + match.Value.ToLowerInvariant())
    };

    private string ActivityName(string id) => id == "system" ? "System" :
        Team?.FirstOrDefault(person => person.Id == id)?.Name ??
        access.Members.FirstOrDefault(member => member.Account.PersonId == id)?.Account.Name ?? id;

    private void Audit(string message, string? actor = null, FieldChange[]? changes = null)
    {
        var now = InCairo(DateTimeOffset.UtcNow);
        var id = actor ?? sessionId ?? "system";
        var entry = new ActivityEntry(now, id, ActivityName(id), message, changes,
            access.Members.FirstOrDefault(item => item.Account.PersonId == id)?.Account.Email, Environment.MachineName);
        try
        {
            File.AppendAllText(DailyPath(DateOnly.FromDateTime(now.DateTime)), JsonSerializer.Serialize(entry, ActivityJson) + Environment.NewLine);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ActivityWarning = "Some activity could not be recorded. " + error.Message;
        }
    }

    internal ActivityEntry[] ActivityFor(DemoAccount actor, DateOnly day)
    {
        RequireDeveloper(actor);
        var events = new List<ActivityEntry>();
        var path = DailyPath(day);
        if (File.Exists(path))
            foreach (var line in File.ReadLines(path))
            {
                try
                {
                    if (JsonSerializer.Deserialize<ActivityEntry>(line) is { ActorId: not null, Actor: not null, Action: not null } entry)
                        events.Add(entry);
                }
                catch (JsonException) { ActivityWarning = "An incomplete activity record was skipped."; }
            }

        // Include older Studio Hub log entries without rewriting them.
        foreach (var legacy in new[] { LogPath + ".previous", LogPath }.Where(File.Exists))
            foreach (var line in File.ReadLines(legacy))
            {
                var parts = line.Split("  ", 3, StringSplitOptions.None);
                if (parts.Length == 3 && DateTimeOffset.TryParseExact(parts[0], "yyyy-MM-dd HH:mm:ss zzz",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && DateOnly.FromDateTime(InCairo(at).DateTime) == day)
                    events.Add(new(at, parts[1], ActivityName(parts[1]), parts[2]));
            }
        return events.Select(row => row.ActorId == DemoAccount.LegacyDeveloperId
            ? row with { ActorId = DemoAccount.DeveloperId, Actor = actor.Name } : row)
            .OrderByDescending(row => row.At).ToArray();
    }
}
