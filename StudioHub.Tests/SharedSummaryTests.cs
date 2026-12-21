using Xunit;

namespace StudioHub.Tests;

public class SharedSummaryTests : TemporaryStoreTest
{
    private static readonly BriefAnalysis Report = new(
        [new("S1","Plan",new(0),"Text","Analyzed")],
        [new("Requirements","Keep the entrance clear.","S1","Keep the entrance clear.")],
        [],[],[],null);

    private static readonly BriefDraft Draft = new(OllamaBriefSummary.FormatSummary(Report),Report);
    private static Project Start(DemoStore store, string? text = null, bool preview = false) =>
        store.Create("Aether","BigBuzz","Egypt",false,"Original instructions","",[],text,null,
            summaryPending:true,assignment:new("Mariam",DemoStore.CairoToday(),null),provisionalSummary:preview);

    [Theory]
    [InlineData(null,false)]
    [InlineData("Quick facts",true)]
    [InlineData("Manager instructions",false)]
    public void EarlyAssignmentOnlyFillsEmptyOrProvisionalSummary(string? text, bool preview)
    {
        string id;
        using (var store = TestAccounts.Open(storePath))
        {
            id = Start(store,text,preview).Id;
            store.BeginSession(TestAccounts.Find("admin@studiohub.example"));
            store.SaveBriefAnalysis(id,Draft,true);
        }
        using var reopened = TestAccounts.Open(storePath);
        var saved = reopened.Projects.Single(p=>p.Id == id);
        Assert.Equal(preview || text == null ? Draft.Text : text, saved.BriefSummary);
        Assert.True(saved.IsDesignAvailableTo("Mariam"));
        Assert.False(saved.BriefSummaryPending);
        Assert.False(saved.BriefSummaryProvisional);
        Assert.Throws<ArgumentException>(()=>reopened.SaveBriefSummary(id,"Edit",null));
    }

    [Fact]
    public void DesignerCanResumeOnlyAssignedPendingAnalysis()
    {
        using var store = TestAccounts.Open(storePath);
        var assigned = Start(store);
        var other = store.Create("Other","BigBuzz","Egypt",false,"Another brief","",[],null,null,true);
        var designer = TestAccounts.Find("designer@studiohub.example");
        store.BeginSession(designer);
        Assert.True(DemoStore.CanResumeSummary(assigned,designer));
        Assert.False(DemoStore.CanResumeSummary(other,designer));
        Assert.Throws<ArgumentException>(()=>store.SaveBriefAnalysis(other.Id,Draft,true));
        Assert.Throws<ArgumentException>(()=>store.SaveBriefAnalysis(assigned.Id,Draft,false));
        store.SaveBriefAnalysis(assigned.Id,Draft,true);
        Assert.Equal(Draft.Text,store.Projects.Single(p=>p.Id == assigned.Id).BriefSummary);
        Assert.Throws<ArgumentException>(()=>store.SaveBriefAnalysis(assigned.Id,Draft,true));
    }

    [Fact]
    public void ConfirmingRevisionDiscardsLateAnalysisAndProtectsRevisedText()
    {
        using var store = TestAccounts.Open(storePath);
        var p = Start(store,"Quick facts",true);
        var admin = TestAccounts.Find("admin@studiohub.example");
        var v2 = store.ProposeBriefChange(p.Id,"Updated","New instructions",null,[],admin);
        store.ConfirmBriefVersion(p.Id,v2.Id,admin);
        store.SaveBriefAnalysis(p.Id,Draft,true);
        var current = store.Projects.Single(x=>x.Id == p.Id);
        Assert.Null(current.Analysis);
        Assert.False(current.BriefSummaryProvisional);
        store.SaveBriefAnalysis(p.Id,Draft,false);
        Assert.Equal("New instructions",store.Projects.Single(x=>x.Id == p.Id).BriefSummary);
    }

    [Fact]
    public void ExistingSharedReportRecoversWithoutAnotherAiRequest()
    {
        string id;
        using (var store = TestAccounts.Open(storePath))
        {
            id = store.Create("Saved","BigBuzz","Egypt",false,"Original","",[],null,null,analysis:Report,
                assignment:new("Mariam",DemoStore.CairoToday(),null)).Id;
        }
        using var reopened = TestAccounts.Open(storePath);
        var project = reopened.Projects.Single(p=>p.Id == id);
        Assert.Equal(Draft.Text,project.BriefSummary);
        Assert.Contains("Keep the entrance clear.",project.BriefSummary);
    }

    [Fact]
    public void AnalyzeAgainFillsEmptySharedBriefOnlyOnce()
    {
        using var store = TestAccounts.Open(storePath);
        var p = Start(store);
        store.SaveBriefAnalysis(p.Id,Draft,false);
        store.SaveBriefAnalysis(p.Id,Draft with {Text="Changed"},false);
        Assert.Equal(Draft.Text,store.Projects.Single(x=>x.Id == p.Id).BriefSummary);
    }
}
