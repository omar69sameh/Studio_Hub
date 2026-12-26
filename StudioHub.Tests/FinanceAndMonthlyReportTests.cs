using System.IO;
using System.Text.Json;
using Xunit;

namespace StudioHub.Tests;

public sealed class FinanceAndMonthlyReportTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("studiohub-reports-").FullName;
    private static readonly DemoAccount Accountant = TestAccounts.Find("accountant@studiohub.example")!;
    private static readonly DemoAccount Admin = TestAccounts.Find("admin@studiohub.example")!;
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
            Assert.Equal(new[] { "—", "—" }, lead.Rates);
            var timing = store.BuildMonthlyReport(Admin, filter with { Kind = MonthlyReportKind.Kpis });
            Assert.Single(timing.Overview!.Groups.Single().Rates);
            Assert.Single(team.Rows, row => row.Values[13] == "Yes");
            Assert.Equal(pipeline.Rows.Single().Values, store.BuildMonthlyReport(Accountant, filter).Rows.Single().Values);
            Assert.Equal(team.Rows.Length, store.BuildMonthlyReport(Accountant, filter with { Kind = MonthlyReportKind.Team }).Rows.Length);
            Assert.Throws<ArgumentException>(() => store.BuildMonthlyReport(Accountant with { CustomPermissions = Permission.FinanceReports }, filter));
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
        Assert.Equal(snapshots.Select(s => s.Id), reloaded.ReportSnapshots(Accountant).Select(s => s.Id));
        Assert.Empty(reloaded.ReportSnapshots(Accountant with { CustomPermissions = Permission.FinanceReports }));
    }

    [Fact]
    public void ContractReportTracksSeparateContractsAndRetainsLinkedHistory()
    {
        Seed(new Project("SH-001", "Earlier project", "BigBuzz", "Egypt", "", "", Month.AddDays(-1), []),
             new Project("SH-002", "New project", " bigbuzz ", "Egypt", "", "", Month, [], DeliveredOn: Day),
             new Project("SH-003", "Legacy project", "BigBuzz", "Egypt", "", "", Month, []),
             new Project("SH-004", "Other agency", "Another agency", "Egypt", "", "", Month, []));
        var filter = new MonthlyReportFilter(MonthlyReportKind.Contracts, Month, Day, Agency: "BigBuzz");
        Guid retained;
        using (var store = new DemoStore(StorePath))
        {
            Assert.Throws<ArgumentException>(() => store.SaveContract(Accountant, null, "BigBuzz", "Retainer"));
            store.SaveContract(Admin, null, "BigBuzz", "Retainer");
            store.SaveContract(Admin, null, "BigBuzz", "Launch");
            store.SaveContract(Admin, null, "BigBuzz", "Unused");
            var retainer = store.Contracts.Single(contract => contract.Name == "Retainer");
            var launch = store.Contracts.Single(contract => contract.Name == "Launch");
            var unused = store.Contracts.Single(contract => contract.Name == "Unused");
            retained = retainer.Id;
            store.SetProjectContract(Admin, "SH-001", retained);
            store.SetProjectContract(Admin, "SH-002", launch.Id);
            Assert.Throws<ArgumentException>(() => store.SetProjectContract(Admin, "SH-004", retained));
            Assert.Throws<ArgumentException>(() => store.SaveContract(Admin, retained, "Another agency", "Retainer"));
            store.SaveContract(Admin, retained, "BigBuzz", "Annual retainer");
            store.DeleteContract(Admin, retained);
            store.DeleteContract(Admin, unused.Id);
            Assert.Throws<ArgumentException>(() => store.SetProjectContract(Admin, "SH-003", retained));
            var created = store.Create("Intake project", "BigBuzz", "Egypt", false, "Brief", "", [], null, null,
                contractId: launch.Id);
            Assert.Equal(launch.Id, created.ContractId);
        }

        using var reloaded = new DemoStore(StorePath);
        Assert.Equal(2, reloaded.Contracts.Count);
        Assert.True(reloaded.Contracts.Single(contract => contract.Id == retained).Archived);
        var report = reloaded.BuildMonthlyReport(Admin, filter);
        Assert.Equal(4, report.Rows.Length);
        Assert.Contains(report.Overview!.Groups, group => group.Name.Contains("Annual retainer (archived)") &&
            group.Counts.SequenceEqual([0, 1, 0, 1]));
        Assert.Contains(report.Overview.Groups, group => group.Name.EndsWith("Launch") && group.Counts.SequenceEqual([2, 0, 1, 1]));
        Assert.Contains(report.Overview.Groups, group => group.Name.EndsWith("No contract linked") && group.Counts[0] == 1);
        Assert.Equal(retained.ToString(), report.Rows.Single(row => row.ProjectId == "SH-001").GroupKey);
    }

    [Fact]
    public void BulkAssignmentValidatesEveryProjectBeforeSaving()
    {
        Seed(new Project("SH-001", "First", "BigBuzz", "Egypt", "", "", Month, []),
             new Project("SH-002", "Second", " bigbuzz ", "Egypt", "", "", Month, []),
             new Project("SH-003", "Other agency", "Other", "Egypt", "", "", Month, []));
        Guid id;
        using (var store = new DemoStore(StorePath))
        {
            store.SaveContract(Admin, null, "BigBuzz", "Annual retainer");
            id = Assert.Single(store.Contracts).Id;
            Assert.Throws<ArgumentException>(() => store.SetProjectContracts(Admin, ["SH-001", "SH-003"], id));
            Assert.Null(store.Projects.Single(project => project.Id == "SH-001").ContractId);
            Assert.Throws<ArgumentException>(() => store.SetProjectContracts(Accountant, ["SH-001"], id));
            store.SetProjectContracts(Admin, ["SH-001", "SH-002"], id);
        }

        using var reloaded = new DemoStore(StorePath);
        var report = reloaded.BuildMonthlyReport(Admin, new(MonthlyReportKind.Contracts, Month, Day, Agency: "BigBuzz"));
        Assert.Equal(2, Assert.Single(report.Overview!.Groups).Counts[0]);
        Assert.Null(reloaded.Projects.Single(project => project.Id == "SH-003").ContractId);
    }

    [Theory]
    [InlineData(" cubes ", "Cubes", true)]
    [InlineData("TEB", "TEB", true)]
    [InlineData("Big Buzz", "BigBuzz", false)]
    [InlineData("Deal", "Deal", false)]
    [InlineData("Target", "Target", false)]
    public void AgencyIntakeRoutesOnlyCubesAndTebToTheCreativeLead(string agency, string label, bool creative)
    {
        Seed();
        using var store = new DemoStore(StorePath);
        var project = store.Create("New project", agency, "Egypt", false, "Brief", "", [], null, null);
        Assert.Equal(label, project.Client);
        Assert.Equal(creative ? ProductionRoute.CreativeFirst : ProductionRoute.Undecided, project.EffectiveRoute);
        if (creative)
        {
            Assert.Equal("person-harhash", project.Routing!.LeadId);
            Assert.Null(project.Routing.Due);
            Assert.Single(project.RoutingHistory!);
            Assert.Contains(project.Notices!, notice => notice.Kind == ProjectNoticeKind.CreativeAssigned);
            Assert.True(DemoStore.CanOpenCreative(project, TestAccounts.Find("creative@studiohub.example")!));
        }
    }

    private void Seed(params Project[] projects) => File.WriteAllText(StorePath, JsonSerializer.Serialize(projects));
}
