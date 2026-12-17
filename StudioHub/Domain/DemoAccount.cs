namespace StudioHub;

internal enum DemoRole
{
    Admin,
    Designer,
    Accountant,
    Creative,
    Reviewer,
    Developer
}

public sealed record DemoPerson(string Id, string Name);

internal sealed record DemoAccount(string Email, string Name, DemoRole Role, string PersonId)
{
    internal const string AdminId = "person-ziad";

    internal const string DeveloperId = "app-developer";
    internal const string LegacyDeveloperId = "studio-owner";
    public bool IsSuperAdmin => Role == DemoRole.Developer && PersonId == DeveloperId;
    public bool FinanceViewer { get; init; }
    public P? CustomPermissions { get; init; }
    internal P EffectivePermissions => IsSuperAdmin ? P.None : CustomPermissions ??
        (Permissions.Defaults(Role) | (FinanceViewer && Role == DemoRole.Admin ? P.Finance | P.FinanceReports | P.FinanceExport : P.None));
    internal bool Can(P permission) => (EffectivePermissions & permission) == permission;
    internal void Require(P permission)
    {
        if (!Can(permission)) throw new ArgumentException("You do not have permission for this action.");
    }
    public bool CanViewFinance => Can(P.Finance);
    public string RoleLabel => IsSuperAdmin ? "Developer" : Role.ToString();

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
