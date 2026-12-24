using System.IO;
using System.Text;
using Xunit;

namespace StudioHub.Tests;

public sealed class DemoStoreIntegrationTests : TemporaryStoreTest
{

    [Fact]
    public void CreateAssignSubmitAndApprove_PersistsAcrossStoreReload()
    {
        string projectId;
        var due = new DateOnly(2026, 12, 30);

        using (var store = TestAccounts.Open(storePath))
        {
            var created = store.Create(
                title: "Winter Campaign",
                client: "Nile Events",
                region: "Egypt",
                isFreelance: false,
                brief: "Booth design and hero banner.",
                missingDetails: "",
                attachments: [new BriefAttachment("brief.txt", Encoding.UTF8.GetBytes("Original brief"))],
                summary: "Booth + banner",
                suggestedDeadline: due);

            projectId = created.Id;
            Assert.Equal("Received", created.Status);
            Assert.Equal("Unassigned", created.LeadLabel);

            var assigned = store.Assign(projectId, "Mariam", ["Omar"], due);
            Assert.Equal("Assigned", assigned.Status);
            Assert.Equal("Mariam", assigned.Lead);
            Assert.Equal(ProductionRoute.DirectToDesigner, assigned.EffectiveRoute);
            Assert.True(assigned.IsDesignAvailableTo("Mariam"));

            var v1 = store.SubmitFinal(projectId, "Mariam", [new BriefAttachment("v1.zip", [1, 2, 3])]);
            Assert.Equal(1, v1.Version);
            Assert.Equal("Pending review", v1.Status);

            store.DecideFinal(projectId, 1, ReviewDecision.ChangesRequested, "Update typography contrast.");
            var v2 = store.SubmitFinal(projectId, "Mariam", [new BriefAttachment("v2.zip", [4, 5, 6])]);
            Assert.Equal(2, v2.Version);

            store.DecideFinal(projectId, 2, ReviewDecision.Approved, "Approved for delivery.");
        }

        // Reload from disk in a fresh DemoStore instance
        using (var reloaded = TestAccounts.Open(storePath))
        {
            var project = reloaded.Projects.Single(p => p.Id == projectId);
            Assert.Equal("Delivered", project.Status);
            Assert.NotNull(project.DeliveredOn);
            Assert.Equal(2, project.FinalSubmissions?.Length);
            Assert.Equal("Approved", project.FinalReviewLabel);
            var feeNotice = Assert.Single(project.Notices ?? [], n => n.Kind == ProjectNoticeKind.FeesReady);
            var accountant = TestAccounts.Find("accountant@studiohub.example")!;
            var admin = TestAccounts.Find("admin@studiohub.example")! with { FinanceViewer = true };
            Assert.True(admin.Can(Permission.Finance | Permission.Notifications));
            Assert.Single(reloaded.NotificationsFor(accountant), n => n.NoticeId == feeNotice.Id);
            Assert.DoesNotContain(reloaded.NotificationsFor(admin), n => n.NoticeId == feeNotice.Id);
            Assert.DoesNotContain(reloaded.NotificationsFor(admin with { CustomPermissions = accountant.EffectivePermissions }),
                n => n.NoticeId == feeNotice.Id);
        }
    }

    [Fact]
    public void UpdateAccounting_UsesRegionalCurrencyAndCalculatesRemaining()
    {
        using var store = TestAccounts.Open(storePath);
        var project = store.Create(
            title: "Riyadh Pavilion",
            client: "Gulf Co",
            region: "KSA",
            isFreelance: true,
            brief: "Pavilion concept",
            missingDetails: "",
            attachments: [],
            summary: null,
            suggestedDeadline: null);

        var updated = store.UpdateAccounting(project.Id, 25000m, "", 10000m);

        Assert.Equal("SAR", updated.FeeCurrency);
        Assert.Equal(25000m, updated.Fee);
        Assert.Equal(10000m, updated.PaidAmount);
        Assert.Equal(15000m, updated.RemainingAmount);
    }

    [Fact]
    public void Create_ThrowsOnMissingRequiredFields()
    {
        using var store = TestAccounts.Open(storePath);

        Assert.Throws<ArgumentException>(() =>
            store.Create("", "Client", "Egypt", false, "Brief", "", [], null, null));
        Assert.Throws<ArgumentException>(() =>
            store.Create("Title", "", "Egypt", false, "Brief", "", [], null, null));
        Assert.Throws<ArgumentException>(() =>
            store.Create("Title", "Client", "Egypt", null, "Brief", "", [], null, null));
        Assert.Throws<ArgumentException>(() =>
            store.Create("Title", "Client", "Egypt", false, " ", "", [], null, null));
    }

    [Fact]
    public void CreativeFirstRouting_BlocksDesignerAccessUntilApproved()
    {
        using var store = TestAccounts.Open(storePath);
        var admin = TestAccounts.Find("admin@studiohub.example")!;
        var project = store.Create(
            title: "Creative Launch",
            client: "Cairo Arts",
            region: "Egypt",
            isFreelance: false,
            brief: "Needs new creative direction.",
            missingDetails: "",
            attachments: [],
            summary: null,
            suggestedDeadline: null);

        var creativeDue = new DateOnly(2026, 12, 20);
        var designDue = new DateOnly(2026, 12, 28);

        store.SaveCreativeRouting(project.Id, ProductionRoute.CreativeFirst, "person-harhash", [], creativeDue, ["person-reviewer"], admin);
        store.Assign(project.Id, "Mariam", [], designDue);

        var current = store.Projects.Single(p => p.Id == project.Id);
        Assert.Equal("Creative", current.Status);
        Assert.False(current.DesignReleased);
        Assert.False(current.IsDesignAvailableTo("Mariam"));
    }

    [Fact]
    public void Attachments_AreExternalizedToBlobDirectoryAndReloadedCleanly()
    {
        byte[] payload = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
        string projectId;

        using (var store = TestAccounts.Open(storePath))
        {
            var created = store.Create(
                title: "Blob Storage Check",
                client: "Nile Events",
                region: "Egypt",
                isFreelance: false,
                brief: "Check externalized attachment blobs.",
                missingDetails: "",
                attachments: [new BriefAttachment("large.bin", payload)],
                summary: null,
                suggestedDeadline: null);
            projectId = created.Id;
        }

        string json = File.ReadAllText(storePath);
        Assert.Contains("\"BlobKey\"", json);
        Assert.DoesNotContain(Convert.ToBase64String(payload), json);

        string attachmentsDir = Path.Combine(tempDir, "attachments");
        Assert.True(Directory.Exists(attachmentsDir));
        Assert.NotEmpty(Directory.GetFiles(attachmentsDir, "*.bin"));

        using (var reloaded = TestAccounts.Open(storePath))
        {
            var project = reloaded.Projects.Single(p => p.Id == projectId);
            Assert.Single(project.Attachments);
            Assert.Equal("large.bin", project.Attachments[0].Name);
            Assert.Equal(payload, project.Attachments[0].Content);
        }
    }
}
