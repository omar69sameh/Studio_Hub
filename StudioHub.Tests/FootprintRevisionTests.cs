using Xunit;

namespace StudioHub.Tests;

public class FootprintRevisionTests
{
    [Fact]
    public void ReplacesRepeatedFootprintsAndAreaOnly()
    {
        const string text = "Aether Robotics — 6m × 6m Island Booth\nA custom 36 m² island stand\n" +
            "Footprint & Configuration 6,000 mm × 6,000 mm (36 m²)\nZone D lounge (6 m²)\n" +
            "Wall: 6 m x 6 m (36 m²)\nTotal area: 36 sqm";
        var change = FootprintRevision.Compare(text,"Revised footprint. Dimensions: 6.5m x 6m");
        Assert.NotNull(change);
        var updated = change.Apply(text);
        Assert.Contains("6.5 m × 6 m (39 m²)",updated);
        Assert.Contains("A custom 39 m² island stand",updated);
        Assert.Contains("Total area: 39 m²",updated);
        Assert.Contains("Wall: 6 m x 6 m (36 m²)",updated);
        Assert.Contains("Zone D lounge (6 m²)",updated);
        Assert.DoesNotContain("6,000",updated);
    }

    [Theory]
    [InlineData("Footprint 6 m x 4 m", "Width 6.5 m", "26 m²")]
    [InlineData("Width 6 m, depth 4 m", "Depth: 450 cm", "27 m²")]
    [InlineData("6 × 6 m", "6500 mm x 6000 mm", "39 m²")]
    [InlineData("6.0m × 4.0m", "6,5m × 4m", "26 m²")]
    [InlineData("6m x 6m", "Dimensions: 7.25 m x 5.5 m", "39.875 m²")]
    public void UsesBothSidesAndConvertsUnits(string old,string revised,string expected)
    {
        var change = FootprintRevision.Compare(old,revised);
        Assert.NotNull(change);
        Assert.Contains(expected,change.Apply(old));
    }

    [Theory]
    [InlineData("6m x 5m x 3m")]
    [InlineData("Height: 5 m")]
    [InlineData("Wall 7m x 6m")]
    [InlineData("Circle diameter 5m")]
    [InlineData("7m x 5m or 7m x 6m")]
    [InlineData("6000mm x 6000mm")]
    [InlineData("0m x 6m")]
    public void DoesNotGuess(string revised) => Assert.Null(FootprintRevision.Compare("6m × 6m",revised));

    [Fact]
    public void DistinguishesInconsistentAreaFromSmallerZones()
    {
        var change = new FootprintRevision(6,6,6.5m,6);
        Assert.True(change.ConflictingArea("Stand 6.5m x 6m (36 m²)"));
        Assert.False(change.ConflictingArea("Stand 6.5m x 6m (39 m²)\nZone D lounge 6 m²"));
    }

    [Fact]
    public void PreservesZoneAndTechnicalDetailsWithTheirSource()
    {
        List<BriefFinding> findings = [];
        OllamaBriefSummary.AddKeySections("S2","Zone D — Lounge 6 m²\nOak finish\n5. Technical\nElectrical & Network 32A\nBrief Page 2 of 3", findings);
        Assert.Equal(2,findings.Count);
        Assert.All(findings,f=>Assert.Equal("S2",f.SourceId));
        Assert.Contains("Oak finish",findings[0].Statement);
        Assert.DoesNotContain("Page",findings[1].Excerpt);
    }
}
