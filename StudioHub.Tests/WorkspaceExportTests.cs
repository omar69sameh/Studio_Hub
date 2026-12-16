using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace StudioHub.Tests;

public sealed class WorkspaceExportTests
{
    [Fact]
    public void DesignerDownloadsOnceAndLeaveNeedsOnlyDates()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var store = new DemoStore(Path.Combine(dir.FullName, "projects.json"));
            var designer = store.Accounts.Single(account => account.Name == "Bassel");
            var today = DemoStore.CairoToday();
            var project = store.Create("Studio / booth", "BigBuzz", "Egypt", false, "Brief", "",
                [new("input.txt", [1]), new("input.txt", [2])], null, null);
            store.Assign(project.Id, designer.Name, [], today.AddDays(3));
            Assert.Equal(1, store.DownloadAssignments(designer, dir.FullName));
            var path = DemoStore.DesktopProjectPath(dir.FullName, project);
            Assert.Equal(7, Directory.GetDirectories(Path.Combine(path, "final submission")).Length);
            var file = Path.Combine(path, "Brief", "input.txt");
            File.WriteAllText(file, "Local changes");
            Assert.Equal(0, store.DownloadAssignments(designer, dir.FullName));
            Assert.Equal("Local changes", File.ReadAllText(file));
            Assert.True(File.Exists(Path.Combine(path, "Brief", "input (2).txt")));
            Assert.Null(store.RequestLeave(designer, today, today, "", null).Evidence);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void MonthlyExportsAndInvoiceUseCurrentProjectData()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var store = new DemoStore(Path.Combine(dir.FullName, "projects.json"));
            var admin = store.Accounts.First(account => account.Role == DemoRole.Admin);
            var day = DemoStore.CairoToday();
            var project = store.Create("Gallery & Exhibit", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
            project = store.Assign(project.Id, "Bassel", [], day.AddDays(1));
            string? inspect = Environment.GetEnvironmentVariable("STUDIO_HUB_EXPORT_TEST");
            foreach (var kind in new[] { MonthlyReportKind.Team, MonthlyReportKind.Pipeline })
            {
                var path = Path.Combine(dir.FullName, $"{kind}.xlsx");
                store.ExportMonthlyExcel(admin, new(kind, new DateOnly(day.Year, day.Month, 1), day), path);
                using var archive = ZipFile.OpenRead(path);
                Assert.Contains(archive.Entries.Where(entry => entry.FullName.StartsWith("xl/worksheets/")), entry =>
                {
                    using var input = entry.Open();
                    return XElement.Load(input).Value.Contains(project.Title);
                });
                if (inspect != null) File.Copy(path, Path.Combine(inspect, $"{kind}.xlsx"), true);
            }
            var billed = project with { Fee = 12345, FeeCurrency = "EGP", PaidAmount = 500 };
            var invoice = InvoicePdf.Fill(billed).ToString();
            Assert.Contains("Gallery &amp; Exhibit", invoice);
            Assert.Contains("11,845.00", invoice);
            Assert.DoesNotContain("{{client}}", invoice);
            if (inspect != null) InvoicePdf.Export(billed, Path.Combine(inspect, "test-invoice.pdf"));
        }
        finally { dir.Delete(true); }
    }
}
