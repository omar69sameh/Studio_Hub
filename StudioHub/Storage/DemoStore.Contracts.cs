using System.IO;
using System.Text.Json;

namespace StudioHub;

public sealed record AgencyContract(Guid Id, string Agency, string Name, bool Archived = false)
{
    public string Label => $"{Agency} · {Name}{(Archived ? " (archived)" : "")}";
}

internal sealed partial class DemoStore
{
    private string ContractsPath => filePath + ".contracts.json";
    private AgencyContract[]? contracts;

    internal IReadOnlyList<AgencyContract> Contracts
    {
        get
        {
            if (contracts is not null) return contracts;
            if (!File.Exists(ContractsPath)) return contracts = [];
            using var file = File.OpenRead(ContractsPath);
            return contracts = JsonSerializer.Deserialize<AgencyContract[]>(file, JsonOptions) ?? [];
        }
    }

    private void SaveContracts(AgencyContract[] updated, [System.Runtime.CompilerServices.CallerMemberName] string action = "")
    {
        WriteData(ContractsPath, updated);
        Audit(ActionLabel(action), changes: Changes(Contracts, updated, "Contract"));
        contracts = updated;
    }

    private static void RequireContractAdmin(DemoAccount actor)
    {
        if (!actor.Can(P.Contracts))
            throw new ArgumentException("Only Admin can manage contracts.");
    }

    private static bool SameAgency(string first, string second) =>
        CanonicalAgency(first).Equals(CanonicalAgency(second), StringComparison.OrdinalIgnoreCase);

    internal void SaveContract(DemoAccount actor, Guid? id, string agency, string name, bool archived = false)
    {
        RequireContractAdmin(actor);
        agency = agency.Trim();
        name = name.Trim();
        if (agency.Length == 0 || name.Length == 0)
            throw new ArgumentException("Enter an agency and a contract name or reference.");
        var current = id is Guid existing ? FindContract(existing) : null;
        if (current is not null && !SameAgency(current.Agency, agency) && Projects.Any(project => project.ContractId == id))
            throw new ArgumentException("This contract has linked projects. Create a separate contract for a different agency.");
        if (Contracts.Any(contract => contract.Id != id && SameAgency(contract.Agency, agency) &&
            contract.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("This agency already has a contract with that name. You can edit or restore it.");
        var updated = new AgencyContract(id ?? Guid.NewGuid(), agency, name, archived);
        SaveContracts(current is null ? [.. Contracts, updated] :
            Contracts.Select(contract => contract.Id == id ? updated : contract).ToArray());
    }

    internal void DeleteContract(DemoAccount actor, Guid id)
    {
        RequireContractAdmin(actor);
        var contract = FindContract(id);
        SaveContracts(Projects.Any(project => project.ContractId == id)
            ? Contracts.Select(item => item.Id == id ? contract with { Archived = true } : item).ToArray()
            : Contracts.Where(item => item.Id != id).ToArray());
    }

    private AgencyContract FindContract(Guid id) => Contracts.FirstOrDefault(contract => contract.Id == id)
        ?? throw new ArgumentException("This contract is unavailable.");

    private void ValidateContract(Guid? id, string client)
    {
        if (id is not Guid contractId) return;
        var contract = FindContract(contractId);
        if (contract.Archived || !SameAgency(contract.Agency, client))
            throw new ArgumentException("Choose an active contract for this project's agency.");
    }

    internal void SetProjectContracts(DemoAccount actor, IEnumerable<string> projectIds, Guid contractId)
    {
        RequireContractAdmin(actor);
        var ids = projectIds.ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0)
            throw new ArgumentException("Select at least one project.");
        var contract = FindContract(contractId);
        var selected = Projects.Where(project => ids.Contains(project.Id)).ToArray();
        if (selected.Length != ids.Count)
            throw new ArgumentException("One or more selected projects are unavailable.");
        if (contract.Archived || selected.Any(project => !SameAgency(project.Client, contract.Agency)))
            throw new ArgumentException("Select an active contract for the agency of all selected projects.");

        Save(Projects.Select(project => ids.Contains(project.Id)
            ? project with { ContractId = contractId } : project).ToArray());
    }

    internal void SetProjectContract(DemoAccount actor, string projectId, Guid? contractId)
    {
        RequireContractAdmin(actor);
        var project = FinanceProject(projectId);
        if (contractId == project.ContractId) return;
        ValidateContract(contractId, project.Client);
        Replace(project with { ContractId = contractId });
    }
}
