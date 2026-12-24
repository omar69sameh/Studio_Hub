using System.IO;
using System.Net.Http;
using System.Text.Json;
using SkiaSharp;
using Xunit;

namespace StudioHub.Tests;

public class OfflineBriefPipelineTests : TemporaryStoreTest
{
    private static string Reply(string id, string excerpt, string? statement = null, string[]? missing = null) =>
        JsonSerializer.Serialize(new
        {
            findings = new[] { new { sourceId = id, category = "Requirements", excerpt, statement } },
            unreadableSourceIds = Array.Empty<string>(), missing = missing ?? [], conflicts = Array.Empty<string>()
        });

    private static Task<BriefDraft> Analyze(string text, BriefAttachment[] files,
        Func<string, byte[][], string> infer) =>
        OllamaBriefSummary.AnalyzeAsync(text, files, new Progress<string>(), CancellationToken.None, null,
            (input, images, _) => Task.FromResult(infer(input, images)));

    [Fact]
    public async Task UsesOriginalTypographyAndRejectsChangedValues()
    {
        var draft = await Analyze("Zone A — Oak’s finish 6.5 m", [], (_, _) => Reply("S1", "Zone A - Oak's finish 6.5 m"));
        Assert.Equal("Zone A — Oak’s finish 6.5 m", Assert.Single(draft.Analysis.Findings).Excerpt);
        Assert.False(OllamaBriefSummary.ContainsQuote("Ramp — 6.5 m", "Ramp - 6 m"));
        Assert.False(OllamaBriefSummary.ContainsQuote("Ramp — 6.5 m", "Ramp - 6.5 cm"));
    }

    [Fact]
    public async Task DuplicateCaptionedFiguresAreFlaggedAndBothPagesRemainCitable()
    {
        using var stream = new MemoryStream();
        using var bitmap = new SKBitmap(800, 400);
        bitmap.Erase(SKColors.RoyalBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using (var pdf = SKDocument.CreatePdf(stream))
        {
            using var paint = new SKPaint { Color = SKColors.Black };
            using var font = new SKFont(SKTypeface.Default, 12);
            for (int i = 1; i <= 2; i++)
            {
                var canvas = pdf.BeginPage(600, 800);
                canvas.DrawImage(image, new SKRect(30, 30, 570, 300), new SKSamplingOptions(SKFilterMode.Linear));
                canvas.DrawText("Figure " + i, 20, 330, SKTextAlign.Left, font, paint);
                for (int j = 0; j < 15; j++)
                    canvas.DrawText("Project reference requirement " + j, 20, 360 + j * 20, SKTextAlign.Left, font, paint);
                pdf.EndPage();
            }
            pdf.Close();
        }
        var draft = await Analyze("", [new("test.pdf", stream.ToArray())], (_, images) =>
        {
            using var figure = SKBitmap.Decode(Assert.Single(images));
            Assert.True(figure.Width > figure.Height);
            return Reply("S1", "Figure 1");
        });
        Assert.Equal(2, draft.Analysis.Sources.Length);
        Assert.Contains("repeats the embedded image from page 1", draft.Text);
    }

    [Theory]
    [InlineData("Floor plan", "The desk faces the stair", 1, true)]
    [InlineData("Floor plan", "The wall is 8 m wide", 1, false)]
    [InlineData("Site plan", null, 1, false)]
    [InlineData("Material reference", "The desk faces the stair", 0, false)]
    public async Task DrawingRetryKeepsTextAndBindsOnlyToTheMissedPlan(string label, string? result,
        int expectedCalls, bool accepted)
    {
        using var stream = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(stream))
        {
            var canvas = pdf.BeginPage(600, 800);
            using var paint = new SKPaint { Color = SKColors.Black };
            using var font = new SKFont(SKTypeface.Default, 12);
            canvas.DrawText(label, 10, 35, SKTextAlign.Left, font, paint);
            pdf.EndPage();
            pdf.Close();
        }
        int calls = 0;
        byte[]? sent = null;
        var draft = await OllamaBriefSummary.AnalyzeAsync("", [new("plan.pdf", stream.ToArray())],
            new Progress<string>(), CancellationToken.None, null, (_, images, _) =>
            {
                sent = Assert.Single(images);
                return Task.FromResult(Reply("S1", label));
            }, (picture, _) =>
            {
                calls++;
                Assert.Same(sent, picture);
                if (result == null) throw new HttpRequestException();
                return Task.FromResult<string?>(result);
            });
        Assert.Equal(expectedCalls, calls);
        Assert.Equal(accepted, draft.Analysis.Findings.Any(f => f.ImageEvidence && f.SourceId == "S1"));
        Assert.Contains(label, draft.Text);
        Assert.DoesNotContain("8 m wide", draft.Text);
        Assert.Null(draft.SuggestedDeadline);
    }

