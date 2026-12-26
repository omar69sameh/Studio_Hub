using P = StudioHub.Permission;
using Xunit;

namespace StudioHub.Tests;

public sealed class ProposalTests : TemporaryStoreTest
{
    private readonly DemoAccount admin = TestAccounts.Find("admin@studiohub.example")!;
    private readonly DemoAccount accountant = TestAccounts.Find("accountant@studiohub.example")!;
    private readonly DateOnly today = DemoStore.CairoToday();

    [Fact]
    public void ExistingAccountantGainsReportViewingOnceAndKeepsCustomPermissions()
    {
        var old = accountant with { PersonId = "person-hossny", CustomPermissions = P.FinanceReports | P.Payments };
        var path = storePath + ".accounts.json";
        var access = new TeamAccess([DemoStore.CreateCredential(old, TestAccounts.Password)], []);
        System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(access));
        using (var store = TestAccounts.Open(storePath))
        {
            var migrated = store.Accounts.Single(a => a.PersonId == old.PersonId);
            Assert.Equal(old.EffectivePermissions | P.Reports, migrated.EffectivePermissions);
            Assert.False(store.CanReviewMonth(migrated));
        }
        System.IO.File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(access with { StudioReportsMigrated = true }));
        using var reopened = TestAccounts.Open(storePath);
        Assert.False(reopened.Accounts.Single(a => a.PersonId == old.PersonId).Can(P.Reports));
    }

    [Fact]
    public void HoldCanStartWithoutDesignerOrDateButActivationRequiresBoth()
    {
        using var store = TestAccounts.Open(storePath);
        var project = store.Create("Hold", "BigBuzz", "Egypt", false, "Brief", "", [], null, null,
            stage: new(DemoStore.HoldLane, null, null));
        Assert.Null(project.Due);
        MyDayItem Card() => store.StudioAgenda(today, viewer: admin).Single(i => i.ProjectId == project.Id);
        Assert.True(Card().Undated);
        Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin, Card(), DemoStore.ProjectsLane, terms: new(100, "EGP"), designer: "Mariam"));
        Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin, Card(), DemoStore.ProjectsLane, deadline: today, designer: "Mariam"));
        Assert.Null(store.Projects.Single(p => p.Id == project.Id).Due);
        Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin, Card(), DemoStore.ProjectsLane, terms: new(100, "EGP"), deadline: today));
        Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin, Card(), DemoStore.VariationsLane, terms: new(100, "EGP"), deadline: today));
        Assert.Throws<ArgumentException>(() => store.SetBoardLane(admin, Card(), DemoStore.CompletedLane, true));
        Assert.Null(store.Projects.Single(p => p.Id == project.Id).Lead);
        store.SetBoardLane(admin, Card(), DemoStore.ProjectsLane, terms: new(100, "EGP"), deadline: today, designer: "Mariam");
        Assert.Equal("Mariam", store.Projects.Single(p => p.Id == project.Id).Lead);
        var alert = Assert.Single(store.NotificationsFor(accountant), n => n.ProjectId == project.Id);
        Assert.Contains("EGP", alert.Message);
        Assert.DoesNotContain(store.NotificationsFor(admin with { FinanceViewer = true }), n => n.ProjectId == project.Id);
        store.SetBoardLane(admin, Card(), DemoStore.HoldLane);
        store.SetBoardLane(admin, Card(), DemoStore.VariationsLane);
        Assert.Single(store.Projects.Single(p => p.Id == project.Id).Notices!, n => n.Kind == ProjectNoticeKind.FeesReady);
    }

    [Fact]
    public void ApprovedDeliveryAndManualCompletionShareOnePersistedInvoice()
    {
        string number;
        using (var store = TestAccounts.Open(storePath))
        {
            var held = store.Create("Design", "BigBuzz", "Egypt", false, "Brief", "", [], null, null,
                assignment: new("Mariam", null, null), stage: new(DemoStore.HoldLane, null, null));
            var card = store.StudioAgenda(today, viewer: admin).Single(i => i.ProjectId == held.Id);
            store.SetBoardLane(admin, card, DemoStore.ProjectsLane, terms: new(200, "EGP"), deadline: today);
            store.SubmitFinal(held.Id, "Mariam", [new("plan.txt", [65])]);
            store.DecideFinal(held.Id, 1, ReviewDecision.Approved, "");
            Assert.Single(store.NotificationsFor(accountant), n => n.ProjectId == held.Id);
            var completed = store.Create("Earlier", "BigBuzz", "Egypt", false, "Brief", "", [], null, null,
                assignment: new("Mariam", null, null), stage: new(DemoStore.CompletedLane, null, null));
            Assert.Equal("Mariam", completed.Lead);
            Assert.DoesNotContain(completed.Notices ?? [], n => n.Kind == ProjectNoticeKind.Assigned);
            Assert.DoesNotContain(store.NotificationsFor(accountant), n => n.ProjectId == completed.Id);
            store.ConfirmFee(completed.Id, admin, new(300, "EGP"));
            var invoice = Assert.Single(store.MonthlyInvoices(accountant, false));
            Assert.Equal(500, invoice.Total);
            number = store.IssueMonthlyInvoice(accountant, invoice).Number;
        }
        using var reopened = TestAccounts.Open(storePath);
        Assert.Empty(reopened.MonthlyInvoices(accountant, false));
        var recorded = Assert.Single(reopened.MonthlyInvoices(accountant, true));
        Assert.Equal(number, recorded.Number);
        Assert.Equal(500, recorded.Total);
        Assert.Equal(2, recorded.Lines.Length);
    }

    [Theory]
    [InlineData(DemoStore.ProjectsLane)]
    [InlineData(DemoStore.VariationsLane)]
    [InlineData(DemoStore.CompletedLane)]
    public void IntakeRejectsMissingDesigner(string lane)
    {
        using var store = TestAccounts.Open(storePath);
        var count = store.Projects.Count;
        Assert.Throws<ArgumentException>(() => store.Create("No designer", "BigBuzz", "Egypt", false, "Brief", "", [], null, null,
            stage: new(lane, today, new(100, "EGP"))));
        Assert.Equal(count, store.Projects.Count);
    }

    [Fact]
    public void BoardCanRecordFinishedDesignerWithoutDeadlineOrNewAssignmentAlert()
    {
        using var store = TestAccounts.Open(storePath);
        var held = store.Create("Held", "BigBuzz", "Egypt", false, "Brief", "", [], null, null,
            stage: new(DemoStore.HoldLane, null, null));
        var card = store.StudioAgenda(today, viewer: admin).Single(i => i.ProjectId == held.Id);
        store.SetBoardLane(admin, card, DemoStore.CompletedLane, true, designer: "Mariam");
        var done = store.Projects.Single(p => p.Id == held.Id);
        Assert.Equal("Mariam", done.Lead);
        Assert.True(done.CompletedByAdmin);
        Assert.DoesNotContain(done.Notices ?? [], n => n.Kind == ProjectNoticeKind.Assigned);
    }

    [Fact]
    public void AgencyInvoicesAreGroupedRecordedReprintableAndVoidedTogether()
    {
        using var store = TestAccounts.Open(storePath);
        Project Add(string name, string client, string currency)
        {
            var p = store.Create(name, client, "Egypt", false, "Brief", "", [], null, null,
                assignment: new("Mariam", today, null), stage: new(DemoStore.ProjectsLane, today, new(1000, currency)));
            var card = store.StudioAgenda(today, viewer: admin).Single(i => i.ProjectId == p.Id);
            store.SetBoardLane(admin, card, DemoStore.CompletedLane, true);
            return p;
        }
        var first = Add("Shop", "BigBuzz", "EGP");
        for (int i = 2; i <= 5; i++) Add($"Stand {i}", "BigBuzz", "EGP");
        Add("Foreign", "BigBuzz", "USD");
        Add("Other", "Target", "EGP");
        var drafts = store.MonthlyInvoices(accountant, false);
        Assert.Equal(3, drafts.Length);
        var draft = drafts.Single(d => d.Lines.Length == 5);
        store.AddPayment(accountant, first.Id, "EGP", FinanceEntryKind.Payment, today, 500, "Deposit", "", null, null);
        Assert.Throws<ArgumentException>(() => store.IssueMonthlyInvoice(accountant, draft));
        var invoice = store.IssueMonthlyInvoice(accountant, store.MonthlyInvoices(accountant, false).Single(d => d.Lines.Length == 5));
        Assert.Equal(5000, invoice.Subtotal);
        Assert.Equal(4500, invoice.Total);
        Assert.Throws<ArgumentException>(() => store.IssueMonthlyInvoice(accountant, draft));
        Assert.Throws<ArgumentException>(() => store.AddInvoice(accountant, first.Id, "EGP", "duplicate", today, null, 1000, ""));
        var issued = Assert.Single(store.MonthlyInvoices(accountant, true));
        var xml = InvoicePdf.Fill(issued).Root!.Value;
        Assert.Contains("Stand 5", xml);
        Assert.Contains("Shop", xml);
        Assert.Contains("5,000.00", xml);
        Assert.Contains("4,500.00", xml);
        Assert.DoesNotContain("{{", xml);
        if (Environment.GetEnvironmentVariable("STUDIO_HUB_EXPORT_TEST") is string folder)
        {
            var path = System.IO.Path.Combine(folder, "agency-invoice.pdf");
            InvoicePdf.Export(issued, path);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
            var text = string.Concat(pdf.GetPages().Select(page => page.Text));
            Assert.Contains("BigBuzz", text);
            Assert.Equal(1, pdf.NumberOfPages);
            Assert.Contains("Shop", text);
            Assert.Contains("Stand5", text.Replace(" ", ""));
            Assert.Contains("4,500.00", text);
        }
        var rows = store.Projects.Where(p => p.ActiveBatch?.Number == issued.Number).ToArray();
        Assert.Equal(5, rows.Length);
        Assert.Equal(5000, rows.Sum(p => p.ActiveBatch!.Amount));
        store.VoidFinanceEntry(accountant, first.Id, rows[0].ActiveBatch!.Id, "Correction");
        Assert.Empty(store.MonthlyInvoices(accountant, true));
        Assert.Equal(3, store.MonthlyInvoices(accountant, false).Length);
    }
}
