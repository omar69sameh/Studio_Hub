using Xunit;

namespace StudioHub.Tests;

public class BriefDeadlineTests
{
    [Theory]
    [InlineData("Final delivery date: 2026-06-15", 2026, 6, 15)]
    [InlineData("Submission deadline: 21st July 2026", 2026, 7, 21)]
    [InlineData("Due by: August 5, 2026", 2026, 8, 5)]
    [InlineData("Delivery deadline - 25/12/2026", 2026, 12, 25)]
    public void Find_ParsesClearFinalDeadlines(string source, int year, int month, int day)
    {
        var (date, ambiguous, evidence) = BriefDeadline.Find([source]);

        Assert.False(ambiguous);
        Assert.Equal(new DateOnly(year, month, day), date);
        Assert.False(string.IsNullOrWhiteSpace(evidence));
    }

    [Fact]
    public void Find_IgnoresNonFinalMilestoneLabels()
    {
        string brief = """
            Concept deadline: 2026-05-01
            Review deadline: 2026-05-10
            Final delivery date: 2026-05-20
            """;

        var (date, ambiguous, _) = BriefDeadline.Find([brief]);

        Assert.False(ambiguous);
        Assert.Equal(new DateOnly(2026, 5, 20), date);
    }

    [Fact]
    public void Find_FlagsConflictingDeadlinesAsAmbiguous()
    {
        string brief = """
            Delivery deadline: 2026-05-15
            Submission deadline: 2026-05-25
            """;

        var (date, ambiguous, evidence) = BriefDeadline.Find([brief]);

        Assert.True(ambiguous);
        Assert.Null(date);
        Assert.Null(evidence);
    }

    [Fact]
    public void Find_FlagsDayMonthAmbiguityAsUnclear()
    {
        var (date, ambiguous, _) = BriefDeadline.Find(["Deadline: 04/05/2026"]);

        Assert.True(ambiguous);
        Assert.Null(date);
    }

    [Fact]
    public void Validate_MatchesIsoDateWithEvidence()
    {
        Assert.Equal(new DateOnly(2026, 6, 15), BriefDeadline.Validate("2026-06-15", "15 June 2026"));
        Assert.Null(BriefDeadline.Validate("2026-06-15", "16 June 2026"));
        Assert.Null(BriefDeadline.Validate("not-a-date", "15 June 2026"));
        Assert.Null(BriefDeadline.Validate("2026-06-15", " "));
    }
}
