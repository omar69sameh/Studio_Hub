using Briefcase.Central;
using System.IO;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace StudioHub.Tests;

public class SharedOperationsTests
{
    [Fact]
    public void SharedExports()
    {
        var day=new DateOnly(2026,12,1);
        var start=new DateTime(2026,12,1,8,30,0,DateTimeKind.Utc);
        var attendance=CentralWindow.BuildHours(day,[new("Test",day,start,start.AddHours(9))]);
        var summary=Assert.Single(attendance.Summary);
        Assert.Equal(TimeSpan.FromHours(1),summary.TotalOvertime);
        Assert.Equal(TimeSpan.FromMinutes(30),summary.TotalLate);
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".xlsx");
        try
        {
            AttendanceWorkbook.Write(path,attendance);
            foreach(bool team in new[]{true,false})
            {
                DemoStore.ExportShared(path,[new(Guid.NewGuid(),1,"Hall","Agency","Test",Plan.Work,day,null,null,new("Positive","Agency note","Team note"))],team);
                using var zip=ZipFile.OpenRead(path);
                using var reader=new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
                var sheet=reader.ReadToEnd();
                Assert.Contains(team?"Team note":"Agency note",sheet);
                Assert.DoesNotContain(team?"Agency note":"Team note",sheet);
            }
        }
        finally{File.Delete(path);}
    }

    [Fact]
    public void LocalPdfSmoke()
    {
        if(Environment.GetEnvironmentVariable("BRIEFCASE_PDF_SMOKE")!="1")return;
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".pdf");
        var month=new DateOnly(2026,12,1);
        try
        {
            InvoicePdf.Export(new AgencyInvoice("Test Agency",month,"EGP",
                [new("1","Hall A",100,0,0),new("2","Hall B",150,0,0)],"TEST-001",month),path);
            Assert.True(File.ReadAllBytes(path).AsSpan().StartsWith("%PDF"u8));
        }
        finally{File.Delete(path);}
    }

    [Fact]
    public async Task LocalBriefSmoke()
    {
        if(Environment.GetEnvironmentVariable("BRIEFCASE_QWEN_SMOKE")!="1")return;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var brief=new BriefAttachment("example.txt",Encoding.UTF8.GetBytes("Fictional studio brief. Design a 4 m x 4 m exhibition stand for Example. Include two round tables and a storage room. Deliver two renders and a floor plan."));
        var result=await OllamaBriefSummary.DraftAsync("",[brief],new Progress<string>(),timeout.Token);
        Assert.False(result.Analysis.NeedsRetry);
        var arabic=await ArabicSummary.TranslateAsync(result.Text,timeout.Token);
        Assert.Contains("4",result.Text);
        Assert.Contains("4",arabic);
        Assert.Matches("[ء-ي]",arabic);
    }
}
