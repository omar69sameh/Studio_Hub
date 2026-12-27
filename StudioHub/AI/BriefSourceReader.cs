using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using PDFtoImage;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace StudioHub;

public sealed record BriefSourceLocation(int AttachmentIndex, string? ArchiveEntry = null, int? Page = null, string? MediaEntry = null);
internal sealed record BriefSource(string Label, string Text, byte[]? Picture = null, BriefSourceLocation? Location = null, int? RepeatedFigurePage = null);
internal sealed record BriefReadIssue(string Label, BriefSourceLocation Location, string Message);

internal static class BriefSourceReader
{
    private const long MaxExpandedBytes = 64 * 1024 * 1024;
    private const int MaxPictureDimension = 1500;
    private static readonly XNamespace WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    internal static IEnumerable<BriefSource> Read(string brief, IEnumerable<BriefAttachment> attachments,
        ICollection<string> warnings, CancellationToken token, bool includePictures = true, ICollection<BriefReadIssue>? issues = null, bool selectivePdfVision = false)
    {
        if (!string.IsNullOrWhiteSpace(brief))
            yield return new BriefSource("Pasted brief", brief.Trim(), Location: new(-1));

        foreach (var (attachment, index) in attachments.Select((item, index) => (item, index)))
        {
            token.ThrowIfCancellationRequested();
            var location = new BriefSourceLocation(index);
            foreach (var source in ReadSafely(attachment.Name, location,
                         ReadAttachment(attachment, location, warnings, token, includePictures, issues, selectivePdfVision), warnings, issues))
                yield return source;
        }
    }

    private static IEnumerable<BriefSource> ReadAttachment(BriefAttachment attachment, BriefSourceLocation location,
        ICollection<string> warnings, CancellationToken token, bool includePictures, ICollection<BriefReadIssue>? issues, bool selectivePdfVision = false)
    {
        if (!attachment.Previewable)
        {
            Warn(attachment.Name,location,"Large file saved. Review it manually or attach a smaller preview for analysis.",warnings,issues);
            yield break;
        }
        if (!Path.GetExtension(attachment.Name).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var source in ReadFile(attachment.Name, attachment.Content, location, warnings, token, includePictures, issues, selectivePdfVision))
                yield return source;
            yield break;
        }

        using var folder = new ZipArchive(new MemoryStream(attachment.Content, writable: false), ZipArchiveMode.Read);
        long remaining = MaxExpandedBytes;
        if (!folder.Entries.Any(entry => entry.Name.Length > 0))
            Warn(attachment.Name, location, "The folder contains no files to analyze.", warnings, issues);
        foreach (var entry in folder.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0)
                continue;
            string label = $"{attachment.Name}/{entry.FullName}";
            var entryLocation = location with { ArchiveEntry = entry.FullName };
            if (entry.Length > remaining)
            {
                Warn(label, entryLocation, "Exceeds the folder’s 64 MB analysis limit.", warnings, issues);
                continue;
            }

