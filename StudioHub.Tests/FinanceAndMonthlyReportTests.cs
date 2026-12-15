using System.IO;
using System.Text.Json;
using Xunit;

namespace StudioHub.Tests;

public sealed class FinanceAndMonthlyReportTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("studiohub-reports-").FullName;
    private static readonly DemoAccount Accountant = DemoAccount.Find("accountant@studiohub.example")!;
    private static readonly DemoAccount Admin = DemoAccount.Find("admin@studiohub.example")!;
    private static readonly DateOnly Day = DemoStore.CairoToday();
    private static readonly DateOnly Month = new(Day.Year, Day.Month, 1);
    private string StorePath => Path.Combine(directory, "projects.json");

    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void DatedCollectionsExcludeOpeningAmountsAndPersistCorrections()
    {
        var prior = Month.AddDays(-1);
        Seed(new Project("SH-001", "Old intake", "Agency", "Egypt", "", "", prior, [], Fee: 1000, FeeCurrency: "EGP", PaidAmount: 100),
            new Project("SH-002", "Other currency", "Agency", "UAE", "", "", prior, [], Fee: 600, FeeCurrency: "AED"));
        using (var store = new DemoStore(StorePath))
        {
            var invoice = store.AddInvoice(Accountant, "SH-001", "", "INV-01", Month, Month.AddDays(10), 500, "");
            var payment = store.AddPayment(Accountant, "SH-001", "", FinanceEntryKind.Payment, Month, 300, "T1", "", invoice.Id,
                new BriefAttachment("receipt.txt", [1, 2]));
            store.AddPayment(Accountant, "SH-001", "", FinanceEntryKind.Refund, Month, 40, "R1", "", invoice.Id, null);
            store.AddPayment(Accountant, "SH-001", "", FinanceEntryKind.Credit, Month, 50, "C1", "", invoice.Id, null);
            store.AddPayment(Accountant, "SH-002", "", FinanceEntryKind.Payment, Month, 25, "T2", "", null, null);
            Assert.Throws<ArgumentException>(() => store.AddPayment(Accountant, "SH-001", "AED", FinanceEntryKind.Payment,
                Month, 10, "wrong currency", "", null, null));
            Assert.Throws<ArgumentException>(() => store.VoidFinanceEntry(Admin, "SH-001", payment.Id, "Unauthorized"));
            Assert.Throws<ArgumentException>(() => store.VoidFinanceEntry(Accountant, "SH-001", invoice.Id, "Still has transactions"));
            Assert.Throws<ArgumentException>(() => store.UpdateAccounting("SH-001", 200, "EGP", 20));
            var balances = store.BuildMonthlyReport(Accountant, new(MonthlyReportKind.Balances, Month, Day));
            Assert.Contains(balances.Rows, row => row.ProjectId == "SH-001" && row.Values[8] == "360.00" && row.Values[10] == "590.00");
            var collections = store.BuildMonthlyReport(Accountant, new(MonthlyReportKind.Collections, Month, Day));
            Assert.Contains(collections.Summary, line => line.Contains("EGP") && line.Contains("cash 260.00") && line.Contains("credits 50.00"));
            Assert.Contains(collections.Summary, line => line.Contains("AED") && line.Contains("cash 25.00"));
            Assert.Empty(store.BuildMonthlyReport(Accountant, new(MonthlyReportKind.Intake, Month, Day)).Rows);
            store.VoidFinanceEntry(Accountant, "SH-001", payment.Id, "Reference duplicated");
        }
        using var reloaded = new DemoStore(StorePath);
        var saved = reloaded.Projects.Single(project => project.Id == "SH-001");
        Assert.Equal(60m, saved.EffectivePaid);
        Assert.Equal("Reference duplicated", saved.Finance!.Payments.First().Void!.Reason);
        Assert.Equal(new byte[] { 1, 2 }, saved.Finance.Payments.First().Receipt!.Content);
        var corrected = reloaded.BuildMonthlyReport(Accountant, new(MonthlyReportKind.Collections, Month, Day));
        Assert.Contains(corrected.Rows, row => row.Values[4] == "Correction" && row.Values[8] == "-300.00");
    }

    [Fact]
    public void AcceptedQuotationRevisionReplacesFeeAndReportsOnlyOneAcceptedAmount()
    {
        Seed(new Project("SH-001", "Job", "Agency", "Egypt", "", "", Month, []));
        using var store = new DemoStore(StorePath);
        ProjectQuotation Quote(decimal price, Guid? previous = null) =>
            store.AddQuotation(Accountant, "SH-001", "", "Q-1", Day, "Scope", [new("Design", 2, price)], null, null, previous);
        void Accept(ProjectQuotation quote)
        {
            foreach (var state in new[] { QuotationStatus.ReadyForApproval, QuotationStatus.Issued, QuotationStatus.Accepted })
                store.SetQuotationStatus(Accountant, "SH-001", quote.Id, state, Day);
        }
        var first = Quote(100);
        Accept(first);
        var second = Quote(150, first.Id);
        Assert.Equal(200, store.Projects.Single().EffectiveFee);
        Accept(second);
        var project = store.Projects.Single();
        Assert.Equal(300, project.EffectiveFee);
        Assert.Equal(QuotationStatus.Superseded, project.Finance!.Quotations[0].Status);
        Assert.Equal(2, project.Finance.Quotations[1].Version);
        var report = store.BuildMonthlyReport(Accountant, new(MonthlyReportKind.Quotations, Month, Day));
        Assert.Single(report.Rows, row => row.Values[4] == "Accepted work" && row.Values[7] == "300.00");
    }

    [Fact]
    public void AgencyOverviewSeparatesNewIntakeFromEarlierWorkAndRespectsCutoff()
    {
        var start = Month.AddMonths(-1);
        var end = start.AddDays(12);
        Project Job(int id, string agency, int received, DateOnly? delivered = null) =>
            new($"SH-{id:000}", $"Job {id}", agency, "Egypt", "", "", start.AddDays(received), [], DeliveredOn: delivered);
        Seed(Job(1, "BigBuzz", 0), Job(2, " bigbuzz ", 12, end), Job(3, "BigBuzz", -3, start),
            Job(4, "BigBuzz", 13), Job(5, "BigBuzz", -8, start.AddDays(-1)), Job(6, "Other", 2));
        using var store = new DemoStore(StorePath);
        var filter = new MonthlyReportFilter(MonthlyReportKind.Pipeline, start, end);
        var report = store.BuildMonthlyReport(Admin, filter);
        Assert.Equal(2, report.Overview!.Groups.Length);
        Assert.Equal(new[] { 2, 1, 2, 1 }, report.Overview.Groups.First().Counts);
        var agency = store.BuildMonthlyReport(Admin, filter with { Agency = "BIGBUZZ" });
        Assert.Equal(3, agency.Rows.Length);
        Assert.Single(agency.Overview!.Groups);
        var path = Path.Combine(directory, "report.csv");
        DemoStore.WriteMonthlyReportCsv(path, filter, report);
        Assert.Contains("New projects", File.ReadAllText(path));
    }

    [Fact]
    public void SharedWorkCountsOnceInPipelineAndSnapshotsPreserveEarlierFigures()
    {
        var received = Month.AddDays(-3);
        Seed(new Project("SH-001", "Shared", "Agency", "Egypt", "", "", received, [], Lead: "Mariam",
            Contributors: ["Omar"], Due: Day, InitialDeadline: Month.AddDays(-1), AssignedOn: received, DeliveredOn: Day));
        var filter = new MonthlyReportFilter(MonthlyReportKind.Pipeline, Month, Day);
        Guid original;
        using (var store = new DemoStore(StorePath))
        {
            var pipeline = store.BuildMonthlyReport(Admin, filter);
            Assert.Single(pipeline.Rows);
            Assert.Contains(pipeline.Summary, line => line.Contains("1 delivered"));
            var team = store.BuildMonthlyReport(Admin, filter with { Kind = MonthlyReportKind.Team });
            Assert.Equal(2, team.Rows.Length);
            Assert.Equal(2, team.Overview!.Groups.Length);
            Assert.All(team.Overview.Groups, member => Assert.Equal(1, member.Counts[0]));
            var lead = Assert.Single(team.Overview.Groups, member => member.Counts[4] == 1);
            Assert.Contains("(0/1)", lead.Rates[0]);
            var timing = store.BuildMonthlyReport(Admin, filter with { Kind = MonthlyReportKind.Kpis });
            Assert.Contains("(1/1)", timing.Overview!.Groups.Single().Rates[1]);
            Assert.Single(team.Rows, row => row.Values[13] == "Yes");
            Assert.Throws<ArgumentException>(() => store.BuildMonthlyReport(Accountant, filter));
            original = store.SaveReportSnapshot(Admin, filter, pipeline, null, "").Id;
            store.RecordProjectHold(Admin, "SH-001", Month, Day, "Client requested a pause");
            var revised = store.BuildMonthlyReport(Admin, filter);
            Assert.Contains("Client requested a pause", revised.Rows.Single().Values[14]);
            store.SaveReportSnapshot(Admin, filter, revised, original, "Hold confirmed");
        }
        using var reloaded = new DemoStore(StorePath);
        var snapshots = reloaded.ReportSnapshots(Admin);
        Assert.Equal(2, snapshots.Length);
        Assert.Equal(new[] { 0, 1, 1, 0 }, snapshots[1].Report.Overview!.Groups.Single().Counts);
        Assert.Equal(original, snapshots[0].Revises);
        Assert.Equal("", snapshots[1].Report.Rows.Single().Values[14]);
        Assert.Empty(reloaded.ReportSnapshots(Accountant));
    }

    private void Seed(params Project[] projects) => File.WriteAllText(StorePath, JsonSerializer.Serialize(projects));
}
