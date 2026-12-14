using System.IO;
using System.Text;
using Xunit;

namespace StudioHub.Tests;

public class AccountingCsvTests
{
    [Fact]
    public void Write_IncludesProjectsCurrencyTotalsAndSanitizesFormulas()
    {
        var projects = new[]
        {
            new Project(
                Id: "SH-001",
                Title: "=SUM(A1:A2)",
                Client: "Acme \"Studio\"",
                Region: "Egypt",
                Brief: "Brief",
                MissingDetails: "",
                Received: new DateOnly(2026, 4, 2),
                Attachments: [],
                Lead: "Mariam",
                Due: new DateOnly(2026, 4, 20),
                InitialDeadline: new DateOnly(2026, 4, 18),
                DeliveredOn: new DateOnly(2026, 4, 19),
                Fee: 10000m,
                FeeCurrency: "EGP",
                PaidAmount: 4000m),
            new Project(
                Id: "SH-002",
                Title: "Gulf Expo",
                Client: "@Client",
                Region: "UAE",
                Brief: "Brief 2",
                MissingDetails: "",
                Received: new DateOnly(2026, 4, 5),
                Attachments: [],
                Fee: 5000m,
                FeeCurrency: "AED",
                PaidAmount: null)
        };

        string tempFile = Path.Combine(Path.GetTempPath(), $"studiohub-csv-{Guid.NewGuid():N}.csv");
        try
        {
            AccountingCsv.Write(tempFile, projects);
            string csv = File.ReadAllText(tempFile, Encoding.UTF8);
            var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(5, lines.Length);
            Assert.StartsWith("Project ID,Project,Client or agency,", lines[0]);
            Assert.Contains("\"'=SUM(A1:A2)\"", lines[1]);
            Assert.Contains("\"Acme \"\"Studio\"\"\"", lines[1]);
            Assert.Contains("2026-04-18", lines[1]);
            Assert.Contains("10000.00,4000.00,6000.00", lines[1]);
            Assert.Contains("\"'@Client\"", lines[2]);
            Assert.Contains("\"Monthly total\"", lines[3]);
            Assert.Contains("\"AED\",5000.00,0.00,5000.00", lines[3]);
            Assert.Contains("\"EGP\",10000.00,4000.00,6000.00", lines[4]);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void CurrencyTotals_Calculate_GroupsAndOrdersByCurrency()
    {
        var projects = new[]
        {
            new Project("SH-001", "P1", "C1", "Egypt", "B", "", new DateOnly(2026, 4, 1), [], Fee: 100m, FeeCurrency: "EGP", PaidAmount: 40m),
            new Project("SH-002", "P2", "C2", "Egypt", "B", "", new DateOnly(2026, 4, 1), [], Fee: 200m, FeeCurrency: "EGP", PaidAmount: 100m),
            new Project("SH-003", "P3", "C3", "UAE", "B", "", new DateOnly(2026, 4, 1), [], Fee: 300m, FeeCurrency: "AED", PaidAmount: 50m),
            new Project("SH-004", "P4", "C4", "KSA", "B", "", new DateOnly(2026, 4, 1), [])
        };

        var totals = CurrencyTotals.Calculate(projects).ToArray();

        Assert.Equal(2, totals.Length);
        Assert.Equal(new CurrencyTotals("AED", 300m, 50m), totals[0]);
        Assert.Equal(250m, totals[0].Remaining);
        Assert.Equal(new CurrencyTotals("EGP", 300m, 140m), totals[1]);
        Assert.Equal(160m, totals[1].Remaining);
    }
}
