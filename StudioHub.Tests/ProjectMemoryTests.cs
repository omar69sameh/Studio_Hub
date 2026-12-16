using System.IO;
using Xunit;

namespace StudioHub.Tests;

public sealed class ProjectMemoryTests : IDisposable
{
    private readonly string tempDir;
    private readonly string storePath;

    public ProjectMemoryTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"studiohub-f5-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        storePath = Path.Combine(tempDir, "projects.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }

    [Fact]
    public void ProposeAndConfirmBriefVersion_SupersedesV1GeneratesDiffAndNotifiesDesigner()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var designer = TestAccounts.Find("designer@studiohub.example")!;

        var project = store.Create(
            title: "Showroom Redesign",
            client: "Delta Group",
            region: "Egypt",
            isFreelance: false,
            brief: "Entrance width is 3.2m.",
            missingDetails: "",
            attachments: [new BriefAttachment("plan-v1.pdf", [1, 2, 3])],
            summary: "Entrance width: 3.2m\nFinish: Matte oak",
            suggestedDeadline: new DateOnly(2026, 12, 28));

        store.Assign(project.Id, "Mariam", [], new DateOnly(2026, 12, 28));

        var v2 = store.ProposeBriefChange(
            project.Id,
            changeSummary: "Updated entrance width from revised floor plan",
            revisedSummary: "Entrance width: 4.0m\nFinish: Matte oak",
            citedSource: "plan-v2.pdf (Page 2)",
            attachments: [new BriefAttachment("plan-v2.pdf", [4, 5, 6])],
            actor: admin,
            affectedOutputs: "Entrance 3D render");

        Assert.Equal(2, v2.Version);
        Assert.Equal(BriefVersionStatus.Proposed, v2.Status);

        var confirmed = store.ConfirmBriefVersion(project.Id, v2.Id, admin);
        Assert.Equal(BriefVersionStatus.Confirmed, confirmed.Status);

        var updated = store.Projects.Single(p => p.Id == project.Id);
        Assert.Equal("Entrance width: 4.0m\nFinish: Matte oak", updated.BriefSummary);
        Assert.Equal(BriefVersionStatus.Superseded, updated.BriefVersions![0].Status);
        Assert.Equal(BriefVersionStatus.Confirmed, updated.BriefVersions![1].Status);

        string diff = DemoStore.CompareBriefVersions(updated.BriefVersions[0], updated.BriefVersions[1]);
        Assert.Contains("- Entrance width: 3.2m", diff);
        Assert.Contains("+ Entrance width: 4.0m", diff);

        var notices = store.NotificationsFor(designer);
        Assert.Contains(notices, n => n.Kind == ProjectNoticeKind.BriefVersionConfirmed && n.Message.Contains("v2"));
    }

    [Fact]
    public void ConfirmScopeChangeAfterFinalApproval_RetainsApprovalAndFlagsReview()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var project = store.Create("Booth", "Acme", "Egypt", false, "Initial brief", "", [], "Original scope", null);
        store.Assign(project.Id, "Mariam", [], new DateOnly(2026, 12, 29));

        var sub = store.SubmitFinal(project.Id, "Mariam", [new BriefAttachment("final.zip", [9, 8, 7])]);
        Assert.Equal(1, sub.BriefVersion);
        store.DecideFinal(project.Id, 1, ReviewDecision.Approved, "Looks great.");

        var v2 = store.ProposeBriefChange(project.Id, "Added VIP lounge", "Original scope + VIP lounge", "client-email.txt", [], admin);
        store.ConfirmBriefVersion(project.Id, v2.Id, admin);

        var reloaded = store.Projects.Single(p => p.Id == project.Id);
        Assert.Equal(ReviewDecision.Approved, reloaded.FinalSubmissions![0].Decision);
        Assert.True(reloaded.ReviewFlaggedForScopeChange);
        Assert.Contains("v2", reloaded.ScopeChangeReviewReason);
    }

    [Fact]
    public void MemoryItems_TrackStatesKindsAndOfflineChatFallback()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var project = store.Create("Kiosk", "Forma", "KSA", false, "Kiosk brief", "", [], "Width: 2.5m", null);

        store.AddMemoryItem(project.Id, "Entrance width", "2.5m", MemoryItemState.Confirmed, MemoryItemKind.ClientInstruction, "brief.pdf p.1", 1, admin);
        store.AddMemoryItem(project.Id, "Entrance width", "3.0m", MemoryItemState.Confirmed, MemoryItemKind.ClientInstruction, "plan-v2.pdf p.2", 2, admin);
        store.AddMemoryItem(project.Id, "Lighting mood", "Warm 3000K", MemoryItemState.Confirmed, MemoryItemKind.CreativeGuidance, "creative.pdf", 2, admin);

        var current = store.Projects.Single(p => p.Id == project.Id);
        Assert.Equal(3, current.MemoryItems!.Length);
        Assert.Equal(MemoryItemState.Superseded, current.MemoryItems[0].State);
        Assert.Equal(MemoryItemState.Confirmed, current.MemoryItems[1].State);

        var offlineReply = DesignerBriefChat.TryOfflineMemoryAnswer(current, ["entrance", "width"], arabic: false);
        Assert.NotNull(offlineReply);
        Assert.Contains("Current (Confirmed)", offlineReply!.Text);
        Assert.Contains("3.0m", offlineReply.Text);
        Assert.Contains("Earlier (Superseded)", offlineReply.Text);
        Assert.Contains("2.5m", offlineReply.Text);
    }

    [Fact]
    public void LegacySubmissionWithoutBriefVersion_FormatsLabelGracefully()
    {
        var legacy = new FinalSubmission(1, "Mariam", new DateOnly(2026, 12, 10), []);
        Assert.Equal("Legacy", legacy.BriefVersionLabel);
        Assert.DoesNotContain("Brief v", legacy.Label);
    }
}
