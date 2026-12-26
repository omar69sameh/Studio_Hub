using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

public partial class MainWindow
{
    private void ConfigureIntakeStage()
    {
        var lanes = new List<string>();
        if (account.Role == DemoRole.Admin && account.Can(P.Assign))
            lanes.AddRange([DemoStore.ProjectsLane, DemoStore.VariationsLane]);
        if (account.Can(P.Holds)) lanes.Add(DemoStore.HoldLane);
        if (account.Role == DemoRole.Admin && account.Can(P.Assign | P.ReviewFinal)) lanes.Add(DemoStore.CompletedLane);
        IntakeStatus.ItemsSource = lanes;
        IntakeStatus.Visibility = VisibleWhen(lanes.Count > 0);
        IntakeStagePanel.Visibility = VisibleWhen(lanes.Count > 0 || account.Can(P.Assign));
        QuickLead.SelectionChanged += (_, _) => ShowMissing();
        IntakeStatus.SelectionChanged += (_, _) =>
        {
            bool active = DemoStore.InProgress(IntakeStatus.SelectedItem as string);
            IntakeApproval.Visibility = VisibleWhen(active);
            bool completed = IntakeStatus.SelectedItem as string == DemoStore.CompletedLane;
            QuickTeam.Visibility = CreateAssign.Visibility = VisibleWhen(account.Can(P.Assign));
            QuickTeamHeading.Text = active || completed ? "Design team" : "Assign now (optional)";
            QuickLeadLabel.Content = completed ? "Completed by *" : active ? "Designer *" : "Designer";
            CreateAssign.Content = completed ? "Record completed project" : "Create & assign";
            CreateProjectButton.Visibility = VisibleWhen(!active && !completed);
            CreateProjectButton.Content = account.Can(P.Assign) ? "Save without assigning" : "Save project";
            ShowMissing();
            IntakeDateLabel.Content = !active
                ? "Design deadline (optional)" : "Design deadline *";
        };
        IntakeApproval.Visibility = Visibility.Collapsed;
        IntakeStatus.SelectedIndex = 0;
        RegionBox.SelectionChanged += (_, _) =>
            IntakeCurrency.Text = DemoStore.RegionalCurrency(RegionBox.SelectedItem as string ?? "") ?? "";
    }

    private static DemoStore.ProposalTerms ReadTerms(TextBox amount, TextBox currency)
    {
        var fee = ReadAmount(amount.Text, "approved fee");
        if (fee is null or <= 0) throw new ArgumentException("Enter the approved project fee.");
        return new(fee.Value, currency.Text);
    }