    [Fact]
    public async Task VisualMapRejectsSwapsAndUnverifiedMeasurements()
    {
        using var bitmap = new SKBitmap(160, 160);
        bitmap.Erase(SKColors.White);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var draft = await Analyze("Oak desk", [new("plan.png", encoded.ToArray()), new("render.png", encoded.ToArray())],
            (input, pictures) =>
            {
                Assert.Equal(2, pictures.Length);
                Assert.Contains("Image 1 => S2", input);
                Assert.Contains("Image 2 => S3", input);
                return """
                    {"visuals":[{"image":2,"sourceId":"S2","observation":"Swapped label"},
                     {"image":1,"sourceId":"S2","observation":"Door 9 m"},
                     {"image":1,"sourceId":"S2","observation":"Desk faces entrance"},
                     {"image":2,"sourceId":"S3","observation":"Warm wall lighting"}],
                     "findings":[{"sourceId":"S1","category":"Requirements","excerpt":"Oak desk"}],
                     "unreadableSourceIds":[],"missing":[],"conflicts":[]}
                    """;
            });
        Assert.Contains("Desk faces entrance [S2]", draft.Text);
        Assert.Contains("Warm wall lighting [S3]", draft.Text);
        Assert.DoesNotContain("Swapped", draft.Text);
        Assert.DoesNotContain("9 m", draft.Text);
        Assert.All(draft.Analysis.Sources.Skip(1), source => Assert.Equal("Partial", source.Status));
        Assert.Null(draft.SuggestedDeadline);
    }

    [Fact]
    public async Task MixedPageCannotTurnAnUnsupportedQuoteIntoAVisualClaim()
    {
        using var stream = new MemoryStream();
        using (var pdf = SKDocument.CreatePdf(stream))
        {
            var canvas = pdf.BeginPage(600, 800);
            using var paint = new SKPaint { Color = SKColors.Black };
            using var font = new SKFont(SKTypeface.Default, 12);
            canvas.DrawText("Small diagram", 10, 35, SKTextAlign.Left, font, paint);
            pdf.EndPage();
            pdf.Close();
        }
        var draft = await Analyze("", [new("sheet.pdf", stream.ToArray())], (_, _) => """
            {"visuals":[],"findings":[{"sourceId":"S1","category":"References","excerpt":"Unconfirmed 99 m"}],
            "unreadableSourceIds":[],"missing":[],"conflicts":[]}
            """);
        Assert.Empty(draft.Analysis.Findings);
        Assert.True(draft.Analysis.NeedsRetry);
    }

    [Theory]
    [InlineData("Footprint & Configuration 6,000 mm × 6,000 mm")]
    [InlineData("Ground Footprint 12,000 mm W × 5,000 mm D")]
    [InlineData("Circular Footprint 8,000 mm outer diameter")]
    [InlineData("Island Plot Footprint 10,000 mm W × 8,000 mm D")]
    [InlineData("Plot Dimensions 7,000 mm W × 4,000 mm D")]
    public void RecognizesLabelledFootprints(string row)
    {
        var checks = new BriefCompleteness();
        checks.Observe(row);
        checks.Observe("7. Deliverables & Project Milestones\nPhase Required Deliverable Schedule\nConcept Design 3D architectural renders (4 angles)");
        Assert.Equal(new[] { "Door dimensions", "Confirm the final submission date." },
            checks.Reconcile(["Door dimensions", "Booth dimensions", "Deliverables"], true));
    }

