using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace StudioHub;

internal static class InvoicePdf
{
    internal static XDocument Fill(Project project)
    {
        if (project.EffectiveFee is not decimal fee || fee <= 0 || string.IsNullOrWhiteSpace(project.EffectiveCurrency))
            throw new ArgumentException("Save the project fee and currency first.");
        if (string.IsNullOrWhiteSpace(project.Client))
            throw new ArgumentException("The invoice needs a client or agency.");
        var billed = project.Finance?.Invoices.Where(item => item.Void is null).ToArray() ?? [];
        var invoice = billed.Length == 1 && billed[0].Amount == fee ? billed[0] : null;
        string Money(decimal amount) => $"{project.EffectiveCurrency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";
        var values = new Dictionary<string, string>
        {
            ["client"] = project.Client,
            ["date"] = (invoice?.Date ?? DemoStore.CairoToday()).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["number"] = invoice?.Number ?? project.Id,
            ["title"] = project.Title,
            ["fee"] = Money(fee),
            ["paidLabel"] = project.EffectivePaid == 0 ? "" : "Payments received",
            ["paid"] = project.EffectivePaid == 0 ? "" : Money(-project.EffectivePaid),
            ["creditLabel"] = project.EffectiveCredits == 0 ? "" : "Credits",
            ["credits"] = project.EffectiveCredits == 0 ? "" : Money(-project.EffectiveCredits),
            ["total"] = Money(fee - project.EffectivePaid - project.EffectiveCredits)
        };
        return FillTemplate(values);
    }

    internal static XDocument Fill(AgencyInvoice invoice)
    {
        string Money(decimal amount) => $"{invoice.Currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";
        return FillTemplate(new()
        {
            ["client"] = invoice.Agency, ["number"] = invoice.Number,
            ["date"] = invoice.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["fee"] = Money(invoice.Subtotal), ["total"] = Money(invoice.Total),
            ["paidLabel"] = invoice.Paid == 0 ? "" : "Payments received",
            ["paid"] = invoice.Paid == 0 ? "" : Money(-invoice.Paid),
            ["creditLabel"] = invoice.Credits == 0 ? "" : "Credits",
            ["credits"] = invoice.Credits == 0 ? "" : Money(-invoice.Credits)
        }, invoice.Lines);
    }

    private static XDocument FillTemplate(Dictionary<string, string> values, AgencyLine[]? lines = null)
    {
        using var source = ExportTemplates.Open("Invoice");
        var document = XDocument.Load(source, LoadOptions.PreserveWhitespace);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        if (lines != null)
        {
            // Reclaim the single-project template's spacer lines for monthly line items.
            var body = document.Descendants(w + "body").Single();
            foreach (var paragraph in body.Elements(w + "p").Where(p =>
                string.IsNullOrWhiteSpace(p.Value) && !p.Descendants().Any(e =>
                    e.Name.LocalName is "drawing" or "pict" or "object" or "sectPr" or "fldChar")).ToArray())
            {
                var properties = paragraph.Element(w + "pPr");
                if (properties == null) paragraph.AddFirst(properties = new XElement(w + "pPr"));
                properties.Elements(w + "spacing").Remove();
                properties.Add(new XElement(w + "spacing", new XAttribute(w + "before", 0),
                    new XAttribute(w + "after", 0), new XAttribute(w + "line", 65), new XAttribute(w + "lineRule", "exact")));
                paragraph.Descendants(w + "br").Remove();
            }
            var template = document.Descendants(w + "tr").Single(row => row.Value.Contains("{{title}}"));
            foreach (var line in lines)
            {
                var copy = new XElement(template);
                copy.Descendants(w + "trHeight").Remove();
                foreach (var spacing in copy.Descendants(w + "pPr").Elements(w + "spacing"))
                {
                    spacing.SetAttributeValue(w + "after", 50);
                    spacing.SetAttributeValue(w + "before", 50);
                }
                foreach (var text in copy.Descendants(w + "t"))
                    text.Value = text.Value.Replace("{{fee}}", line.Fee.ToString("N2", CultureInfo.InvariantCulture))
                        .Replace("{{title}}", $"{line.ProjectId} · {line.Title}");
                template.AddBeforeSelf(copy);
            }
            template.Remove();
        }
        foreach (var node in document.Descendants(w + "t").Where(node => node.Value.Contains("{{")))
            node.Value = System.Text.RegularExpressions.Regex.Replace(node.Value, @"[{][{](\w+)[}][}]",
                match => values.GetValueOrDefault(match.Groups[1].Value, match.Value));
        return document;
    }

    internal static void Export(Project project, string path) => Export(Fill(project), path);
    internal static void Export(AgencyInvoice invoice, string path) => Export(Fill(invoice), path);

    private static void Export(XDocument data, string path)
    {
        var type = Type.GetTypeFromProgID("Word.Application") ?? throw new IOException("Install Microsoft Word to export invoices.");
        string temp = Path.Combine(Path.GetTempPath(), $"invoice-{Guid.NewGuid():N}.xml");
        string staged = path + $".{Guid.NewGuid():N}.pdf";
        dynamic? word = null;
        dynamic? doc = null;
        try
        {
            data.Save(temp, SaveOptions.DisableFormatting);
            word = Activator.CreateInstance(type);
            if (word is null) throw new IOException("Unable to start Microsoft Word.");
            word.Visible = false;
            word.DisplayAlerts = 0;
            word.AutomationSecurity = 3;
            doc = word.Documents.Open(temp, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false);
            doc.ExportAsFixedFormat(staged, 17);
            File.Move(staged, path, true);
        }
        catch (COMException error) { throw new IOException($"Word could not export the invoice. {error.Message}", error); }
        finally
        {
            try { doc?.Close(0); } catch (COMException) { }
            try { word?.Quit(0); } catch (COMException) { }
            File.Delete(temp);
            File.Delete(staged);
        }
    }
}
