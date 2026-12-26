using System.Text.Json.Serialization;

namespace StudioHub;

public enum QuotationStatus { Draft, ReadyForApproval, Issued, Accepted, Rejected, Expired, Superseded }
public enum FinanceEntryKind { Payment, Refund, Credit }

public sealed record QuoteLine(string Description, decimal Quantity, decimal UnitPrice)
{
    public decimal Total => decimal.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}

public sealed record QuoteStatusChange(QuotationStatus Status, DateOnly Date, DateTimeOffset RecordedAt, string RecordedBy);

public sealed record ProjectQuotation(Guid Id, string Number, int Version, DateOnly Date, string Client, string Currency,
    string Scope, QuoteLine[] Lines, DateOnly? ValidThrough, BriefAttachment? Document, QuoteStatusChange[] History)
{
    public decimal Total => Lines.Sum(line => line.Total);
    public QuotationStatus Status => History.Last().Status;
    public QuotationStatus? StatusThrough(DateOnly cutoff) =>
        History.LastOrDefault(change => change.Date <= cutoff)?.Status;
}

public sealed record FinanceCorrection(string Reason, DateTimeOffset RecordedAt, string RecordedBy)
{
    public DateOnly Date => DateOnly.FromDateTime(DemoStore.InCairo(RecordedAt).DateTime);
}

public sealed record ProjectInvoice(Guid Id, string Number, DateOnly Date, DateOnly? Due, decimal Amount,
    string Currency, string Note, FinanceCorrection? Void = null, InvoiceShare? Share = null);

public sealed record ProjectPayment(Guid Id, FinanceEntryKind Kind, DateOnly Date, decimal Amount, string Currency,
    string Reference, string Note, Guid? InvoiceId, BriefAttachment? Receipt, FinanceCorrection? Void = null)
{
    public decimal Cash => Kind == FinanceEntryKind.Payment ? Amount : Kind == FinanceEntryKind.Refund ? -Amount : 0m;
    public decimal Credit => Kind == FinanceEntryKind.Credit ? Amount : 0m;
}

public sealed record ProjectFinance(string Currency, decimal? OpeningFee, decimal OpeningPaid,
    ProjectQuotation[] Quotations, ProjectInvoice[] Invoices, ProjectPayment[] Payments);

public sealed partial record Project
{
    [JsonIgnore] public bool CanSetAgreedFee => Finance is null ||
        (!Finance.Quotations.Any(q => q.Status == QuotationStatus.Accepted) &&
         (Finance.OpeningFee != null || !Finance.Invoices.Any(i => i.Void == null)));
    [JsonIgnore] public string? EffectiveCurrency => Finance?.Currency ?? FeeCurrency;
    [JsonIgnore] public decimal? EffectiveFee => Finance is null ? Fee : FinanceTotalsThrough(DateOnly.MaxValue).Fees;
    [JsonIgnore] public decimal EffectivePaid => Finance is null ? PaidAmount ?? 0m : FinanceTotalsThrough(DateOnly.MaxValue).Paid;
    [JsonIgnore] public decimal EffectiveCredits => Finance is null ? 0m : FinanceTotalsThrough(DateOnly.MaxValue).Credits;

    internal (decimal? Fees, decimal Paid, decimal Credits) FinanceTotalsThrough(DateOnly cutoff)
    {
        if (Received > cutoff)
            return (null, 0, 0);
        if (Finance is not { } finance)
            return (Fee, PaidAmount ?? 0m, 0);
        var accepted = finance.Quotations.LastOrDefault(quote => quote.StatusThrough(cutoff) == QuotationStatus.Accepted);
        var invoices = finance.Invoices.Where(invoice => invoice.Date <= cutoff && (invoice.Void is null || invoice.Void.Date > cutoff)).ToArray();
        var entries = finance.Payments.Where(entry => entry.Date <= cutoff && (entry.Void is null || entry.Void.Date > cutoff)).ToArray();
        return (accepted?.Total ?? finance.OpeningFee ?? (invoices.Length == 0 ? null : invoices.Sum(invoice => invoice.Amount)),
            finance.OpeningPaid + entries.Sum(entry => entry.Cash), entries.Sum(entry => entry.Credit));
    }
}

