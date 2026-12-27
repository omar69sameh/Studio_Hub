using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using SkiaSharp;
using UglyToad.PdfPig;

namespace StudioHub;

internal sealed record BriefCover(string Source, byte[] Bytes)
{
    private static readonly ConditionalWeakTable<Project, Lazy<BriefCover?>> Cache = new();
    internal static BriefCover? For(Project project) =>
        Cache.GetValue(project, p => new(() => Extract(p.Attachments, p.Analysis))).Value;

    internal static BriefCover? Extract(BriefAttachment[] files, BriefAnalysis? analysis)
    {
        BriefCover? best = null;
        long remaining = 64*1024*1024;
        double bestScore = 0;
        var evidence = analysis?.Findings.Where(f => f.ImageEvidence || f.Category == "References")
            .Select(f => f.SourceId).ToHashSet();
        var preferred = analysis?.Sources.Where(s => evidence!.Contains(s.Id)).Select(s => s.Location).ToArray() ?? [];

        void Consider(string label, byte[] bytes, BriefSourceLocation location)
        {
            using var codec = SKCodec.Create(new MemoryStream(bytes, false));
            if (codec == null) return;
            var (w,h) = (codec.Info.Width,codec.Info.Height);
            if (Math.Min(w,h)<120 || (long)w*h>24000000 || Math.Max(w,h)>4*Math.Min(w,h)) return;
            var score = Math.Min(2500000d,w*h) * Math.Min(1.0,w/(double)h);
            if (preferred.Contains(location)) score *= 3;
            if (label.Contains("logo",StringComparison.OrdinalIgnoreCase)) score *= .05;
            if (score <= bestScore) return;
            using var bitmap = SKBitmap.Decode(codec);
            if (bitmap == null) return;
            double scale = Math.Min(1,1440d/Math.Max(w,h));
            using var scaled = bitmap.Resize(new SKImageInfo((int)(w*scale),(int)(h*scale)), new SKSamplingOptions(SKFilterMode.Linear));
            using var encoded = scaled?.Encode(SKEncodedImageFormat.Jpeg,90);
            if (encoded == null) return;
            best = new(label,encoded.ToArray());
            bestScore = score;
        }

        void Read(string name, byte[] content, BriefSourceLocation location)
        {
            try
            {
                switch (Path.GetExtension(name).ToLowerInvariant())
                {
                    case ".pdf":
                        using (var pdf = PdfDocument.Open(content))
                        foreach (var page in pdf.GetPages())
                        foreach (var image in page.GetImages())
                        {
                            if ((long)image.WidthInSamples*image.HeightInSamples>24000000) continue;
                            try
                            {
                                var raw = image.RawMemory;
                                if (raw.Span.StartsWith(new byte[]{255,216}))
                                    Consider($"{name} · page {page.Number}",raw.ToArray(),location with { Page=page.Number });
                                else if (image.TryGetPng(out var png))
                                    Consider($"{name} · page {page.Number}",png,location with { Page=page.Number });
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
                        }
                        break;
                    case ".zip" when location.ArchiveEntry == null:
                    case ".docx" when location.MediaEntry == null:
                        bool word = name.EndsWith(".docx",StringComparison.OrdinalIgnoreCase);
                        using (var archive = new ZipArchive(new MemoryStream(content,false)))
                        foreach (var entry in archive.Entries)
                        {
                            if (word && !entry.FullName.StartsWith("word/media/",StringComparison.Ordinal)) continue;
                            if (entry.Length<=0 || entry.Length>remaining) continue;
                            remaining -= entry.Length;
                            using var stream = entry.Open();
                            var bytes = new byte[(int)entry.Length];
                            stream.ReadExactly(bytes);
                            Read(name+" / "+entry.FullName,bytes,word ? location with { MediaEntry=entry.FullName } :
                                location with { ArchiveEntry=entry.FullName });
                        }
                        break;
                    case ".jpg" or ".jpeg" or ".webp" or ".png" or ".bmp":
                        Consider(name,content,location);
                        break;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }
        for (int i=0;i<files.Length;i++) if(files[i].Previewable) Read(files[i].Name,files[i].Content,new(i));
        return best;
    }
}