    [Fact]
    public void UnrelatedSizesAndEmptyTablesDoNotCompleteTheBrief()
    {
        var checks = new BriefCompleteness();
        checks.Observe("Door dimensions 1 m × 2 m\nDeliverables & Project Milestones\nPhase Required Deliverable Schedule");
        Assert.Equal(3, checks.Reconcile([], true).Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VerbatimFallbackIsPartialEvenWhenQwenHasNoVerifiedFindings(bool offline)
    {
        var draft = await Analyze("2. Dimensional specifications\nGround Footprint 6 m × 4 m", [],
            (_, _) => offline ? throw new HttpRequestException() : Reply("S1", "Footprint 99 m"));
        Assert.Equal(offline, draft.Analysis.InferenceInterrupted);
        Assert.Contains("6 m × 4 m", draft.Text);
        Assert.DoesNotContain("99 m", draft.Text);
        Assert.Contains("0 full · 1 partial · 0 unread", draft.Analysis.CoverageLabel);
        Assert.Null(draft.SuggestedDeadline);
    }

    [Fact]
    public async Task ContinuationTableSurvivesAnUnreadableResponseAndStopsAtNextSection()
    {
        var draft = await Analyze("Trade / System Detailed Requirement\nLighting: Concealed warm lights throughout.\n6. Visual mood\nUnrelated text", [],
            (_, _) => """{"findings":[],"unreadableSourceIds":["S1"],"missing":[],"conflicts":[]}""");
        Assert.Contains("Concealed warm lights", draft.Text);
        Assert.DoesNotContain("Unrelated text", draft.Text);
        Assert.Equal("Partial", Assert.Single(draft.Analysis.Sources).Status);
        Assert.Equal("S1", Assert.Single(draft.Analysis.Findings).SourceId);
    }

    [Fact]
    public async Task CondensesDisplayWithoutRemovingTheOriginalCitation()
    {
        var draft = await Analyze("Zone 1: Install five chairs along the wall.\nAdd two shelves", [],
            (_, _) => Reply("S1", "Install five chairs along the wall"));
        Assert.Equal(2, draft.Analysis.Findings.Length);
        Assert.Equal(2, draft.Text.Split("Install five chairs").Length);
        Assert.Contains("two shelves", draft.Text);
    }

    [Fact]
    public void SelectiveVisionPreservesLineDrawingsOnTextHeavyPages()
    {
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        {
            using var paint = new SKPaint { Color = SKColors.Black };
            using var font = new SKFont(SKTypeface.Default, 12);
            for (int p = 0; p < 2; p++)
            {
                var canvas = document.BeginPage(600, 800);
                for (int i = 1; i < 36; i++)
                    canvas.DrawText("Stand design specification number " + i, 20, i * 20, SKTextAlign.Left, font, paint);
                if (p == 1) canvas.DrawLine(50, 730, 550, 740, paint);
                document.EndPage();
            }
            document.Close();
        }
        var pages = BriefSourceReader.Read("", [new("plan.pdf", stream.ToArray())], [], CancellationToken.None,
            selectivePdfVision: true).ToArray();
        Assert.Null(pages[0].Picture);
        Assert.NotNull(pages[1].Picture);
    }

    [Fact]
    public void DensePdfPreservesDrawingDetail()
    {
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        {
            var canvas = document.BeginPage(600, 800);
            using var paint = new SKPaint { Color = SKColors.Black };
            using var font = new SKFont(SKTypeface.Default, 12);
            for (int i = 1; i < 36; i++)
                canvas.DrawText("Stand design specification number " + i, 20, i * 20, SKTextAlign.Left, font, paint);
            document.EndPage();
            document.Close();
        }
        var page = Assert.Single(BriefSourceReader.Read("", [new("dense.pdf", stream.ToArray())], [], CancellationToken.None));
        Assert.True(page.Text.Count(char.IsLetterOrDigit) >= 500);
        using var image = SKBitmap.Decode(page.Picture!);
        Assert.Equal(1500, image.Height);
    }

    [Fact]
    public async Task ReconcilesLateEvidenceAndKeepsUnrelatedQuestions()
    {
        int calls = 0;
        var text = "Oak desk\n" + new string('x', 8100);
        var draft = await Analyze(text, [new("next.txt", System.Text.Encoding.UTF8.GetBytes(
            "Dimensions: 6 m x 4 m\nDeliverables: 3 renders\n" + new string('b', 1200)))],
            (_, _) => ++calls == 1 ? Reply("S1", "Oak desk", missing: ["Dimensions", "Deliverables", "Door dimensions"])
                : Reply("S2", "Dimensions: 6 m x 4 m"));
        Assert.Equal(2, calls);
        Assert.Contains("Door dimensions", draft.Analysis.Missing);
        Assert.DoesNotContain("Dimensions", draft.Analysis.Missing);
        Assert.DoesNotContain("Deliverables", draft.Analysis.Missing);
        Assert.Contains(draft.Analysis.Missing, x => x.Contains("submission date"));
    }

    [Theory]
    [InlineData("S1","5 m", "5 m")]
    [InlineData("S9","6.5 m", "6.5 m")]
    [InlineData("S1","6.5 m", "6.5 cm")]
    public async Task RejectsUnsupportedNumbersUnitsAndSources(string id, string quote, string statement)
    {
        var draft = await Analyze("Entrance 6.5 m", [], (_, _) => Reply(id, quote, statement));
        Assert.Empty(draft.Analysis.Findings);
        Assert.True(draft.Analysis.NeedsRetry);
        Assert.Empty(draft.Text);
    }

    [Fact]
    public async Task UsesExactTextInsteadOfReversingInstruction()
    {
        var draft = await Analyze("Do not add a kiosk", [], (_, _) => Reply("S1", "Do not add a kiosk", "Add a kiosk"));
        Assert.Equal("Do not add a kiosk", Assert.Single(draft.Analysis.Findings).Statement);
    }

    [Fact]
    public async Task ImageOnlyRevisionRequiresReviewAndCannotSetDeadline()
    {
        using var bitmap = new SKBitmap(160, 160);
        bitmap.Erase(SKColors.White);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        BriefAttachment[] files = [new("rev.png", encoded.ToArray())];
        Assert.True(IntakeFacts.NeedsVisualReview(files));
        Assert.True(IntakeFacts.NeedsVisualReview([new("mixed.pdf", [])]));
        Assert.False(IntakeFacts.NeedsVisualReview([new("revision.txt", [])]));
        var draft = await Analyze("", files, (_, images) =>
        {
            Assert.Single(images);
            return """
            {"findings":[{"category":"Dates","sourceId":"S1","excerpt":"Final submission 2027-01-12",
            "dateType":"Final submission","dateIso":"2027-01-12","dateLiteral":"2027-01-12"}],
            "unreadableSourceIds":[],"missing":[],"conflicts":[]}
            """;
        });
        Assert.Null(draft.SuggestedDeadline);
        Assert.True(Assert.Single(draft.Analysis.Findings).ImageEvidence);
        Assert.Contains("Verify against the drawing", draft.Text);
    }

    [Fact]
    public void ArabicChecklistDistinguishesScopeFromMissingDeadline()
    {
        var checks = new BriefCompleteness();
        checks.Observe("أبعاد الجناح: 6 م × 4 م\nالتسليمات: 3 صور");
        Assert.Equal("تأكد من موعد التسليم النهائي.", Assert.Single(checks.Reconcile(["الأبعاد", "المخرجات"], true)));
        Assert.Empty(checks.Reconcile(["ما هي أبعاد الجناح؟"], false));
    }

    [Fact]
    public async Task UnsupportedFileDoesNotRestartInferenceOnEveryLogin()
    {
        var draft = await Analyze("", [new("file.unknown", [1])], (_, _) => throw new InvalidOperationException());
        Assert.False(draft.Analysis.InferenceInterrupted);
        Assert.True(draft.Analysis.NeedsRetry);
        Assert.Empty(draft.Text);
    }

    [Fact]
    public async Task InterruptedSecondBatchRetainsOnlyProvisionalEvidence()
    {
        int batches = 0;
        var draft = await Analyze("Oak desk" + new string(' ', 2) + new string('x', 8100),
            [new("next.txt", System.Text.Encoding.UTF8.GetBytes(new string('b', 1500)))],
            (_, _) => ++batches == 1 ? Reply("S1", "Oak desk") : throw new HttpRequestException());
        Assert.True(draft.Analysis.InferenceInterrupted);
        Assert.Null(draft.SuggestedDeadline);
        using var store = TestAccounts.Open(storePath);
        var id = store.Create("Study", "BigBuzz", "Egypt", false, "Oak desk", "", [], null, null, true).Id;
        store.SaveBriefAnalysis(id, draft, true);
        var project = store.Projects.Single(p => p.Id == id);
        Assert.True(project.BriefSummaryProvisional);
        Assert.True(project.BriefSummaryPending);
        Assert.Contains("Oak desk", project.BriefSummary);
    }

    [Fact]
    public void ChecksMeasurementsOnlyAgainstCitedText()
    {
        Assert.False(OllamaBriefSummary.SupportsMeasurements("Door 5 m", ["Door 6.5 m"]));
        Assert.False(OllamaBriefSummary.SupportsMeasurements("Door 5 cm", ["Door 5 m"]));
        Assert.True(OllamaBriefSummary.SupportsMeasurements("Door 5 m", ["Door 5 meters"]));
    }

    [Fact]
    public async Task FailedJobKeepsPreviewAndRecoversAfterRestart()
    {
        var failed = await Analyze("Oak desk", [], (_, _) => throw new HttpRequestException());
        Assert.Empty(failed.Text);
        string id;
        using (var store = TestAccounts.Open(storePath))
        {
            id = store.Create("Fern", "BigBuzz", "Egypt", false, "Oak desk", "", [], "Preview", null,
                summaryPending: true, provisionalSummary: true).Id;
            store.SaveBriefAnalysis(id, failed, true);
        }
        using var reopened = TestAccounts.Open(storePath);
        var pending = reopened.Projects.Single(p => p.Id == id);
        Assert.True(pending.BriefSummaryPending);
        Assert.Equal("Preview", pending.BriefSummary);
        var complete = await Analyze("Oak desk", [], (_, _) => Reply("S1", "Oak desk"));
        reopened.SaveBriefAnalysis(id, complete, true);
        var saved = reopened.Projects.Single(p => p.Id == id);
        Assert.False(saved.BriefSummaryPending);
        Assert.Contains("Oak desk", saved.BriefSummary);
    }
}
