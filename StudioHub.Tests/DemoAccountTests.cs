using Xunit;

namespace StudioHub.Tests;

public class DemoAccountTests
{
    [Theory]
    [InlineData("admin@studiohub.example", "Admin", "Ziad")]
    [InlineData("  DESIGNER@STUDIOHUB.EXAMPLE ", "Designer", "Mariam")]
    [InlineData("accountant@studiohub.example", "Accountant", "Accounting")]
    [InlineData("creative@studiohub.example", "Creative", "Harhash")]
    [InlineData("reviewer@studiohub.example", "Reviewer", "Sample reviewer")]
    public void Find_MatchesSampleEmailsCaseInsensitively(string email, string expectedRole, string expectedName)
    {
        var account = DemoAccount.Find(email);

        Assert.NotNull(account);
        Assert.Equal(expectedRole, account!.RoleLabel);
        Assert.Equal(expectedName, account.Name);
    }

    [Fact]
    public void Find_ReturnsNullForUnknownEmail()
    {
        Assert.Null(DemoAccount.Find("unknown@studiohub.example"));
    }
}