internal sealed partial class DemoStore
{
    private static string FinanceCurrency(Project project, string currency)
    {
        string code = currency.Trim().ToUpperInvariant();
        if (code.Length == 0)
            code = project.EffectiveCurrency ?? RegionalCurrency(project.Region) ?? "";
        if (code.Length != 3 || code.Any(letter => letter is < 'A' or > 'Z'))
            throw new ArgumentException("Enter a three-letter currency code such as EGP.");
        if (project.EffectiveCurrency is string saved && !code.Equals(saved, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"This project already uses {saved}.");
        return code;
    }


    private Project FinanceProject(string id) =>
        Projects.FirstOrDefault(project => project.Id == id) ?? throw new ArgumentException("Select a project.");

    private static ProjectFinance FinanceRecords(Project project, string currency)
    {
        string code = FinanceCurrency(project, currency);
        return project.Finance ?? new(code, project.Fee, project.PaidAmount ?? 0m, [], [], []);
    }

    private static void ValidateFinanceDate(DateOnly date, Project project)
    {
        if (date < project.Received || date > CairoToday())
            throw new ArgumentException("Choose a date from project intake through today.");
    }

    private static void ValidateFinanceAmount(decimal amount)
    {
        if (amount <= 0 || amount > 999999999999m || decimal.Round(amount, 2) != amount)
            throw new ArgumentException("Enter a positive amount with up to two decimal places.");
    }

    internal ProjectQuotation AddQuotation(DemoAccount actor, string projectId, string currency, string number, DateOnly date,
        string scope, QuoteLine[] lines, DateOnly? validThrough, BriefAttachment? document, Guid? revisionOf)
    {
        actor.Require(P.Quotes);
        var project = FinanceProject(projectId);
        var finance = FinanceRecords(project, currency);
        ValidateFinanceDate(date, project);
        if (validThrough < date || string.IsNullOrWhiteSpace(scope) || lines.Length == 0)
            throw new ArgumentException("Enter the scope and at least one line, and check the validity date.");
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line.Description) || line.Quantity <= 0 || line.Quantity > 1000000m)
                throw new ArgumentException("Each line needs a description and a positive quantity.");
            ValidateFinanceAmount(line.UnitPrice);
            ValidateFinanceAmount(line.Total);
        }
        var previous = finance.Quotations.FirstOrDefault(quote => quote.Id == revisionOf);
        if (previous is not null && date < previous.Date)
            throw new ArgumentException("A revision cannot precede the earlier quotation.");
        number = previous?.Number ?? number.Trim();
        if (number.Length == 0 || (revisionOf.HasValue && previous is null))
            throw new ArgumentException("Enter a quotation number or select the version to revise.");
        if (Projects.SelectMany(row => row.Finance?.Quotations ?? []).Any(quote =>
            quote.Number.Equals(number, StringComparison.OrdinalIgnoreCase)
            && (previous is null || !finance.Quotations.Any(own => own.Id == quote.Id))))
            throw new ArgumentException("That quotation number already exists. Select the existing quotation to create a revision.");
        int version = previous is null ? 1 : finance.Quotations.Where(quote => quote.Number == number).Max(quote => quote.Version) + 1;
        var created = new ProjectQuotation(Guid.NewGuid(), number, version, date, project.Client, finance.Currency, scope.Trim(),
            lines, validThrough, document, [new(QuotationStatus.Draft, date, DateTimeOffset.UtcNow, actor.PersonId)]);
        Replace(project with { Finance = finance with { Quotations = [.. finance.Quotations, created] } });
        return created;
    }

    internal void SetQuotationStatus(DemoAccount actor, string projectId, Guid id, QuotationStatus status, DateOnly date)
    {
        actor.Require(P.Quotes);
        var project = FinanceProject(projectId);
        var finance = project.Finance ?? throw new ArgumentException("Add a quotation first.");
        var quote = finance.Quotations.FirstOrDefault(row => row.Id == id) ?? throw new ArgumentException("Select a quotation.");
        ValidateFinanceDate(date, project);
        bool allowed = (quote.Status, status) switch
        {
            (QuotationStatus.Draft, QuotationStatus.ReadyForApproval) => true,
            (QuotationStatus.ReadyForApproval, QuotationStatus.Issued) => true,
            (QuotationStatus.Issued, QuotationStatus.Accepted or QuotationStatus.Rejected or QuotationStatus.Expired) => true,
            _ => false
        };
        if (!allowed || date < quote.History.Last().Date)
            throw new ArgumentException("That status change or effective date is unavailable for this quotation.");
        if (status is QuotationStatus.Issued or QuotationStatus.Accepted && quote.ValidThrough < date)
            throw new ArgumentException("This quotation is past its validity date. Record an expiry or create a revision.");
        if (status == QuotationStatus.Accepted && project.Approval is { } approved && quote.Total != approved.Fee)
            throw new ArgumentException("The quotation must match the approved fee.");
        var current = finance.Quotations.LastOrDefault(row => row.Status == QuotationStatus.Accepted);
        if (status == QuotationStatus.Accepted && current is not null && (date < current.History.Last().Date ||
            current.Number == quote.Number && current.Version > quote.Version))
            throw new ArgumentException("A newer accepted quotation is already in effect.");
        var now = DateTimeOffset.UtcNow;
        var quotes = finance.Quotations.Select(row => row.Id == id
            ? row with { History = [.. row.History, new(status, date, now, actor.PersonId)] }
            : status == QuotationStatus.Accepted && row.Status == QuotationStatus.Accepted
                ? row with { History = [.. row.History, new(QuotationStatus.Superseded, date, now, actor.PersonId)] } : row).ToArray();
        Replace(project with { Finance = finance with { Quotations = quotes } });
    }

    internal ProjectInvoice AddInvoice(DemoAccount actor, string projectId, string currency, string number, DateOnly date,
        DateOnly? due, decimal amount, string note)
    {
        actor.Require(P.Invoices);
        if (FinanceProject(projectId).ActiveBatch != null)
            throw new ArgumentException("This project is already on an agency invoice.");
        var project = FinanceProject(projectId);
        var finance = FinanceRecords(project, currency);
        ValidateFinanceDate(date, project);
        ValidateFinanceAmount(amount);
        number = number.Trim();
        if (number.Length == 0 || due < date)
            throw new ArgumentException("Enter an invoice number and a due date on or after the invoice date.");
        if (Projects.Concat(archived).SelectMany(row => row.Finance?.Invoices ?? []).Any(invoice => invoice.Number.Equals(number, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("That invoice number is already on record. Use a new number for a replacement.");
        var invoice = new ProjectInvoice(Guid.NewGuid(), number, date, due, amount, finance.Currency, note.Trim());
        Replace(project with { Finance = finance with { Invoices = [.. finance.Invoices, invoice] } });
        return invoice;
    }

    internal ProjectPayment AddPayment(DemoAccount actor, string projectId, string currency, FinanceEntryKind kind,
        DateOnly date, decimal amount, string reference, string note, Guid? invoiceId, BriefAttachment? receipt)
    {
        actor.Require(P.Payments);
        var project = FinanceProject(projectId);
        var finance = FinanceRecords(project, currency);
        ValidateFinanceDate(date, project);
        ValidateFinanceAmount(amount);
        if (!Enum.IsDefined(kind) || string.IsNullOrWhiteSpace(reference))
            throw new ArgumentException("Choose an entry type and enter a reference.");
        if (invoiceId.HasValue && !finance.Invoices.Any(invoice => invoice.Id == invoiceId && invoice.Date <= date && invoice.Void is null))
            throw new ArgumentException("Choose a valid invoice dated on or before the transaction.");
        if (kind == FinanceEntryKind.Refund && project.FinanceTotalsThrough(date).Paid < amount)
            throw new ArgumentException("The refund exceeds the amount paid through that date.");
        var entry = new ProjectPayment(Guid.NewGuid(), kind, date, amount, finance.Currency, reference.Trim(), note.Trim(), invoiceId, receipt);
        ValidateCashHistory(project, finance.OpeningPaid, [.. finance.Payments, entry]);
        Replace(project with { Finance = finance with { Payments = [.. finance.Payments, entry] } });
        return entry;
    }

    private static void ValidateCashHistory(Project project, decimal openingPaid, ProjectPayment[] entries)
    {
        var events = entries.SelectMany(entry => entry.Void is { } change
                ? new[] { (entry.Date, entry.Cash), (change.Date, -entry.Cash) }
                : [(entry.Date, entry.Cash)])
            .GroupBy(item => item.Date).OrderBy(day => day.Key);
        decimal balance = openingPaid;
        foreach (var day in events)
        {
            balance += day.Sum(item => item.Item2);
            if (balance < 0)
                throw new ArgumentException($"This change would leave {project.Id} with a negative paid balance on {day.Key:yyyy-MM-dd}.");
        }
    }

    internal void VoidFinanceEntry(DemoAccount actor, string projectId, Guid recordId, string reason)
    {
        actor.Require(P.Void);
        var project = FinanceProject(projectId);
        var finance = project.Finance ?? throw new ArgumentException("Select a finance record.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Enter a correction reason.");
        var correction = new FinanceCorrection(reason.Trim(), DateTimeOffset.UtcNow, actor.PersonId);
        if (finance.Payments.Any(entry => entry.Id == recordId && entry.Void is null))
        {
            var payments = finance.Payments.Select(entry => entry.Id == recordId ? entry with { Void = correction } : entry).ToArray();
            ValidateCashHistory(project, finance.OpeningPaid, payments);
            Replace(project with { Finance = finance with { Payments = payments } });
            return;
        }
        if (project.ActiveBatch?.Id == recordId)
        {
            VoidAgencyInvoice(recordId, correction);
            return;
        }
        if (!finance.Invoices.Any(invoice => invoice.Id == recordId && invoice.Void is null))
            throw new ArgumentException("Select an active invoice or transaction.");
        if (finance.Payments.Any(entry => entry.InvoiceId == recordId && entry.Void is null))
            throw new ArgumentException("Correct the invoice's linked transactions before voiding it.");
        Replace(project with { Finance = finance with
        {
            Invoices = finance.Invoices.Select(invoice => invoice.Id == recordId ? invoice with { Void = correction } : invoice).ToArray()
        } });
    }
}
