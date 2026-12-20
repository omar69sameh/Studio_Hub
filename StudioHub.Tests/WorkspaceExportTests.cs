using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace StudioHub.Tests;

public sealed class WorkspaceExportTests
{
    [Fact]
    public void ReviewsShareFeedbackAndKeepPipelineAndMemberNotesIndependentInExcel()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var data = Path.Combine(dir.FullName, "projects.json");
            File.WriteAllText(data, "[]");
            var today = DemoStore.CairoToday();
            var pipeline = new MonthlyReportFilter(MonthlyReportKind.Pipeline, new(today.Year, today.Month, 1), today);
            var team = pipeline with { Kind = MonthlyReportKind.Team };
            using (var store = new DemoStore(data))
            {
                var ziad = store.Accounts.Single(item => item.Name == "Ziad");
                var rashidi = store.Accounts.Single(item => item.Name == "Rashidi");
                var bassel = store.Accounts.Single(item => item.Name == "Bassel");
                var ruba = store.Accounts.Single(item => item.Name == "Ruba");
                var project = store.Create("Gallery", "BigBuzz", "Egypt", false, "Brief", "", [], null, null);
                store.Assign(project.Id, "Bassel", ["Ruba"], today.AddDays(2));
                Assert.Throws<ArgumentException>(() => store.SaveMonthlyReviews(bassel, pipeline, []));
                Assert.Throws<ArgumentException>(() => store.SaveMonthlyReviews(ziad, pipeline, [new(project.Id, "", "Maybe", "")]));
                store.SaveMonthlyReviews(ziad, pipeline, [new(project.Id, "", "Positive", "Agency note")]);
                Assert.All(store.BuildMonthlyReport(rashidi, team).Rows, row => Assert.Equal("Positive", row.Values[^2]));
                store.SaveMonthlyReviews(rashidi, team, [new(project.Id, bassel.PersonId, "Negative", "Bassel note"),
                    new(project.Id, ruba.PersonId, "Negative", "Ruba note")]);
                store.SaveMonthlyReviews(ziad, team with { PersonId = bassel.PersonId },
                    [new(project.Id, bassel.PersonId, "Negative", "Updated note")]);
            }
            using var reopened = new DemoStore(data);
            var admin = reopened.Accounts.First(item => item.Role == DemoRole.Admin);
            foreach (var filter in new[] { pipeline, team })
            {
                var report = reopened.BuildMonthlyReport(admin, filter);
                Assert.All(report.Overview!.Groups, group => Assert.Equal(new[] { "0%", "100%" }, group.Rates));
                var path = Path.Combine(dir.FullName, filter.Kind + ".xlsx");
                reopened.ExportMonthlyExcel(admin, filter, path);
                using var archive = ZipFile.OpenRead(path);
                var sheets = archive.Entries.Where(item => item.FullName.StartsWith("xl/worksheets/"))
                    .Select(item => { using var stream = item.Open(); return XElement.Load(stream); }).ToArray();
                using var template = ExportTemplates.Open(filter.Kind + "-1");
                var original = XElement.Load(template);
                var x = original.Name.Namespace;
                var pattern = original.Element(x + "sheetData")!.Elements().Last();
                var rows = sheets.SelectMany(sheet => sheet.Descendants(x + "row"))
                    .Where(row => row.Value.Contains("Gallery")).ToArray();
                Assert.Equal(filter == pipeline ? 1 : 2, rows.Length);
                foreach (var row in rows)
                {
                    Assert.Equal(pattern.Elements().Select(cell => (string?)cell.Attribute("s")),
                        row.Elements().Select(cell => (string?)cell.Attribute("s")));
                    var values = row.Elements().Select(cell => cell.Value).ToArray();
                    Assert.Equal("Negative", values[4]);
                    if (filter == pipeline) Assert.Equal("Agency note", values[6]);
                    else Assert.Equal(values[0] == "Bassel" ? "Updated note" : "Ruba note", values[5]);
                }
            }
        }
        finally { dir.Delete(true); }
    }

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
