using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace StudioHub;

internal static class AttendanceWorkbook
{
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static void Write(string path, AttendanceReport report)
    {
        var temporaryPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var archive = ZipFile.Open(temporaryPath, ZipArchiveMode.Create))
                WriteParts(archive, report);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static void StartWorkbook(ZipArchive archive,string first,string second)
    {
        Add(archive, "[Content_Types].xml", new XElement(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension", "rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            Content("xl/workbook.xml", "sheet.main"), Content("xl/styles.xml", "styles"),
            Content("xl/worksheets/sheet1.xml", "worksheet"), Content("xl/worksheets/sheet2.xml", "worksheet")));
        Add(archive, "_rels/.rels", Links(Link(1, "officeDocument", "xl/workbook.xml")));
        Add(archive, "xl/_rels/workbook.xml.rels", Links(Link(1, "worksheet", "worksheets/sheet1.xml"),
            Link(2, "worksheet", "worksheets/sheet2.xml"), Link(3, "styles", "styles.xml")));
        Add(archive, "xl/workbook.xml", new XElement(Sheet + "workbook",
            new XAttribute(XNamespace.Xmlns + "r", Office),
            new XElement(Sheet + "bookViews", new XElement(Sheet + "workbookView")),
            new XElement(Sheet + "sheets", Tab(1, first), Tab(2, second))));
        Add(archive, "xl/styles.xml", XElement.Parse(Styles));

    }

    internal static void WriteAudit(Stream stream,Briefcase.Central.AuditRow[] events)
    {
        using var archive=new ZipArchive(stream,ZipArchiveMode.Create,true);
        StartWorkbook(archive,"Activity","Changes");
        var activity=new List<XElement>{Header("Event","Local time","Account","Device","Category","Action","Subject","Result")};
        var changes=new List<XElement>{Header("Event","Field","Before","After")};
        foreach(var e in events)
        {
            var key=activity.Count.ToString(Invariant);
            activity.Add(Row(Text(key),Text(e.At.ToLocalTime().ToString("yyyy-MM-dd h:mm:ss tt",Invariant)),
                Text(e.Actor),Text(e.Device),Text(e.Kind),Text(e.Action),Text(e.Subject),Text(e.Result)));
            foreach(var change in e.Changes)
                changes.Add(Row(Text(key),Text(change[0]),Text(change[1]),Text(change[2])));
        }
        Add(archive,"xl/worksheets/sheet1.xml",Worksheet(activity,1,[12,28,22,26,18,32,55,18]));
        Add(archive,"xl/worksheets/sheet2.xml",Worksheet(changes,1,[12,24,52,52]));
    }

    private static void WriteParts(ZipArchive archive, AttendanceReport report)
    {
        StartWorkbook(archive,"Monthly summary","Daily records");
        var summary = new List<XElement>
        {
            Row(Text($"Attendance · {report.Month.ToString("MMMM yyyy", Invariant)}")),
            Row(Text("Scheduled start"), Time(report.ShiftStart.ToTimeSpan()), Text("Workdays"),
                Text(string.Join(", ", report.Workdays.Order().Select(day => day.ToString()[..3]))),
                Text("Overtime after"), Duration(DemoStore.RegularDay), Text("Every day")),
            Header("Employee ID", "Team member", "Days present", "Days off", "Days late", "Hours late", "Late duration",
                "Hours worked", "Overtime", "Missing departures")
        };
        summary.AddRange(report.Summary.Select(person => Row(Text(report.EmployeeIds[person.PersonId]), Text(person.PersonName),
            Number(person.DaysPresent), Number(person.DaysOff), Number(person.DaysLate),
            Number(person.TotalLate.TotalHours, 5), Duration(person.TotalLate),
            Duration(person.TotalWorked), Duration(person.TotalOvertime), Number(person.MissingExits))));
        Add(archive, "xl/worksheets/sheet1.xml", Worksheet(summary, 3, [24, 22, 16, 23, 19, 14, 18, 18, 16, 23]));

        var daily = new List<XElement>
        {
            Header("Employee ID", "Team member", "Date", "Arrival (local)", "Departure (local)", "Day type", "Late duration",
                "Hours worked", "Overtime", "Status")
        };
        daily.AddRange(report.Days.Select(day => Row(Text(report.EmployeeIds[day.PersonId]), Text(day.PersonName),
            Number(day.Date.ToDateTime(TimeOnly.MinValue).ToOADate(), 2),
            Time(day.Arrival?.TimeOfDay), Time(day.Departure?.TimeOfDay),
            Text(day.DayOff ? "Approved leave" : day.Scheduled ? "Workday" : "Non-workday"), Duration(day.Late),
            Duration(day.Worked), Duration(day.Overtime), Text(day.Status ?? ""))));
        Add(archive, "xl/worksheets/sheet2.xml", Worksheet(daily, 1, [24, 24, 15, 19, 19, 19, 18, 18, 16, 24]));
    }

