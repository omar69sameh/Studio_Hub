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

    public string RoleLabel => Role.ToString();

    internal static string DesignerId(string name) => name switch
    {
        "Mariam" => "person-mariam", "Omar" => "person-omar", "Nour" => "person-nour", _ => name
    };

    internal static string PersonName(string? id) => id switch
    {
        null => "—",
        "person-ziad" => "Ziad",
        "person-rashidi" => "Rashidi",
        "person-harhash" => "Harhash",
        "person-hossny" => "Hossny",
        "person-accounting" => "Accounting",
        "person-reviewer" => "Sample reviewer",
        _ when id.StartsWith("person-", StringComparison.Ordinal) && id.Length is > 7 and < 24 =>
            char.ToUpperInvariant(id[7]) + id[8..],
        _ => id
    };
}
