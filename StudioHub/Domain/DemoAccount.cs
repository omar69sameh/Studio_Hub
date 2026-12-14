namespace StudioHub;

internal enum DemoRole
{
    Admin,
    Designer,
    Accountant,
    Creative,
    Reviewer
}

public sealed record DemoPerson(string Id, string Name);

internal sealed record DemoAccount(string Email, string Name, DemoRole Role, string PersonId)
{
    internal const string AdminId = "person-ziad";
    internal static readonly DemoPerson[] CreativeTeam = [new("person-harhash", "Harhash"), new("person-mariam", "Mariam")];
    internal static readonly DemoPerson[] HandoffReviewers = [new("person-reviewer", "Sample reviewer")];

    internal static IReadOnlyList<DemoAccount> Examples { get; } =
    [
        new("admin@studiohub.example", "Ziad", DemoRole.Admin, AdminId),
        new("designer@studiohub.example", "Mariam", DemoRole.Designer, "person-mariam"),
        new("accountant@studiohub.example", "Accounting", DemoRole.Accountant, "person-accounting"),
        new("creative@studiohub.example", "Harhash", DemoRole.Creative, "person-harhash"),
        new("creative.mariam@studiohub.example", "Mariam", DemoRole.Creative, "person-mariam"),
        new("reviewer@studiohub.example", "Sample reviewer", DemoRole.Reviewer, "person-reviewer")
    ];

    public string RoleLabel => Role.ToString();

    internal static string DesignerId(string name) => name switch
    {
        "Mariam" => "person-mariam", "Omar" => "person-omar", "Nour" => "person-nour", _ => name
    };

    internal static string PersonName(string? id) => id is null ? "—"
        : Examples.FirstOrDefault(account => account.PersonId == id)?.Name
          ?? CreativeTeam.FirstOrDefault(person => person.Id == id)?.Name
          ?? DemoStore.Designers.FirstOrDefault(name => DesignerId(name) == id) ?? id;

    internal static DemoAccount? Find(string email) =>
        Examples.FirstOrDefault(account => string.Equals(account.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));
}
