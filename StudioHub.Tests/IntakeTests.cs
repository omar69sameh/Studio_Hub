using Xunit;

namespace StudioHub.Tests;

public class IntakeTests : TemporaryStoreTest
{
    [Fact]
    public void SuggestOnlyUnambiguousValues()
    {
        var facts = IntakeFacts.Parse("Project: Fern Hall\nAgency: BigBuzz\nRegion: Egypt\nStand 6.0 m × 4 m\nRequirements: desk\nDeadline: 2027-01-12",
            "Brief.txt", ["BigBuzz", "Cubes"]);
        Assert.Equal("Fern Hall", facts.Title);
        Assert.Equal("BigBuzz", facts.Agency);
        Assert.Equal("Egypt", facts.Region);
        Assert.Contains("desk", facts.Facts);
        Assert.Contains("6.0 m × 4 m", facts.Facts);
        Assert.Equal(new DateOnly(2027,1,12), facts.Deadline);
        var ambiguous = IntakeFacts.Parse("Egypt or Qatar\nAgency: BigBuzz or Cubes", "", ["BigBuzz","Cubes"]);
        Assert.Null(ambiguous.Region);
        Assert.Null(ambiguous.Agency);
    }

    [Fact]
    public void RevisionIdentifiesChangedSize()
    {
        var previous = "Brief - Fern Hall. Egypt, BigBuzz. Floor plan A: width 6.0 m, depth 4.0 m.";
        var updated = "Fern Hall - floor plan B replaces A. Width 6.5 m. Depth 4.0 m.";
        var fern = IntakeFacts.Parse(previous, "Brief-A.txt", ["BigBuzz", "Target"]);
        Assert.Equal("Fern Hall", fern.Title);
        Assert.Equal("BigBuzz", fern.Agency);
        var width = Assert.Single(IntakeFacts.Compare(previous, updated));
        Assert.Equal("6.0 m", width.Before);
        Assert.Equal("6.5 m", width.After);
        var change = Assert.Single(IntakeFacts.Compare("Layout 6.0 m × 4 m\nHeight: 3 m", "6.5 m × 4 m\nHeight: 3 m"));
        Assert.Equal("6.5 m × 4 m", change.After);
        Assert.Empty(IntakeFacts.Compare("6 x 4 m", "7 x 4 m or 8 x 4 m"));
    }

    [Fact]
    public void CreateAndAssignSavesOnceAndKeepsCreativeGate()
    {
        using var store = TestAccounts.Open(storePath);
        var count = store.Projects.Count();
        var date = DemoStore.CairoToday().AddDays(2);
        Project Create(string client, string lead) => store.Create("Fern",client,"Egypt",false,"Stand","",[],null,null,
            assignment: new(lead,date,null));
        Assert.Throws<ArgumentException>(() => Create("BigBuzz","Unknown"));
        Assert.Equal(count,store.Projects.Count());
        var project = Create("BigBuzz","Mariam");
        Assert.Equal(date,project.Due);
        Assert.Equal("Mariam",project.Lead);
        Assert.True(project.DesignReleased);
        Assert.Single(project.DesignAssignmentHistory!);
        Assert.Contains(project.Notices!, n => n.Kind == ProjectNoticeKind.Assigned);
        var creative = Create("TEB","Mariam");
        Assert.Equal(ProductionRoute.CreativeFirst, creative.EffectiveRoute);
        Assert.False(creative.DesignReleased);
    }
}