    private static XElement Worksheet(List<XElement> rows, int header, int[] widths) =>
        new(Sheet + "worksheet", new XElement(Sheet + "sheetViews", new XElement(Sheet + "sheetView",
            new XAttribute("workbookViewId", 0), new XElement(Sheet + "pane", new XAttribute("ySplit", header),
                new XAttribute("topLeftCell", $"A{header + 1}"), new XAttribute("state", "frozen")))),
            new XElement(Sheet + "cols", widths.Select((width, index) => new XElement(Sheet + "col",
                new XAttribute("min", index + 1), new XAttribute("max", index + 1),
                new XAttribute("width", width), new XAttribute("customWidth", 1)))),
            new XElement(Sheet + "sheetData", rows),
            new XElement(Sheet + "autoFilter", new XAttribute("ref", $"A{header}:{(char)('A' + widths.Length - 1)}{rows.Count}")));

    private static XElement Content(string name, string type) => new(Types + "Override",
        new XAttribute("PartName", "/" + name), new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{type}+xml"));

    private static XElement Tab(int id, string name) => new(Sheet + "sheet", new XAttribute("name", name),
        new XAttribute("sheetId", id), new XAttribute(Office + "id", $"rId{id}"));

    private static XElement Link(int id, string type, string target) => new(Package + "Relationship",
        new XAttribute("Id", $"rId{id}"), new XAttribute("Type", $"{Office}/{type}"), new XAttribute("Target", target));

    private static XElement Links(params XElement[] links) => new(Package + "Relationships", links);

    private static XElement Row(params XElement[] cells) => new(Sheet + "row", cells);
    private static XElement Header(params string[] labels) => Row(labels.Select(label => Text(label, 1)).ToArray());

    private static XElement Text(string value, int style = 0) => new(Sheet + "c",
        new XAttribute("s", style), new XAttribute("t", "inlineStr"),
        new XElement(Sheet + "is", new XElement(Sheet + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value)));

    private static XElement Number(double value, int style = 0) => new(Sheet + "c", new XAttribute("s", style),
        new XElement(Sheet + "v", value.ToString("R", Invariant)));

    private static XElement Time(TimeSpan? value) => value.HasValue ? Number(value.Value.TotalDays, 3) : new(Sheet + "c");
    private static XElement Duration(TimeSpan? value) => value.HasValue ? Number(value.Value.TotalDays, 4) : new(Sheet + "c");

    private static void Add(ZipArchive archive, string name, XElement content)
    {
        using var stream = archive.CreateEntry(name).Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        content.Save(writer);
    }

    private const string Styles = """
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="3"><numFmt numFmtId="164" formatCode="yyyy-mm-dd"/><numFmt numFmtId="165" formatCode="h:mm:ss AM/PM"/><numFmt numFmtId="166" formatCode="[hh]:mm:ss"/></numFmts>
          <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font></fonts>
          <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF203C31"/><bgColor indexed="64"/></patternFill></fill></fills>
          <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="6">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="166" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="2" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;
}
