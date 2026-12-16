using System.IO;
using System.Text.Json;

namespace StudioHub;

internal sealed partial class DemoStore
{
    private static readonly string[] StarterAgencies = ["BigBuzz", "Target", "Cubes", "Deal", "TEB"];
    private string AgenciesPath => filePath + ".agencies.json";
    private string[]? addedAgencies;

    private string[] AddedAgencies
    {
        get
        {
            if (addedAgencies is not null) return addedAgencies;
            if (!File.Exists(AgenciesPath)) return addedAgencies = [];
            using var file = File.OpenRead(AgenciesPath);
            return addedAgencies = JsonSerializer.Deserialize<string[]>(file, JsonOptions) ?? [];
        }
    }

    internal string[] AgencyChoices() => StarterAgencies.Concat(AddedAgencies)
        .Select(CanonicalAgency)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal void AddAgency(DemoAccount actor, string name)
    {
        if (actor.Role != DemoRole.Admin)
            throw new ArgumentException("Only Admin can add an agency.");
        name = CanonicalAgency(name);
        if (name.Length == 0)
            throw new ArgumentException("Enter an agency name.");
        if (AgencyChoices().Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("This agency is already in the list.");
        string[] updated = [.. AddedAgencies, name];
        WriteData(AgenciesPath, updated);
        addedAgencies = updated;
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
        if (project.Client is not ("Cubes" or "TEB"))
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
