using Xunit;

namespace StudioHub.Tests;

public class BriefSummaryTests
{
    [Fact]
    public void RetainsMilestonesWithTheirSourceWithoutInventingADate()
    {
        const string schedule = "7. Deliverables and milestones\nConcept drawings\nWeek 1 to Week 2\nInstallation Week 8";
        List<BriefFinding> findings = [new("Deliverables", "Concept drawings Week 1", "S3", "Concept drawings")];
        OllamaBriefSummary.AddKeySections("S3", schedule + "\nBrief Page 3 of 3", findings);
        var retained = findings.Last();
        Assert.Equal("S3", retained.SourceId);
        Assert.Equal(schedule, retained.Excerpt);
        Assert.Null(retained.Date);
    }

    [Fact]
    public void StopsAtTheNextHeadingAndDoesNotRepeatDimensions()
    {
        const string page = "2. Stand dimensions\r\nHeight 4200 mm\r\n3. Materials\r\nOak panels";
        List<BriefFinding> findings = [];
        OllamaBriefSummary.AddKeySections("S1", page, findings);
        OllamaBriefSummary.AddKeySections("S1", page, findings);
        var item = Assert.Single(findings);
        Assert.Equal("Requirements", item.Category);
        Assert.Contains("4200 mm", item.Statement);
        Assert.DoesNotContain("Oak panels", item.Statement);
    }

    [Fact]
    public void IgnoresOrdinaryProseAndOversizedSections()
    {
        List<BriefFinding> findings = [];
        OllamaBriefSummary.AddKeySections("S1", "Check dimensions.\n1. Deliverables\n" + new string('a', 1500), findings);
        Assert.Empty(findings);
    }
}
