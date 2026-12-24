using SkiaSharp;

namespace StudioHub;

// Compare the rendered pages, not PDF metadata. Location hints are never applied as measurements.
internal static class DrawingComparison
{
    internal static IEnumerable<string> Compare(BriefAttachment before, BriefAttachment after)
    {
        if (before.Content.AsSpan().SequenceEqual(after.Content))
            return ["Identical file contents."];
        var notes = new List<string>();
        try
        {
            var warnings = new List<string>();
            using var oldPages = BriefSourceReader.Read("", [before], warnings, CancellationToken.None).GetEnumerator();
            using var newPages = BriefSourceReader.Read("", [after], warnings, CancellationToken.None).GetEnumerator();
            int compared = 0;
            while (true)
            {
                bool left = oldPages.MoveNext(), right = newPages.MoveNext();
                if (!left && !right) break;
                if (compared >= 40) { notes.Add("Preview remaining pages after page 40."); break; }
                if ((left && oldPages.Current.Picture == null) || (right && newPages.Current.Picture == null) ||
                    (left && oldPages.Current.Location?.ArchiveEntry != null) ||
                    (right && newPages.Current.Location?.ArchiveEntry != null))
                {
                    notes.Add("Compare embedded files manually in Preview.");
                    break;
                }
                int page = ++compared;
                if ((left && (oldPages.Current.Location?.Page ?? 1) != page) ||
                    (right && (newPages.Current.Location?.Page ?? 1) != page))
                {
                    notes.Add("Page order could not be matched. Check originals.");
                    break;
                }
                if (!left || !right) notes.Add($"Page {page} · {(left ? "removed" : "added")} at this position");
                else if (Difference(oldPages.Current.Picture!, newPages.Current.Picture!) is string hint)
                    notes.Add($"Page {page} · {hint}");
            }
            if (warnings.Count > 0 || compared == 0) notes.Add("Some content could not be compared. Check originals.");
            if (notes.Count == 0) notes.Add("No visible difference detected at preview resolution.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            notes.Add("Drawing comparison incomplete. Check originals.");
        }
        return notes;
    }

    private static string? Difference(byte[] before, byte[] after)
    {
        if (before.AsSpan().SequenceEqual(after)) return null;
        using var a = SKBitmap.Decode(before);
        using var b = SKBitmap.Decode(after);
        if (a == null || b == null) return "Preview manually";
        if (a.Width != b.Width || a.Height != b.Height) return "Page proportions changed. Check scale and orientation.";
        string[] regions = ["upper left", "top center", "upper right", "middle left", "center",
            "middle right", "lower left", "bottom center", "lower right"];
        var counts = new int[9];
        var oldPixels = a.GetPixelSpan();
        var newPixels = b.GetPixelSpan();
        if (a.ColorType != b.ColorType || a.BytesPerPixel != 4) return "Image encoding changed. Check originals.";
        for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
        {
            int i = y * a.RowBytes + x * 4, j = y * b.RowBytes + x * 4;
            if (Math.Abs(oldPixels[i] - newPixels[j]) > 38 ||
                Math.Abs(oldPixels[i+1] - newPixels[j+1]) > 38 ||
                Math.Abs(oldPixels[i+2] - newPixels[j+2]) > 38)
                counts[(3*y/a.Height)*3 + 3*x/a.Width]++;
        }
        var changed = regions.Where((_, i) => counts[i] >= 5).ToArray();
        return changed.Length switch
        {
            0 => counts.Sum() == 0 ? null : "Small differences. Zoom in to verify.",
            > 5 => "Changes across the page. Check alignment and layout.",
            _ => "Check " + string.Join(", ", changed)
        };
    }
}
