using System.IO;
using Xunit;

namespace StudioHub.Tests;

public sealed class ProjectMemoryTests : TemporaryStoreTest
{

    [Fact]
    public void ReplacementOnlyTakesEffectOnConfirmationAndPreservesUnrelatedFiles()
    {
        var admin = TestAccounts.Find("admin@studiohub.example");
        string id;
        using (var store = TestAccounts.Open(storePath))
        {
            var p = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Original width 6 m", "",
                [new("A.txt", [65]), new("logo.png", [66])], "6 m", null, summaryPending: true);
            id = p.Id;
            var draft = store.ProposeBriefChange(id, "Wider plan", "6.5 m", null, [new("B.txt", [67])], admin, replacesFile: "A.txt");
            var other = store.ProposeBriefChange(id, "Older draft", "6 m", null, [], admin);
            Assert.Equal("A.txt", store.Projects.First().Attachments[0].Name);
            store.ConfirmBriefVersion(id, draft.Id, admin);
            Assert.Throws<ArgumentException>(() => store.ConfirmBriefVersion(id, other.Id, admin));
        }
        using var reopened = TestAccounts.Open(storePath);
        var current = reopened.Projects.Single(p => p.Id == id);
        Assert.Equal("6.5 m", current.Brief);
        Assert.False(current.BriefSummaryPending);
        Assert.Equal(new[] { "logo.png", "B.txt" }, current.Attachments.Select(f => f.Name));
        Assert.Equal("Original width 6 m", current.BriefVersions![0].SourceText);
        Assert.Equal("A.txt", current.BriefVersions![0].Attachments![0].Name);
    }

    [Fact]
    public void FinanceShortcutsSeparateMonthlyCashFromOutstandingAndMissingFees()
    {
        using var store = TestAccounts.Open(storePath);
        var accountant = TestAccounts.Find("accountant@studiohub.example");
        var today = DemoStore.CairoToday();
        var p = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
        var other = store.Create("Second", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
        store.BeginSession(accountant);
        store.AddPayment(accountant, p.Id, "EGP", FinanceEntryKind.Payment, today, 1200, "FERN", "", null, null);
        store.UpdateAccounting(p.Id, 4000, "EGP", null);
        store.AddPayment(accountant, other.Id, "USD", FinanceEntryKind.Payment, today, 50, "SECOND", "", null, null);
        var filter = new MonthlyReportFilter(MonthlyReportKind.Outstanding, today.AddDays(1 - today.Day), today, Agency: "BigBuzz");
        var outstanding = store.BuildMonthlyReport(accountant, filter);
        Assert.Contains(outstanding.Rows, row => row.ProjectId == p.Id && row.Values[10] == "2800.00");
        Assert.DoesNotContain(outstanding.Rows, row => row.ProjectId == other.Id);
        var summary = store.BuildMonthlyReport(accountant, filter with { Kind = MonthlyReportKind.FinancialSummary });
        Assert.Contains(summary.Rows, r => r.Values[0] == "EGP" && r.Values[2] == "1200.00" && r.Values[4] == "2800.00");
        Assert.Contains(summary.Rows, r => r.Values[0] == "USD" && r.Values[2] == "50.00" && r.Values[5] == "1");
        var csv = Path.Combine(tempDir, "collections.csv");
        var cash = filter with { Kind = MonthlyReportKind.Collections };
        DemoStore.WriteMonthlyReportCsv(csv, cash, store.BuildMonthlyReport(accountant, cash));
        Assert.Contains("FERN", File.ReadAllText(csv));
        Assert.Contains("1200.00", File.ReadAllText(csv));
        Assert.Throws<ArgumentException>(() => store.BuildMonthlyReport(TestAccounts.Find("designer@studiohub.example"), filter));
    }

    [Fact]
    public void NamedReviewerIsScopedAndFeeCanFollowPayment()
    {
        var admin = TestAccounts.Find("admin@studiohub.example");
        var reviewer = TestAccounts.Find("creative@studiohub.example");
        var accountant = TestAccounts.Find("accountant@studiohub.example");
        using var store = TestAccounts.Open(storePath);
        var day = DemoStore.CairoToday();
        var p = store.Create("Fern Hall", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
        store.Assign(p.Id, "Mariam", [], day.AddDays(2), reviewerId: reviewer.PersonId);
        store.SubmitFinal(p.Id, "Mariam", [new("layout.txt", [65])]);
        Assert.Contains(store.NotificationsFor(reviewer), n => n.ProjectId == p.Id && n.Version == 1);
        Assert.DoesNotContain(store.NotificationsFor(admin), n => n.ProjectId == p.Id && n.Version == 1);
        store.BeginSession(admin);
        Assert.Throws<ArgumentException>(() => store.DecideFinal(p.Id, 1, ReviewDecision.Approved, ""));
        store.EndSession();
        store.BeginSession(reviewer);
        Assert.False(store.CanDecideFinal(reviewer, p));
        store.DecideFinal(p.Id, 1, ReviewDecision.ChangesRequested, "Desk on right");
        store.EndSession();
        store.SubmitFinal(p.Id, "Mariam", [new("layout2.txt", [66])]);
        store.BeginSession(reviewer);
        var current = store.Projects.Single(item => item.Id == p.Id);
        var versions = current.FinalSubmissions!;
        Assert.False(store.CanReviewSubmission(admin, current, versions[1]));
        Assert.False(store.CanReviewSubmission(reviewer, current, versions[0]));
        Assert.True(store.CanReviewSubmission(reviewer, current, versions[1]));
        store.DecideFinal(p.Id, 2, ReviewDecision.Approved, "");
        var approved = store.Projects.Single(item => item.Id == p.Id);
        Assert.False(store.CanReviewSubmission(reviewer, approved, approved.FinalSubmissions![1]));
        Assert.All(store.NotificationsFor(reviewer).Where(n => n.ProjectId == p.Id), n => Assert.True(n.IsRead));
        store.EndSession();
        store.BeginSession(accountant);
        store.AddPayment(accountant, p.Id, "EGP", FinanceEntryKind.Payment, day, 1200, "first", "", null, null);
        Assert.Null(store.Projects.First().RemainingAmount);
        var updated = store.UpdateAccounting(p.Id, 4000, "EGP", null);
        Assert.Equal(2800m, updated.RemainingAmount);
        Assert.Single(updated.Finance!.Payments);
        Assert.Equal(0, updated.Finance.OpeningPaid);
        Assert.Throws<ArgumentException>(() => store.UpdateAccounting(p.Id, 5000, "USD", null));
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
