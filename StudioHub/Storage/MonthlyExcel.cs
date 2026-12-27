using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace StudioHub;

internal sealed partial class DemoStore
{
    private sealed record MonthlySheet(string Name, string Layout, List<object?[]> Rows);

    internal void ExportMonthlyExcel(DemoAccount actor, MonthlyReportFilter filter, string path)
    {
        if (!actor.Can(P.ReportExport | P.Reports) || filter.Kind is not (MonthlyReportKind.Team or MonthlyReportKind.Pipeline))
            throw new ArgumentException("Choose Agencies & clients or Team performance for Excel export.");
        var report = BuildMonthlyReport(actor, filter);
        var projects = Projects.ToDictionary(project => project.Id);
        var sheets = new List<MonthlySheet>();
        bool team = filter.Kind == MonthlyReportKind.Team;


        if (!team)
        {
            var reviews = report.Rows.ToDictionary(row => row.ProjectId, row => row.Values);
            var items = report.Rows.Select(row => projects[row.ProjectId]).OrderBy(item => item.Received).ToArray();
            var agencies = items.Where(project => project.IsFreelance != true).Select(AgencyName);
            if (filter.Agency.Length == 0) agencies = AgencyChoices().Concat(agencies);
            foreach (string agency in agencies.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var sheet = new MonthlySheet(agency, "Pipeline-1", []);
                foreach (var project in items.Where(item => item.IsFreelance != true && SameAgency(AgencyName(item), agency)))
                {
                    var submitted = project.FinalSubmissions?.LastOrDefault(item => item.SubmittedOn <= filter.Cutoff)?.SubmittedOn;
                    var deadline = project.InitialDeadline ?? project.PriorDesignTeam?.Due ?? project.Due;
                    int rounds = project.ClientFeedback?.Count(item => item.RecordedOn <= filter.Cutoff) ?? 0;
                    sheet.Rows.Add([project.Title, project.Received, deadline, submitted, reviews[project.Id][^2], rounds, reviews[project.Id][^1]]);
                }
                sheets.Add(sheet);
            }
            var freelance = new MonthlySheet("Non Retainers List", "Pipeline-5", []);
            foreach (var project in items.Where(project => project.IsFreelance == true))
            {
                var deliverables = project.Analysis?.Findings.Where(item => item.Category == "Deliverables")
                    .Select(item => item.Statement) ?? [];
                var values = reviews[project.Id];
                var notes = string.Join(" · ", new[] { values[^2], values[^1] }.Where(value => value.Length > 0));
                freelance.Rows.Add([project.Title, project.ClientLabel, string.Join(", ", deliverables), notes]);
            }
            if (filter.Agency.Length == 0 || freelance.Rows.Count > 0 || sheets.Count == 0) sheets.Add(freelance);
        }
        else
        {
            var byPerson = report.Rows.ToLookup(row => row.GroupKey);
            bool allWork = filter.Agency.Length + filter.Region.Length + filter.ProjectType.Length + filter.Status.Length == 0;
            foreach (var person in Team.Where(person => byPerson.Contains(person.Id) ||
                (allWork && person.Active && (person.Roles & (TeamRole.Design | TeamRole.Creative)) != 0 &&
                 (filter.PersonId.Length == 0 || filter.PersonId == person.Id))))
            {
                var sheet = new MonthlySheet(person.Name, "Team-1", []);
                object?[] Row(int index)
                {
                    while (sheet.Rows.Count <= index) sheet.Rows.Add(new object?[13]);
                    return sheet.Rows[index];
                }
                Row(0)[0] = person.Name;
                int i = 0;
                foreach (var group in byPerson[person.Id].GroupBy(row => row.ProjectId))
                {
                    var project = projects[group.Key];
                    var row = Row(i++);
                    row[1] = project.Title;
                    row[2] = AgencyName(project);
                    row[3] = string.Join(", ", group.Select(record =>
                    {
                        var start = record.Values[5];
                        var end = new[] { record.Values[11], record.Values[9], record.Values[10] }
                            .FirstOrDefault(date => date.Length > 0);
                        return (start, end) switch
                        {
                            ("", null) => "",
                            ("", _) => $"Through {ShortDate(end!)}",
                            (_, null) => $"From {ShortDate(start)}",
                            _ => $"{ShortDate(start)} – {ShortDate(end)}"
                        };
                    }).Distinct());
                    row[4] = group.First().Values[^2];
                    row[5] = group.First().Values[^1];
                }
                i = 0;
                var leave = (person.Leave ?? []).Where(item => item.From <= filter.Cutoff && item.Through >= filter.Month).ToArray();
                foreach (var item in leave)
                {
                    var row = Row(i++);
                    row[7] = item.From == item.Through ? $"{item.From:d MMM}" : $"{item.From:d MMM} – {item.Through:d MMM}";
                    row[8] = person.LeaveRequests?.FirstOrDefault(request => request.Id == item.Id)?.Note ?? item.Note;
                }
                int late = 0, weekend = 0;
                foreach (var day in Attendance.Where(day => day.PersonId == person.Id && InPeriod(day.Date, filter)
                    && day.ArrivalAt.HasValue).OrderBy(day => day.Date))
                {
                    if (day.DepartureAt is DateTimeOffset end && InCairo(end).DateTime > day.Date.ToDateTime(new TimeOnly(18, 0)))
                        Row(late++)[10] = $"{day.Date:d MMM} – {InCairo(end):h:mm tt}";
                    if (!DefaultAttendanceDays.Contains(day.Date.DayOfWeek) || leave.Any(item => item.From <= day.Date && item.Through >= day.Date))
                        Row(weekend++)[12] = $"{day.Date:d MMM}";
                }
                sheets.Add(sheet);
            }
        }
        SaveSheets(path,sheets,team);

        static string ShortDate(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            .ToString("d MMM", CultureInfo.InvariantCulture);
    }

    internal static void ExportShared(string path,Briefcase.Central.MonthRow[] projects,bool team)
    {
        var sheets=new List<MonthlySheet>();
        foreach(var group in projects.GroupBy(x=>team?x.Designer??"Unassigned":x.Agency,StringComparer.OrdinalIgnoreCase))
        {
            var sheet=new MonthlySheet(group.Key,team?"Team-1":"Pipeline-1",[]);
            foreach(var p in group.OrderBy(x=>x.Received))
            {
                if(team)
                    sheet.Rows.Add([sheet.Rows.Count==0?group.Key:null,p.Title,p.Agency,
                        p.Delivered is {} d?$"{p.Received:d MMM} – {d:d MMM}":$"From {p.Received:d MMM}",p.Notes?.Feedback,p.Notes?.Team]);
                else sheet.Rows.Add([p.Title,p.Received,p.Deadline,p.Submitted,p.Notes?.Feedback,p.Rounds,p.Notes?.Agency]);
            }
            sheets.Add(sheet);
        }
        SaveSheets(path,sheets,team);
    }

    private static void SaveSheets(string path,List<MonthlySheet> sheets,bool team)
    {
        if (sheets.Count == 0) throw new ArgumentException("No records match these filters.");
        string staged = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var archive = ZipFile.Open(staged, ZipArchiveMode.Create))
                WriteExcel(archive, sheets, team ? "Team" : "Pipeline");
            File.Move(staged, path, true);
        }
        finally { File.Delete(staged); }

    }

    private static void WriteExcel(ZipArchive zip, List<MonthlySheet> sheets, string kind)
    {
        XNamespace x = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
        void Save(string path, XElement root)
        {
            using var output = zip.CreateEntry(path).Open();
            root.Save(output, SaveOptions.DisableFormatting);
        }
        XElement Link(string id, string type, string target) => new(rel + "Relationship",
            new XAttribute("Id", id), new XAttribute("Type", r.NamespaceName + "/" + type), new XAttribute("Target", target));
        XElement Part(string path, string type) => new(types + "Override", new XAttribute("PartName", "/" + path),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument." + type + "+xml"));
        var content = new XElement(types + "Types", new XElement(types + "Default", new XAttribute("Extension", "rels"),
            new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            Part("xl/workbook.xml", "spreadsheetml.sheet.main"), Part("xl/styles.xml", "spreadsheetml.styles"),
            Part("xl/theme/theme1.xml", "theme"));
        Save("_rels/.rels", new XElement(rel + "Relationships", Link("book", "officeDocument", "xl/workbook.xml")));
        var links = new XElement(rel + "Relationships", Link("styles", "styles", "styles.xml"), Link("theme", "theme", "theme/theme1.xml"));
        var tabs = new XElement(x + "sheets");
        foreach (string file in new[] { "styles", "theme1" })
        {
            using var template = ExportTemplates.Open(file == "theme1" ? "Workbook-theme1" : $"{kind}-{file}");
            Save(file == "styles" ? "xl/styles.xml" : "xl/theme/theme1.xml", XElement.Load(template));
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int number = 0;
        foreach (var sheet in sheets)
        {
            number++;
            string id = $"sheet{number}";
            string file = $"worksheets/{id}.xml";
            string clean = new string(sheet.Name.Select(c => "[]:*?/\\".Contains(c) || char.IsControl(c) ? '-' : c).ToArray()).Trim((char)39);
            if (clean.Length == 0 || clean.Equals("History", StringComparison.OrdinalIgnoreCase)) clean = $"Sheet {number}";
            string name = clean[..Math.Min(31, clean.Length)].TrimEnd((char)39);
            for (int copy = 2; !used.Add(name); copy++) name = clean[..Math.Min(24, clean.Length)] + $" ({copy})";
            tabs.Add(new XElement(x + "sheet", new XAttribute("name", name), new XAttribute("sheetId", number), new XAttribute(r + "id", id)));
            links.Add(Link(id, "worksheet", file));
            content.Add(Part("xl/" + file, "spreadsheetml.worksheet"));
            using var source = ExportTemplates.Open(sheet.Layout);
            var root = XElement.Load(source);
            root.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "uid")?.Remove();
            root.Element(x + "sheetViews")?.Remove();
            var data = root.Element(x + "sheetData")!;
            var pattern = data.Elements().Last();
            pattern.Remove();
            int columns = pattern.Elements().Count();
            int count = Math.Max(1, sheet.Rows.Count);
            root.Element(x + "dimension")!.SetAttributeValue("ref", $"A1:{(char)('A' + columns - 1)}{count + 1}");
            for (int i = 0; i < count; i++)
            {
                var row = new XElement(pattern);
                row.SetAttributeValue("r", i + 2);
                int column = 0;
                foreach (var cell in row.Elements(x + "c"))
                {
                    cell.SetAttributeValue("r", $"{(char)('A' + column)}{i + 2}");
                    object? value = i < sheet.Rows.Count ? sheet.Rows[i].ElementAtOrDefault(column) : null;
                    column++;
                    if (value is DateOnly date) cell.Add(new XElement(x + "v", date.ToDateTime(TimeOnly.MinValue).ToOADate()));
                    else if (value is int rounds) cell.Add(new XElement(x + "v", rounds));
                    else if (value is string text && text.Length > 0)
                    {
                        cell.SetAttributeValue("t", "inlineStr");
                        cell.Add(new XElement(x + "is", new XElement(x + "t", text[..Math.Min(text.Length, 32767)])));
                    }
                }
                data.Add(row);
            }
            Save("xl/" + file, root);
        }
        Save("xl/workbook.xml", new XElement(x + "workbook", new XAttribute(XNamespace.Xmlns + "r", r), tabs));
        Save("xl/_rels/workbook.xml.rels", links);
        Save("[Content_Types].xml", content);
    }
}
