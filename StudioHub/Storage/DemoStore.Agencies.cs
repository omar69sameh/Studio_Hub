using System.IO;
using System.Text.Json;

namespace StudioHub;

internal sealed partial class DemoStore
{
    private static readonly string[] StarterAgencies = ["BigBuzz", "Target", "Cubes", "Deal", "TEB"];
    private string AgenciesPath => filePath + ".agencies.json";
    private sealed record AgencyDirectory(string[] Names);
    private string[]? agencies;

    private string[] ReadAgencies()
    {
        if (!File.Exists(AgenciesPath)) return StarterAgencies;
        using var file = File.OpenRead(AgenciesPath);
        using var document = JsonDocument.Parse(file);
        var root = document.RootElement;
        // Legacy files contained only additions to the default list.
        if (root.ValueKind == JsonValueKind.Array)
            return [.. StarterAgencies, .. (root.Deserialize<string[]>(JsonOptions) ?? [])];
        return root.Deserialize<AgencyDirectory>(JsonOptions)?.Names
            ?? throw new InvalidDataException("The agency list is missing.");
    }

    internal string[] AgencyChoices() => (agencies ??= ReadAgencies())
        .Select(CanonicalAgency)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal void AddAgency(DemoAccount actor, string name)
    {
        if (!actor.Can(P.Agencies))
            throw new ArgumentException("Only Admin can add an agency.");
        name = CanonicalAgency(name);
        if (name.Length == 0)
            throw new ArgumentException("Enter an agency name.");
        if (AgencyChoices().Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("This agency is already in the list.");
        SaveAgencies([.. AgencyChoices(), name]);
    }

    internal void DeleteAgency(DemoAccount actor, string name)
    {
        RequireAccessAdmin(actor);
        var current = AgencyChoices();
        var updated = current.Where(item => !item.Equals(CanonicalAgency(name), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (updated.Length == current.Length)
            throw new ArgumentException("Select an agency.");
        SaveAgencies(updated);
    }

    private void SaveAgencies(string[] updated, [System.Runtime.CompilerServices.CallerMemberName] string action = "")
    {
        WriteData(AgenciesPath, new AgencyDirectory(updated));
        var previous = AgencyChoices();
        var added = updated.Except(previous).SingleOrDefault();
        var deleted = previous.Except(updated).SingleOrDefault();
        agencies = updated;
        Audit($"{ActionLabel(action)} · {added ?? deleted}", changes: [new("Agency", deleted, added)]);
    }

    private static string CanonicalAgency(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.Equals("Big Buzz", StringComparison.OrdinalIgnoreCase))
            return StarterAgencies[0];
        return StarterAgencies.FirstOrDefault(agency => agency.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    private Project ApplyAgencyRouting(Project project, string actorId)
    {
        if (project.Client is not ("Cubes" or "TEB") || !AgencyChoices().Contains(project.Client))
            return project;

        var preferred = AdviserRules.FirstOrDefault(rule => rule.Enabled && !rule.FreelanceOnly &&
            rule.Route == ProductionRoute.CreativeFirst &&
            rule.Agency.Equals(project.Client, StringComparison.OrdinalIgnoreCase) &&
            rule.PreferredCreativeId is not null)?.PreferredCreativeId;
        string? lead = preferred ?? "person-harhash";
        if (!CanSelectPerson(lead, TeamRole.Creative))
            lead = null;
        var routing = new CreativeRouting(ProductionRoute.CreativeFirst, lead, [], null, []);
        return ApplyCreativeRouting(project, routing, actorId, DateTimeOffset.UtcNow);
    }
}
