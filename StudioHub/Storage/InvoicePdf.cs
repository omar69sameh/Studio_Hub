using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace StudioHub;

internal static class InvoicePdf
{
    internal static Stream Template(string file) => typeof(InvoicePdf).Assembly.GetManifestResourceStream($"StudioHub.Templates.{file}.xml")
        ?? throw new IOException($"Missing export template {file}.");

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
        using var source = Template("Invoice");
        var document = XDocument.Load(source, LoadOptions.PreserveWhitespace);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        foreach (var node in document.Descendants(w + "t").Where(node => node.Value.Contains("{{")))
            node.Value = System.Text.RegularExpressions.Regex.Replace(node.Value, @"[{][{](\w+)[}][}]",
                match => values[match.Groups[1].Value]);
        return document;
    }

    internal static void Export(Project project, string path)
    {
        var data = Fill(project);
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

public partial class MainWindow
{
    private void DownloadInvoicePdf(object sender, System.Windows.RoutedEventArgs e) => TryAction(() =>
    {
        if (account.Role != DemoRole.Accountant || AccountingGrid.SelectedItem is not Project selected)
            throw new ArgumentException("Select a project in Accounting.");
        if (selected.Finance is null && (FeeBox.Text != (selected.Fee?.ToString("0.00", CultureInfo.InvariantCulture) ?? "") ||
            PaidBox.Text != (selected.PaidAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "") ||
            CurrencyBox.Text != selected.EffectiveCurrency))
            throw new ArgumentException("Save the opening figures before downloading the invoice.");
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"Invoice-{selected.Id}.pdf", Filter = "PDF invoice (*.pdf)|*.pdf" };
        if (dialog.ShowDialog(this) != true) return "";
        InvoicePdf.Export(selected, dialog.FileName);
        return $"Saved {dialog.SafeFileName}.";
    });
}
