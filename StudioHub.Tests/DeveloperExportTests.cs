using Briefcase.Central;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace StudioHub.Tests;

public class DeveloperExportTests
{
    [Fact]
    public void AuditUsesLiteralValuesAndLinkedChanges()
    {
        using var stream=new MemoryStream();
        AttendanceWorkbook.WriteAudit(stream,[new("test",DateTime.Now,"=1+1","PC","Edited","A & B","Saved","Project",[["Title","Before <","After >"]])]);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        XElement Sheet(int n)
        {
            using var sheet=zip.GetEntry($"xl/worksheets/sheet{n}.xml")!.Open();
            return XElement.Load(sheet);
        }
        Assert.Contains("=1+1",Sheet(1).Value);
        Assert.DoesNotContain(Sheet(1).Descendants(),e=>e.Name.LocalName=="f");
        Assert.Contains("Before <",Sheet(2).Value);
        Assert.Contains("After >",Sheet(2).Value);
    }

    [Fact]
    public void SupportPackageOmitsActorDeviceAndAlertDetails()
    {
        using var stream=new MemoryStream();
        Diagnostics.Write(stream,new(null,DateTime.UtcNow,[],[new(1,"Upload","private-user","private-device",
            "Projects","private-build",DateTime.UtcNow,"Open",1,2)],new(2,1,1000,null),["private-alert"]),123);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        Assert.Equal(4,zip.Entries.Count);
        foreach(var entry in zip.Entries)
        {
            using var reader=new StreamReader(entry.Open());
            var json=reader.ReadToEnd();
            Assert.DoesNotContain("private",json);
            if(entry.Name=="incidents.json") Assert.Contains("Upload",json);
        }
    }
}