    private DemoStore.IntakeStage? ReadIntakeStage()
    {
        if (IntakeStatus.SelectedItem is not string lane) return null;
        if (lane != DemoStore.HoldLane && QuickLead.SelectedValue is not string)
            throw new ArgumentException(lane == DemoStore.CompletedLane ? "Choose who finished the project." : "Choose a designer.");
        if (lane == DemoStore.CompletedLane && MessageBox.Show(this,
            "Record this project as delivered today? You can confirm its fee from project details.",
            "Completed project", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            throw new ArgumentException("Project not saved.");
        if (!DemoStore.InProgress(lane)) return new(lane, QuickDue.Date, null);
        if (QuickDue.Date == null) throw new ArgumentException("Choose a design deadline to start work.");
        return new(lane, QuickDue.Date, ReadTerms(IntakeFee, IntakeCurrency));
    }

    private Func<DemoStore.ProposalTerms> ProposalFields(StackPanel panel, Project project)
    {
        var amount = FormText(panel, "Approved fee", project.EffectiveFee?.ToString("0.00", CultureInfo.InvariantCulture) ?? "");
        amount.IsReadOnly = !project.CanSetAgreedFee;
        var currency = FormCurrency(panel, project);
        panel.Children.Add(Caption("Saving confirms client approval and notifies Accounting."));
        return () => ReadTerms(amount, currency);
    }

    private bool ConfirmBoardAssignment(Project project, bool completing, out DemoStore.ProposalTerms? terms,
        out DateOnly? deadline, out string? designer)
    {
        DemoStore.ProposalTerms? approved = null;
        DateOnly? due = null;
        string? lead = null;
        WorkspaceForm(this, completing ? "Complete project" : "Start project", panel =>
        {
            panel.Children.Add(Caption(project.Title + " · " + project.ClientLabel));
            ComboBox? people = null;
            if (project.Lead == null)
            {
                people = FormSelect(panel, completing ? "Completed by *" : "Designer *", store.DesignChoices([]));
                people.DisplayMemberPath = nameof(DemoPerson.Name);
                people.SelectedIndex = -1;
            }
            var date = !completing && project.Due == null ? FormDate(panel, "Design deadline") : null;
            var read = !completing && project.Approval == null ? ProposalFields(panel, project) : null;
            return () =>
            {
                var selected = project.Lead ?? (people?.SelectedItem as DemoPerson)?.Id
                    ?? throw new ArgumentException("Choose a designer.");
                due = date == null ? project.Due : RequiredDate(date);
                approved = read?.Invoke();
                lead = selected;
            };
        });
        terms = approved;
        deadline = due;
        designer = lead;
        return lead != null;
    }

    private void EditProposal(object sender, RoutedEventArgs e)
    {
        if (ProjectsGrid.SelectedItem is not Project project) return;
        WorkspaceForm(this, "Approved proposal", panel =>
        {
            panel.Children.Add(Caption(project.Title + " · " + project.ClientLabel));
            var read = ProposalFields(panel, project);
            return () => store.ConfirmFee(project.Id, account, read());
        });
        RefreshAssignmentProjects(project.Id);
        if (account.CanViewFinance) LoadAccountingProjects(project.Id);
    }

    private sealed record InvoiceOption(string Label, AgencyInvoice? Invoice, string Hint = "");

    private void OpenMonthlyInvoice(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var window = DialogWindow(this, "Monthly agency invoice", 590, 640);
        var panel = new StackPanel { Margin = new Thickness(24) };
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = "Monthly agency invoice", Style = (Style)FindResource("SectionTitle") });
        var mode = FormSelect(panel, "Invoices", new[] { "Unbilled deliveries", "Issued" });
        var choices = FormSelect(panel, "Agency · delivery month · currency", Array.Empty<InvoiceOption>());
        choices.DisplayMemberPath = nameof(InvoiceOption.Label);
        System.Windows.Automation.AutomationProperties.SetAutomationId(choices, "MonthlyInvoiceChoices");
        var details = new TextBlock { Margin = new Thickness(0,16,0,12), TextWrapping = TextWrapping.Wrap, LineHeight = 26 };
        panel.Children.Add(details);
        var action = WorkspaceButton("");
        action.Style = (Style)FindResource("Primary");
        panel.Children.Add(action);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(feedback);
        void Preview()
        {
            feedback.Text = "";
            bool issued = mode.SelectedIndex == 1;
            action.Content = issued ? "Download PDF" : "Issue invoice & save PDF";
            var option = choices.SelectedItem as InvoiceOption;
            action.IsEnabled = option?.Invoice != null;
            if (option?.Invoice is not AgencyInvoice invoice)
            {
                details.Text = option?.Hint ?? "";
                return;
            }
            details.Text = string.Join("\n", invoice.Lines.Select(l => $"{l.ProjectId}   {l.Title}   ·   {l.Fee:N2}")) +
                $"\n\nSubtotal   {invoice.Subtotal:N2}\nPayments   {invoice.Paid:N2}     Credits   {invoice.Credits:N2}\nTotal   {invoice.Currency} {invoice.Total:N2}";
        }
        void Load()
        {
            bool issued = mode.SelectedIndex == 1;
            var options = store.MonthlyInvoices(account, issued)
                .Select(i => new InvoiceOption(i.ToString().Trim(), i)).ToList();
            if (!issued)
            {
                foreach (var group in store.AwaitingInvoiceFee(account)
                    .GroupBy(p => (Agency: p.Client.Trim().ToUpperInvariant(), Month: StartOfMonth(p.DeliveredOn!.Value))))
                {
                    string label = $"{group.First().Client} · {group.Key.Month:MMM yyyy} · Awaiting fee approval";
                    string hint = string.Join("\n", group.Select(p => $"{p.Id} · {p.Title}")) +
                        "\nAn admin can open Project details and select Confirm approved fee. The project will then be ready to invoice.";
                    options.Add(new InvoiceOption(label, null, hint));
                }
            }
            choices.IsEnabled = options.Count > 0;
            if (options.Count == 0)
                options.Add(new InvoiceOption(issued ? "No issued invoices" : "No unbilled deliveries", null,
                    issued ? "Issued monthly invoices will appear here." : "Agency projects appear here after delivery. Already invoiced projects are excluded."));
            choices.ItemsSource = options;
            choices.SelectedIndex = 0;
            Preview();
        }
        mode.SelectionChanged += (_, _) => Load();
        choices.SelectionChanged += (_, _) => Preview();
        Load();
        action.Click += (_, _) =>
        {
            if (choices.SelectedItem is not InvoiceOption { Invoice: AgencyInvoice invoice }) return;
            var picker = new SaveFileDialog { Filter = "PDF invoice (*.pdf)|*.pdf",
                FileName = invoice.Number == "" ? $"Invoice-{string.Concat(invoice.Agency.Where(char.IsLetterOrDigit))}-{invoice.Month:yyyy-MM}-{invoice.Currency}.pdf" : invoice.Number + ".pdf" };
            if (picker.ShowDialog(window) != true) return;
            try
            {
                if (mode.SelectedIndex == 0)
                {
                    if (MessageBox.Show(window, $"Issue one invoice to {invoice.Agency} for {invoice.Currency} {invoice.Total:N2}? This records all {invoice.Lines.Length} projects.",
                        "Confirm invoice", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    invoice = store.IssueMonthlyInvoice(account, invoice);
                    mode.SelectedIndex = 1;
                    choices.SelectedItem = choices.Items.Cast<InvoiceOption>().Single(i => i.Invoice?.Number == invoice.Number);
                }
                InvoicePdf.Export(invoice, picker.FileName);
                feedback.Text = $"Saved {invoice.Number} · {picker.SafeFileName}";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                feedback.Text = (invoice.Number.Length == 0 ? "" : $"{invoice.Number} is recorded. Retry from Issued. ") + error.Message;
            }
        };
        window.ShowDialog();
        LoadAccountingProjects((AccountingGrid.SelectedItem as Project)?.Id);
        return feedback.Text;
    });
}
