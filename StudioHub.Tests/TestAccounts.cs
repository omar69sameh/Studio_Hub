using System.IO;
using System.Text.Json;

namespace StudioHub;

internal static class TestAccounts
{
    internal static readonly string Password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    private static readonly DemoAccount[] Members =
    [
        new("admin@studiohub.example", "Ziad", DemoRole.Admin, "person-ziad"),
        new("designer@studiohub.example", "Mariam", DemoRole.Designer, "person-mariam"),
        new("accountant@studiohub.example", "Accounting", DemoRole.Accountant, "person-accounting"),
        new("creative@studiohub.example", "Harhash", DemoRole.Creative, "person-harhash"),
        new("creative.mariam@studiohub.example", "Mariam", DemoRole.Creative, "person-mariam"),
        new("reviewer@studiohub.example", "Sample reviewer", DemoRole.Reviewer, "person-reviewer"),
        new("omar@studiohub.example", "Omar", DemoRole.Designer, "person-omar"),
        new("nour@studiohub.example", "Nour", DemoRole.Designer, "person-nour")
    ];

    private static readonly MemberAccess[] Credentials = Members
        .Select(member => DemoStore.CreateCredential(member, Password)).ToArray();

    internal static DemoAccount Find(string email) => Credentials.Single(member =>
        member.Account.Email.Equals(email, StringComparison.OrdinalIgnoreCase)).Account;

    internal static void Seed(string filePath)
    {
        string path = filePath + ".accounts.json";
        if (!File.Exists(path))
            File.WriteAllText(path, JsonSerializer.Serialize(new TeamAccess(Credentials, [])));
    }

    internal static DemoStore Open(string filePath)
    {
        Seed(filePath);
        return new DemoStore(filePath);
    }
}
