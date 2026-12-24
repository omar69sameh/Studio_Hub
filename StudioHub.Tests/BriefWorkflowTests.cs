using System.IO;
using System.IO.Compression;
using SkiaSharp;
using Xunit;

namespace StudioHub.Tests;

public class BriefWorkflowTests
{
    private static Project Example(string text) =>
        new("test", "Test", "Example", "Local", text, "", new DateOnly(2026, 1, 1), []);

    private static BriefVersion Version(int number, string text, params BriefAttachment[] files) =>
        new(Guid.NewGuid(), number, "test", DateTimeOffset.UtcNow, BriefVersionStatus.Confirmed,
            text, "Updated plan", Attachments: files);

    private static BriefAttachment Plan(bool changed)
    {
        using var bitmap = new SKBitmap(240, 240);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black };
        if (changed) canvas.DrawRect(190, 18, 36, 20, paint);
        using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new("plan.png", image.ToArray());
    }

    [Fact]
    public void DrawingWithoutTextIdentifiesChangedCornerAndExactRepeat()
    {
        var original = Plan(false);
        Assert.Contains("upper right", Assert.Single(DrawingComparison.Compare(original, Plan(true))));
        Assert.Contains("Identical", Assert.Single(DrawingComparison.Compare(original, original)));
    }

    [Fact]
    public void DetectsRemovedAndAddedPdfSheets()
    {
        BriefAttachment Sheets(int count)
        {
            using var stream = new MemoryStream();
            using var pdf = SKDocument.CreatePdf(stream);
            for (int i = 0; i < count; i++)
            {
                pdf.BeginPage(200, 200).Clear(SKColors.White);
                pdf.EndPage();
            }
            pdf.Close();
            return new("test.pdf", stream.ToArray());
        }
        var one = Sheets(1);
        var two = Sheets(2);
        Assert.Contains("Page 2 · removed", Assert.Single(DrawingComparison.Compare(two, one)));
        Assert.Contains("Page 2 · added", Assert.Single(DrawingComparison.Compare(one, two)));
    }

    [Fact]
    public void HistoryIncludesReplacedFileEvenWhenTextIsUnchanged()
    {
        var a = Version(1, "Same", Plan(false), new BriefAttachment("keep.txt", [1]));
        var b = Version(2, "Same", Plan(true)) with { Status = BriefVersionStatus.Proposed, AffectedOutputs = "Recheck kiosk" };
        string result = DemoStore.CompareBriefVersions(a, b);
        Assert.Contains("Updated file · plan.png", result);
        Assert.Contains("Recheck kiosk", result);
        Assert.DoesNotContain("keep.txt", result);
    }

    [Fact]
    public void ChecksZipNamesAndUsesOnlyConfirmedRevision()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var name in new[] { "renders/front.JPG", "renders/rear.png", "model/scene.max" })
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.WriteByte(1);
            }
        }
        const string revised = "Deliverables\n• 4 renders\n• 3ds Max file\n• Optional video\n\nInformation to confirm\nPDF";
        var project = Example("Deliverables: video") with
        {
            BriefVersions = [Version(2, revised), Version(3, "Deliverables: video") with { Status = BriefVersionStatus.Proposed }],
            BriefSummary = revised
        };
        var check = SubmissionPreflight.Check(project, [new("project.zip", stream.ToArray())]);
        Assert.Contains("Brief v2", check);
        Assert.Contains("2 of 4", check);
        Assert.Contains("3ds Max (1)", check);
        Assert.DoesNotContain("Video", check);
        Assert.DoesNotContain("PDF", check);
    }

    [Fact]
    public void InvalidPackageIsAdvisory()
    {
        var check = SubmissionPreflight.Check(Example("Deliverables: PDF"), [new("bad.zip", [0,1,2])]);
        Assert.Contains("0 of 1", check);
        Assert.Contains("unreadable", check);
    }

    [Fact]
    public void HighlightsPreserveManualTextAndDoNotRepeatInstructions()
    {
        BriefAnalysis report = new([], [
            new("Requirements","Ground Footprint 12 m × 5 m (60\nm²)","S1",""),
            new("Overview",new string('a', 1000),"S1",""),
            new("Deliverables","4 renders","S1",""),
            new("Requirements","Must include accessible entrance","S1",""),
            new("Scope","Must include accessible entrance","S2","")],
            [], ["Confirm date."], [], null, ["Confirm date?"]);
        var text = OllamaBriefSummary.FormatSummary(report);
        var project = Example("") with { BriefSummary = text, Analysis = report };
        Assert.StartsWith("Deliverables", text);
        Assert.Equal(2, text.Split("Must include").Length);
        Assert.Equal(2, text.Split("Confirm date").Length);
        Assert.Contains("4 renders", OllamaBriefSummary.DesignerHighlights(project));
        Assert.Contains("(60 m²)", OllamaBriefSummary.DesignerHighlights(project));
        Assert.Null(OllamaBriefSummary.DesignerHighlights(project with { BriefSummary = text + " edits" }));
        Assert.Null(OllamaBriefSummary.DesignerHighlights(project with { BriefVersions = [Version(2,text)] }));
    }
}