            foreach (var source in ReadSafely(label, entryLocation,
                         ReadEntry(entry, label, entryLocation, warnings, token, includePictures, issues, selectivePdfVision), warnings, issues))
                yield return source;
            remaining -= entry.Length;
        }
    }

    private static IEnumerable<BriefSource> ReadEntry(ZipArchiveEntry entry, string label, BriefSourceLocation location,
        ICollection<string> warnings, CancellationToken token, bool includePictures, ICollection<BriefReadIssue>? issues, bool selectivePdfVision = false)
    {
        var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
        if (extension is not (".pdf" or ".docx" or ".txt" or ".md" or ".csv" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))
        {
            Warn(label, location, "Unsupported file type.", warnings, issues);
            yield break;
        }

        using var input = entry.Open();
        var content = new byte[(int)entry.Length];
        input.ReadExactly(content);
        foreach (var source in ReadFile(label, content, location, warnings, token, includePictures, issues, selectivePdfVision))
            yield return source;
    }

    private static IEnumerable<BriefSource> ReadFile(string label, byte[] content, BriefSourceLocation location,
        ICollection<string> warnings, CancellationToken token, bool includePictures, ICollection<BriefReadIssue>? issues, bool selectivePdfVision = false)
    {
        switch (Path.GetExtension(label).ToLowerInvariant())
        {
            case ".pdf":
                foreach (var source in ReadPdf(label, content, location, warnings, token, includePictures, issues, selectivePdfVision))
                    yield return source;
                break;
            case ".docx":
                foreach (var source in ReadWord(label, content, location, warnings, token, includePictures, issues, selectivePdfVision))
                    yield return source;
                break;
            case ".txt":
            case ".md":
            case ".csv":
                using (var reader = new StreamReader(new MemoryStream(content, writable: false)))
                {
                    var text = reader.ReadToEnd();
                    if (string.IsNullOrWhiteSpace(text))
                        Warn(label, location, "No readable text.", warnings, issues);
                    else
                        yield return new BriefSource(label, text, Location: location);
                }
                break;
            case ".png":
            case ".jpg":
            case ".jpeg":
            case ".webp":
            case ".bmp":
                if (includePictures)
                    yield return new BriefSource(label, "", EncodePicture(content), location);
                break;
            default:
                Warn(label, location, "Unsupported file type.", warnings, issues);
                break;
        }
    }

    private static IEnumerable<BriefSource> ReadPdf(string label, byte[] content, BriefSourceLocation location,
        ICollection<string> warnings, CancellationToken token, bool includePictures, ICollection<BriefReadIssue>? issues, bool selectivePdfVision = false)
    {
        var textOnly = new HashSet<int>();
        var figures = new Dictionary<int, SKRect>();
        var firstFigurePage = new Dictionary<string, int>();
        var repeatedFigures = new Dictionary<int, int>();
        var textByPage = new Dictionary<int, string>();
        int expectedPages = 0;
        try
        {
            using var document = PdfDocument.Open(content);
            expectedPages = document.NumberOfPages;
            foreach (var page in document.GetPages())
            {
                token.ThrowIfCancellationRequested();
                var text = textByPage[page.Number] = ContentOrderTextExtractor.GetText(page);
                // Keep scans, sparse pages, diagrams with strokes and complex vector artwork.
                if (selectivePdfVision && text.Count(char.IsLetterOrDigit) >= 500 && page.NumberOfImages == 0 &&
                    page.Paths.All(path => !path.IsStroked) && page.Paths.Count() <= 40 &&
                    page.Paths.SelectMany(path => path).Sum(sub => sub.Commands.Count) <= 240)
                    textOnly.Add(page.Number);
                // Only focus on a single wide, captioned figure. Keep complex plans and scans whole.
                if (selectivePdfVision && page.NumberOfImages == 1 && page.Rotation.Value == 0 &&
                    text.Length >= 300 && System.Text.RegularExpressions.Regex.IsMatch(text, @"(?im)^\s*(?:figure|fig\.|شكل)\s*\d") &&
                    page.Paths.Count(p => p.IsStroked) <= 1 && page.CropBox.Bounds.Left == 0 && page.CropBox.Bounds.Bottom == 0)
                {
                    var image = page.GetImages().Single();
                    var box = image.BoundingBox;
                    var rect = new SKRect((float)(box.Left / page.Width), (float)(1 - box.Top / page.Height),
                        (float)(box.Right / page.Width), (float)(1 - box.Bottom / page.Height));
                    if (rect.Left >= 0 && rect.Top >= 0 && rect.Right <= 1 && rect.Bottom <= 1 &&
                        rect.Width >= .65f && rect.Height is >= .2f and <= .75f)
                    {
                        figures[page.Number] = rect;
                        if (!image.RawMemory.IsEmpty)
                        {
                            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image.RawMemory.Span));
                            if (!firstFigurePage.TryAdd(key, page.Number))
                                repeatedFigures[page.Number] = firstFigurePage[key];
                        }
                    }
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn(label, location, "Some PDF text could not be extracted.", warnings, issues);
        }

        if (!includePictures)
        {
            foreach (var page in textByPage.Where(item => !string.IsNullOrWhiteSpace(item.Value)))
                yield return new BriefSource($"{label}, page {page.Key}", page.Value, Location: location with { Page = page.Key });
            yield break;
        }

        using var stream = new MemoryStream(content, writable: false);
        (float Width, float Height)[]? pageSizes = null;
        try
        {
            pageSizes = Conversion.GetPageSizes(stream, leaveOpen: true)
                .Select(size => ((float)size.Width, (float)size.Height)).ToArray();
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn(label, location, "PDF page images could not be rendered.", warnings, issues);
        }
        for (int index = 0; index < Math.Max(expectedPages, pageSizes?.Length ?? 0); index++)
        {
            token.ThrowIfCancellationRequested();
            string pageLabel = $"{label}, page {index + 1}";
            var pageLocation = location with { Page = index + 1 };
            string text = textByPage.GetValueOrDefault(index + 1, "");
            byte[]? picture = null;
            if (pageSizes is not null && index < pageSizes.Length && !textOnly.Contains(index + 1))
            {
                try
                {
                    // Dense sheets can still have small dimensions in the drawing.
                    picture = RenderPage(stream, index, pageSizes[index], figure: figures.GetValueOrDefault(index + 1));
                }
                catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
                {
                    Warn(pageLabel, pageLocation, "Page image could not be read.", warnings, issues);
                }
            }

            if (picture is not null || !string.IsNullOrWhiteSpace(text))
                yield return new BriefSource(pageLabel, text, picture, pageLocation,
                    repeatedFigures.TryGetValue(index + 1, out int first) ? first : null);
            else
                Warn(pageLabel, pageLocation, "No readable page content.", warnings, issues);
        }
    }

    private static IEnumerable<BriefSource> ReadWord(string label, byte[] content, BriefSourceLocation location,
        ICollection<string> warnings, CancellationToken token, bool includePictures, ICollection<BriefReadIssue>? issues, bool selectivePdfVision = false)
    {
        using var package = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
        var document = package.GetEntry("word/document.xml") ?? throw new InvalidDataException("Invalid Word document.");
        if (document.Length > MaxExpandedBytes)
            throw new InvalidDataException("Word document exceeds the analysis limit.");
        using var xml = document.Open();
        var paragraphs = XDocument.Load(xml).Descendants(WordNamespace + "p")
            .Select(paragraph => string.Concat(paragraph.Descendants(WordNamespace + "t").Select(run => run.Value)));
        string text = string.Join(Environment.NewLine, paragraphs);
        if (!string.IsNullOrWhiteSpace(text))
            yield return new BriefSource(label, text, Location: location);

        if (!includePictures)
            yield break;

        long remaining = MaxExpandedBytes - document.Length;
        var images = package.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal) && entry.Name.Length > 0).ToArray();
        if (images.Length == 0 && string.IsNullOrWhiteSpace(text))
            Warn(label, location, "No readable text or pictures.", warnings, issues);
        foreach (var image in images)
        {
            token.ThrowIfCancellationRequested();
            string imageLabel = $"{label}/{image.Name}";
            var imageLocation = location with { MediaEntry = image.FullName };
            if (image.Length > remaining)
            {
                Warn(imageLabel, imageLocation, "Exceeds the Word file’s analysis limit.", warnings, issues);
                continue;
            }

            foreach (var source in ReadSafely(imageLabel, imageLocation,
                         ReadEntry(image, imageLabel, imageLocation, warnings, token, includePictures, issues, selectivePdfVision), warnings, issues))
                yield return source;
            remaining -= image.Length;
        }
    }

    private static byte[] EncodePicture(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Unreadable image.");
        if ((long)codec.Info.Width * codec.Info.Height > 80_000_000)
            throw new InvalidDataException("Image dimensions exceed the analysis limit.");
        using var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Unreadable image.");
        return EncodePicture(bitmap);
    }

    private static byte[] EncodePicture(SKBitmap bitmap)
    {
        double scale = Math.Min(1, (double)MaxPictureDimension / Math.Max(bitmap.Width, bitmap.Height));
        using var resized = new SKBitmap(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)));
        using var canvas = new SKCanvas(resized);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(bitmap, new SKRect(0, 0, resized.Width, resized.Height), new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Flush();
        using var image = SKImage.FromBitmap(resized);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 92);
        return encoded.ToArray();
    }

    private static IEnumerable<BriefSource> ReadSafely(string label, BriefSourceLocation location, IEnumerable<BriefSource> sources,
        ICollection<string> warnings, ICollection<BriefReadIssue>? issues)
    {
        using var source = sources.GetEnumerator();
        while (true)
        {
            try
            {
                if (!source.MoveNext())
                    break;
            }
            catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn(label, location, "Could not be read.", warnings, issues);
                break;
            }
            yield return source.Current;
        }
    }

    private static void Warn(string label, BriefSourceLocation location, string message, ICollection<string> warnings,
        ICollection<BriefReadIssue>? issues)
    {
        warnings.Add($"{label}: {message}");
        issues?.Add(new(label, location, message));
    }

    private static byte[] RenderPage(Stream stream, int index, (float Width, float Height) size, int dimension = MaxPictureDimension, SKRect figure = default)
    {
        // Crop rendered pixels, never raw PDF image objects that may include hidden content.
        if (!figure.IsEmpty) dimension = 2600;
        var options = size.Width >= size.Height
            ? new RenderOptions(Width: dimension, WithAspectRatio: true)
            : new RenderOptions(Height: dimension, WithAspectRatio: true);
        stream.Position = 0;
        using var bitmap = Conversion.ToImage(stream, page: index, leaveOpen: true, options: options);
        if (!figure.IsEmpty)
        {
            var bounds = new SKRectI(Math.Max(0, (int)(figure.Left * bitmap.Width) - 8),
                Math.Max(0, (int)(figure.Top * bitmap.Height) - 8),
                Math.Min(bitmap.Width, (int)(figure.Right * bitmap.Width) + 8),
                Math.Min(bitmap.Height, (int)(figure.Bottom * bitmap.Height) + 8));
            using var detail = new SKBitmap();
            if (bitmap.ExtractSubset(detail, bounds)) return EncodePicture(detail);
        }
        return EncodePicture(bitmap);
    }

    internal static BriefSource Preview(string brief, IReadOnlyList<BriefAttachment> attachments, BriefSourceLocation location)
    {
        if (location.AttachmentIndex == -1)
            return new("Pasted brief", brief);
        if (location.AttachmentIndex < 0 || location.AttachmentIndex >= attachments.Count)
            throw new InvalidDataException("The original attachment is unavailable.");
        var attachment = attachments[location.AttachmentIndex];
        byte[] content = attachment.Content;
        string label = attachment.Name;
        if (location.ArchiveEntry is string entry)
        {
            content = ReadRegisteredEntry(content, entry);
            label = entry;
        }
        if (location.MediaEntry is string media)
            return new(label, "", EncodePicture(ReadRegisteredEntry(content, media)));
        if (location.Page is int page)
        {
            try
            {
                using var stream = new MemoryStream(content, writable: false);
                var sizes = Conversion.GetPageSizes(stream, leaveOpen: true).ToArray();
                if (page < 1 || page > sizes.Length)
                    throw new InvalidDataException("This PDF page is unavailable.");
                var size = sizes[page - 1];
                return new($"{label}, page {page}", "", RenderPage(stream, page - 1, ((float)size.Width, (float)size.Height)));
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                using var pdf = PdfDocument.Open(content);
                string text = ContentOrderTextExtractor.GetText(pdf.GetPage(page));
                if (string.IsNullOrWhiteSpace(text))
                    throw;
                return new($"{label}, page {page}", text);
            }
        }
        return ReadFile(label, content, location, [], CancellationToken.None, includePictures: true, issues: null).FirstOrDefault()
            ?? throw new InvalidDataException("This attachment could not be previewed.");
    }

    private static byte[] ReadRegisteredEntry(byte[] content, string path)
    {
        using var archive = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException("The registered source is unavailable.");
        if (entry.Length > MaxExpandedBytes)
            throw new InvalidDataException("This entry exceeds the preview size limit.");
        byte[] data = new byte[(int)entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(data);
        return data;
    }
}
