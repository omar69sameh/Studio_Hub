using System.IO;
using SkiaSharp;
using Xunit;

namespace StudioHub.Tests;

public class BriefCoverTests
{
    [Fact]
    public void InitialFollowsAssignment()
    {
        var p = new Project("test","Test","","","","",default,[]);
        Assert.Equal("–",p.LeadInitial);
        var b = p with { Lead="Bassel" };
        var r = p with { Lead="Ruba" };
        Assert.Equal("B",b.LeadInitial);
        Assert.Equal("R",r.LeadInitial);
        Assert.NotEqual(r.LeadTint,b.LeadTint);
        Assert.Equal("A",(p with { Lead="Aliaa" }).LeadInitial);
    }

    [Fact]
    public void VisionEvidencePrioritizesReferenceOverLargerImage()
    {
        static BriefAttachment Image(string name,int width)
        {
            using var bitmap = new SKBitmap(width,240);
            bitmap.Erase(SKColors.Teal);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Png,100);
            return new(name,encoded.ToArray());
        }
        BriefAttachment[] files = [Image("other.png",480),Image("reference.png",360)];
        var analysis = new BriefAnalysis([new("A","reference.png",new(1),"Vision","Analyzed")],
            [new("References","stand","A","",true)],[],[],[],null);
        Assert.Equal("reference.png",BriefCover.Extract(files,analysis)?.Source);
        Assert.Equal("other.png",BriefCover.Extract(files,null)?.Source);
        Assert.Null(BriefCover.Extract([new("bad.pdf",[1,2])],null));
    }

    [Fact]
    public void CheckLocalSamplePdfsWhenProvided()
    {
        if (Environment.GetEnvironmentVariable("BRIEFCASE_SAMPLE_PDFS") is not string folder) return;
        var paths = Directory.GetFiles(folder,"*.pdf");
        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            var cover = BriefCover.Extract([new(Path.GetFileName(path),File.ReadAllBytes(path))],null);
            Assert.NotNull(cover);
            using var image = SKBitmap.Decode(cover.Bytes);
            Assert.True(image.Width >= 1000);
            Assert.Contains("page",cover.Source);
        }
    }
}
