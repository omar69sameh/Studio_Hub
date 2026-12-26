using static StudioHub.WorkspaceDialogs;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private sealed record FinanceRow(Guid Id, string Type, string Reference, string Date, string Amount,
        string Status, string Details, BriefAttachment? Attachment = null);

    private void OpenFinanceRecords(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (!account.CanViewFinance || AccountingGrid.SelectedItem is not Project selected)
            throw new ArgumentException("Select an Accounting project.");
        string id = selected.Id;
        Project Project() => store.Projects.First(project => project.Id == id);
        var window = DialogWindow(this, $"Finance records · {id}", 900, 595);
        var panel = new StackPanel { Margin = new Thickness(20) };
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = selected.Title, Style = (Style)FindResource("SectionTitle"), TextWrapping = TextWrapping.Wrap });
        var balance = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(balance);
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, MaxHeight = 270, MinHeight = 115 };
        foreach (string name in new[] { "Type", "Reference", "Date", "Amount", "Status" })
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = name, Binding = new System.Windows.Data.Binding(name),
                ElementStyle = (Style)FindResource("TableText"),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        panel.Children.Add(grid);
        var details = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 125,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 9, 0, 0) };
        panel.Children.Add(details);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(actions);
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(notice);

        var feeAction = WorkspaceButton("Set agreed fee…");
        feeAction.SetResourceReference(BackgroundProperty, "LinkMint");
        feeAction.Click += (_, _) =>
        {
            var selectedProject = Project();
            WorkspaceForm(window, "Agreed fee", panel =>
            {
                var currency = FormCurrency(panel, selectedProject);
                var amount = FormText(panel, "Total fee", selectedProject.EffectiveFee?.ToString("0.00", CultureInfo.InvariantCulture) ?? "");
                return () => store.UpdateAccounting(selectedProject.Id,
                    ReadAmount(amount.Text, "fee") ?? throw new ArgumentException("Enter the agreed fee."), currency.Text,
                    selectedProject.Finance == null ? selectedProject.PaidAmount : null);
            });
            Refresh();
        };
        actions.Children.Add(feeAction);

        void Refresh()
        {
            var project = Project();
            feeAction.Visibility = VisibleWhen(account.Can(P.Fees) && project.Approval == null && project.CanSetAgreedFee);
            feeAction.Content = project.EffectiveFee == null ? "Set agreed fee…" : "Edit agreed fee…";
            string currency = project.EffectiveCurrency ?? DemoStore.RegionalCurrency(project.Region) ?? "";
            decimal opening = project.Finance?.OpeningPaid ?? project.PaidAmount ?? 0m;
            balance.Text = $"{project.Title}\n{currency}  ·  Fee {project.FeeLabel}  ·  Paid {project.PaidLabel}  ·  Credits {project.EffectiveCredits:N2}  ·  Balance {(project.EffectiveFee == null ? "unknown · fee missing" : project.RemainingLabel)}\nUndated opening payment {opening:N2}";
            grid.ItemsSource = FinanceRows(project);
        }

        void Action(string label, Action callback)
        {
            var needed = label switch
            {
                "New invoice…" => P.Invoices,
                "Record transaction…" => P.Payments,
                "Void record…" => P.Void,
                "Save attachment…" => P.FinanceExport,
                _ => P.Quotes
            };
            if (!account.Can(needed)) return;
            var button = WorkspaceButton(label);
            if (label == "Record transaction…") button.Style = (Style)FindResource("Primary");
            button.Click += (_, _) =>
            {
                try { notice.Text = ""; callback(); }
                catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { notice.Text = error.Message; }
            };
            actions.Children.Add(button);
        }

        var projectRows = grid;
        FinanceRow Selected() => projectRows.SelectedItem as FinanceRow ?? throw new ArgumentException("Select a record.");
        grid.SelectionChanged += (_, _) => details.Text = (grid.SelectedItem as FinanceRow)?.Details ?? "";
        if (account.Can(P.Finance))
        {
            Action("New quotation…", () => { EditQuotation(window, Project(), null); Refresh(); });
            Action("New invoice…", () => { EditInvoice(window, Project()); Refresh(); });
            Action("Record transaction…", () => { EditTransaction(window, Project()); Refresh(); });
            Action("Revise quotation…", () =>
            {
                var quote = Project().Finance?.Quotations.FirstOrDefault(row => row.Id == Selected().Id)
                    ?? throw new ArgumentException("Select a quotation to revise.");
                EditQuotation(window, Project(), quote);
                Refresh();
            });
            Action("Quotation status…", () =>
            {
                var quote = Project().Finance?.Quotations.FirstOrDefault(row => row.Id == Selected().Id)
                    ?? throw new ArgumentException("Select a quotation.");
                ChangeQuoteStatus(window, Project(), quote);
                Refresh();
            });
            Action("Void record…", () =>
            {
                var selectedRow = Selected();
                WorkspaceForm(window, "Void finance record", form =>
                {
                    if (Project().ActiveBatch?.Id == selectedRow.Id)
                        form.Children.Add(Caption("This voids the entire agency invoice across all projects."));
                    var reason = FormText(form, "Correction reason");
                    return () => store.VoidFinanceEntry(account, id, selectedRow.Id, reason.Text);
                });
                Refresh();
            });
        }
        Action("Save attachment…", () =>
        {
            var file = Selected().Attachment ?? throw new ArgumentException("This record has no attachment.");
            var picker = new SaveFileDialog { FileName = Path.GetFileName(file.Name) };
            if (picker.ShowDialog(window) == true)
                File.WriteAllBytes(picker.FileName, file.Content);
        });
        Refresh();
        window.ShowDialog();
        LoadAccountingProjects(id);
        return "";
    });

    private static FinanceRow[] FinanceRows(Project project)
    {
        if (project.Finance is not { } finance)
            return [];
        var quotes = finance.Quotations.Select(quote => new FinanceRow(quote.Id, "Quotation", $"{quote.Number} v{quote.Version}",
            $"{quote.Date:yyyy-MM-dd}", $"{quote.Total:N2} {quote.Currency}", quote.Status.ToString(),
            $"{quote.Client}\n{quote.Scope}\n" + string.Join("\n", quote.Lines.Select(line =>
                $"{line.Description} × {line.Quantity} @ {line.UnitPrice:N2}")) + $"\nValid through {quote.ValidThrough:yyyy-MM-dd}\n" +
                string.Join(" · ", quote.History.Select(change => $"{change.Status} {change.Date:yyyy-MM-dd}")), quote.Document));
        var invoices = finance.Invoices.Select(invoice =>
        {
            var paid = invoice.Share != null ? project.EffectivePaid + project.EffectiveCredits :
                finance.Payments.Where(payment => payment.InvoiceId == invoice.Id && payment.Void is null).Sum(payment => payment.Cash + payment.Credit);
            var remaining = invoice.Amount - paid;
            return new FinanceRow(invoice.Id, "Invoice", invoice.Number, $"{invoice.Date:yyyy-MM-dd}",
                $"{invoice.Amount:N2} {invoice.Currency}", invoice.Void is not null ? "Voided" : remaining < 0 ? "Overpaid"
                    : remaining == 0 ? "Settled" : invoice.Due < DemoStore.CairoToday() ? "Overdue" : "Open",
                $"Due {invoice.Due:yyyy-MM-dd} · Applied {paid:N2} · Balance {remaining:N2}\n{invoice.Note}\n{CorrectionText(invoice.Void)}");
        });
        var payments = finance.Payments.Select(entry => new FinanceRow(entry.Id, entry.Kind.ToString(), entry.Reference,
            $"{entry.Date:yyyy-MM-dd}", $"{entry.Amount:N2} {entry.Currency}", entry.Void is null ? "Recorded" : "Voided",
            $"{finance.Invoices.FirstOrDefault(invoice => invoice.Id == entry.InvoiceId)?.Number ?? "Project entry"}\n{entry.Note}\n{CorrectionText(entry.Void)}", entry.Receipt));
        return quotes.Concat(invoices).Concat(payments).OrderByDescending(row => row.Date).ToArray();
    }

    private static string CorrectionText(FinanceCorrection? correction) => correction is null ? "" :
        $"Voided {correction.Date:yyyy-MM-dd} by {DemoAccount.PersonName(correction.RecordedBy)} · {correction.Reason}";

    private void EditQuotation(Window owner, Project project, ProjectQuotation? previous) =>
        WorkspaceForm(owner, previous is null ? "New quotation" : "Revise quotation", panel =>
        {
            var number = FormText(panel, "Quotation number", previous?.Number ?? "");
            number.IsReadOnly = previous is not null;
            var date = FormDate(panel, "Quotation date", DemoStore.CairoToday());
            var valid = FormDate(panel, "Valid through (optional)", previous?.ValidThrough);
            var currency = FormCurrency(panel, project);
            var scope = FormText(panel, "Scope", previous?.Scope ?? "", 60);
            var lines = FormText(panel, "Line items (one per line, description | quantity | unit price)",
                previous is null ? "" : string.Join("\n", previous.Lines.Select(line =>
                    FormattableString.Invariant($"{line.Description} | {line.Quantity} | {line.UnitPrice}"))), 92);
            var attachment = FormAttachment(owner, panel, "Attach quotation document…", previous?.Document);
            return () => store.AddQuotation(account, project.Id, currency.Text, number.Text, RequiredDate(date), scope.Text,
                ParseQuoteLines(lines.Text), valid.Date, attachment(), previous?.Id);
        });

    private static QuoteLine[] ParseQuoteLines(string text) =>
        text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length != 3)
                throw new ArgumentException("Enter each quote line as description | quantity | unit price.");
            return new QuoteLine(parts[0], ReadAmount(parts[1], "quantity") ?? 0, ReadAmount(parts[2], "unit price") ?? 0);
        }).ToArray();

    private void ChangeQuoteStatus(Window owner, Project project, ProjectQuotation quote) =>
        WorkspaceForm(owner, $"Quotation {quote.Number} v{quote.Version}", panel =>
        {
            QuotationStatus[] choices = quote.Status switch
            {
                QuotationStatus.Draft => [QuotationStatus.ReadyForApproval],
                QuotationStatus.ReadyForApproval => [QuotationStatus.Issued],
                QuotationStatus.Issued => [QuotationStatus.Accepted, QuotationStatus.Rejected, QuotationStatus.Expired],
                _ => []
            };
            if (choices.Length == 0)
                throw new ArgumentException("This quotation is already closed. Create a revision to change the offer.");
            var status = FormSelect(panel, "New status", choices);
            var date = FormDate(panel, "Effective date", DemoStore.CairoToday());
            return () => store.SetQuotationStatus(account, project.Id, quote.Id, (QuotationStatus)status.SelectedItem, RequiredDate(date));
        });

    private void EditInvoice(Window owner, Project project) => WorkspaceForm(owner, "New invoice", panel =>
    {
        var number = FormText(panel, "Invoice number");
        var date = FormDate(panel, "Invoice date", DemoStore.CairoToday());
        var due = FormDate(panel, "Due date (optional)");
        var currency = FormCurrency(panel, project);
        var amount = FormText(panel, "Amount");
        var note = FormText(panel, "Note (optional)");
        return () => store.AddInvoice(account, project.Id, currency.Text, number.Text, RequiredDate(date), due.Date,
            ReadAmount(amount.Text, "amount") ?? 0, note.Text);
    });

    private sealed record InvoiceChoice(Guid? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private void EditTransaction(Window owner, Project project) => WorkspaceForm(owner, "Record transaction", panel =>
    {
        if (project.EffectiveFee == null)
            panel.Children.Add(new TextBlock { Text = "You can record a payment now. Set the agreed fee in Finance records to see the balance.", TextWrapping = TextWrapping.Wrap });
        var kind = FormSelect(panel, "Type", Enum.GetValues<FinanceEntryKind>());
        var date = FormDate(panel, "Transaction date", DemoStore.CairoToday());
        var currency = FormCurrency(panel, project);
        var amount = FormText(panel, "Amount");
        var reference = FormText(panel, "Reference");
        var invoice = FormSelect(panel, "Apply to", new[] { new InvoiceChoice(null, "Project balance") }
            .Concat((project.Finance?.Invoices ?? []).Where(row => row.Void is null).Select(row => new InvoiceChoice(row.Id, row.Number))));
        var note = FormText(panel, "Note (optional)");
        var receipt = FormAttachment(owner, panel, "Attach receipt…");
        return () => store.AddPayment(account, project.Id, currency.Text, (FinanceEntryKind)kind.SelectedItem, RequiredDate(date),
            ReadAmount(amount.Text, "amount") ?? 0, reference.Text, note.Text, (invoice.SelectedItem as InvoiceChoice)?.Id, receipt());
    });

    private static TextBox FormCurrency(Panel panel, Project project)
    {
        var input = FormText(panel, "Currency", project.EffectiveCurrency ?? DemoStore.RegionalCurrency(project.Region) ?? "");
        input.IsReadOnly = project.EffectiveCurrency is not null;
        input.MaxLength = 3;
        return input;
    }

    private void ToggleExtraColumns(object sender, RoutedEventArgs e)
    {
        var visibility = VisibleWhen(((CheckBox)sender).IsChecked == true);
        if (sender is not CheckBox { Tag: DataGrid grid }) return;
        foreach (var column in grid.Columns.Skip(6))
            column.Visibility = visibility;
    }

    private void DownloadInvoicePdf(object sender, System.Windows.RoutedEventArgs e) => TryAction(() =>
    {
        if (!account.Can(P.FinanceExport) || AccountingGrid.SelectedItem is not Project selected)
            throw new ArgumentException("Select a project in Accounting.");
        if (selected.ActiveBatch != null)
            throw new ArgumentException($"Already invoiced on {selected.ActiveBatch.Number}. Use Monthly invoice → Issued to download it.");
        if (selected.Finance is null && (FeeBox.Text != (selected.Fee?.ToString("0.00", CultureInfo.InvariantCulture) ?? "") ||
            PaidBox.Text != (selected.PaidAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "") ||
            CurrencyBox.Text != selected.EffectiveCurrency))
            throw new ArgumentException("Save the opening figures before downloading the invoice.");
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"Invoice-{selected.Id}.pdf", Filter = "PDF invoice (*.pdf)|*.pdf" };
        if (dialog.ShowDialog(this) != true) return "";
        InvoicePdf.Export(selected, dialog.FileName);
        return $"Saved {dialog.SafeFileName}.";
    });

    private static Func<BriefAttachment?> FormAttachment(Window owner, Panel panel, string label, BriefAttachment? initial = null)
    {
        BriefAttachment? selected = initial;
        var button = WorkspaceButton(initial?.Name ?? label);
        panel.Children.Add(button);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(feedback);
        button.Click += (_, _) =>
        {
            var picker = new OpenFileDialog { Title = label };
            if (picker.ShowDialog(Window.GetWindow(button) ?? owner) != true)
                return;
            try
            {
                var info = new FileInfo(picker.FileName);
                if (info.Length == 0 || info.Length > DemoStore.AttachmentLimit)
                    throw new ArgumentException("Choose a file up to 10 MB.");
                selected = new BriefAttachment(info.Name, File.ReadAllBytes(info.FullName));
                button.Content = selected.Name;
                feedback.Text = "";
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            { feedback.Text = error.Message; }
        };
        return () => selected;
    }
}
