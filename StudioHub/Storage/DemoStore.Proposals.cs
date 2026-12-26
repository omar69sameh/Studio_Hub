using System.Text.Json.Serialization;

namespace StudioHub;

public sealed record ProposalApproval(decimal Fee, string Currency, DateTimeOffset At, string By, Guid NoticeId);
public sealed record InvoiceShare(string Title, string Agency, DateOnly Month, decimal Paid, decimal Credits);
internal sealed record AgencyLine(string ProjectId, string Title, decimal Fee, decimal Paid, decimal Credits);
internal sealed record AgencyInvoice(string Agency, DateOnly Month, string Currency, AgencyLine[] Lines,
    string Number = "", DateOnly Date = default)
{
    internal decimal Subtotal => Lines.Sum(l => l.Fee);
    internal decimal Paid => Lines.Sum(l => l.Paid);
    internal decimal Credits => Lines.Sum(l => l.Credits);
    internal decimal Total => Subtotal - Paid - Credits;
    public override string ToString() => $"{Agency} · {Month:MMM yyyy} · {Currency} · {Lines.Length} project(s)  {Number}";
}

public sealed partial record Project
{
    [JsonIgnore] internal ProjectInvoice? ActiveBatch =>
        Finance?.Invoices.FirstOrDefault(i => i.Share != null && i.Void == null);
}

internal sealed partial class DemoStore
{
    internal sealed record ProposalTerms(decimal Fee, string Currency);
    internal sealed record IntakeStage(string Lane, DateOnly? Due, ProposalTerms? Terms);
    internal static bool InProgress(string? lane) => lane is ProjectsLane or VariationsLane;

    private Project StartProduction(Project project, DemoAccount actor, ProposalTerms? terms)
    {
        if (string.IsNullOrWhiteSpace(project.Lead)) throw new ArgumentException("Choose a designer to start work.");
        if (project.Due == null) throw new ArgumentException("Set the project deadline to start work.");
        return project.Approval != null ? project : WithApproval(project, actor, terms);
    }

    private Project WithApproval(Project p, DemoAccount actor, ProposalTerms? terms)
    {
        actor.Require(P.Assign);
        RequireSession(P.Assign);
        if (actor.Role != DemoRole.Admin || sessionId != null && sessionId != actor.PersonId)
            throw new ArgumentException("An admin must confirm the approved proposal.");
        if (terms == null) throw new ArgumentException("Enter the approved project fee.");
        ValidateFinanceAmount(terms.Fee);
        string currency = FinanceCurrency(p, terms.Currency);
        if (p.Finance?.Invoices.Any(i => i.Void == null) == true)
            throw new ArgumentException("This project is already invoiced. Check its finance records.");
        if (!p.CanSetAgreedFee && p.EffectiveFee != terms.Fee)
            throw new ArgumentException("The fee must match the accepted quotation.");
        if (p.Approval?.Fee == terms.Fee) return p;
        var approval = new ProposalApproval(terms.Fee, currency, DateTimeOffset.UtcNow, actor.PersonId, Guid.NewGuid());
        var prefix = p.Approval == null ? "Proposal approved" : "Approved fee updated";
        var notice = new ProjectNotice(approval.NoticeId, ProjectNoticeKind.FeesReady, null,
            $"{prefix} · {p.ClientLabel} · {currency} {terms.Fee:N2}", approval.At);
        var updated = p.Finance is { } ledger
            ? p with { Finance = p.CanSetAgreedFee ? ledger with { OpeningFee = terms.Fee } : ledger }
            : p with { Fee = terms.Fee, FeeCurrency = currency };
        return updated with { Approval = approval, Notices = [.. p.Notices ?? [], notice] };
    }

    internal void ConfirmFee(string id, DemoAccount actor, ProposalTerms terms)
    {
        var project = FinanceProject(id);
        if (project.DeliveredOn == null && project.Approval == null && (project.AgendaStage == HoldLane || project.Due == null))
            throw new ArgumentException("Start the project from Agenda to approve the proposal.");
        Replace(WithApproval(project, actor, terms));
    }

    private void RequireInvoiceAccess(DemoAccount actor)
    {
        actor.Require(P.Finance | P.Invoices | P.FinanceExport);
        if (sessionId != null && sessionId != actor.PersonId) throw new ArgumentException("Sign in again.");
        RequireSession(P.Finance | P.Invoices | P.FinanceExport);
    }

    private IEnumerable<Project> UnbilledAgencyDeliveries()
    {
        var today = CairoToday();
        return Projects.Where(p => p.DeliveredOn is DateOnly day && day <= today &&
            p.IsFreelance != true && !string.IsNullOrWhiteSpace(p.Client) &&
            p.Finance?.Invoices.Any(i => i.Void == null) != true);
    }

    internal Project[] AwaitingInvoiceFee(DemoAccount actor)
    {
        RequireInvoiceAccess(actor);
        return UnbilledAgencyDeliveries().Where(p => p.Approval == null).OrderByDescending(p => p.DeliveredOn).ToArray();
    }

    internal AgencyInvoice[] MonthlyInvoices(DemoAccount actor, bool issued)
    {
        RequireInvoiceAccess(actor);
        if (issued)
            return Projects.Where(p => p.ActiveBatch != null).GroupBy(p => p.ActiveBatch!.Id).Select(group =>
            {
                var first = group.First().ActiveBatch!;
                return new AgencyInvoice(first.Share!.Agency, first.Share.Month, first.Currency,
                    group.OrderBy(p => p.Id).Select(p =>
                    {
                        var i = p.ActiveBatch!;
                        return new AgencyLine(p.Id, i.Share!.Title, i.Amount, i.Share.Paid, i.Share.Credits);
                    }).ToArray(), first.Number, first.Date);
            }).OrderByDescending(i => i.Date).ThenBy(i => i.Agency).ToArray();

        return UnbilledAgencyDeliveries().Where(p => p.Approval != null)
            .GroupBy(p => (Agency: p.Client.Trim().ToUpperInvariant(), Month: new DateOnly(p.DeliveredOn!.Value.Year,
                p.DeliveredOn.Value.Month, 1), p.Approval!.Currency))
            .Select(group => new AgencyInvoice(group.First().Client.Trim(), group.Key.Month, group.Key.Currency,
                group.OrderBy(p => p.Id).Select(p => new AgencyLine(p.Id, p.Title, p.Approval!.Fee,
                    p.EffectivePaid, p.EffectiveCredits)).ToArray()))
            .OrderByDescending(i => i.Month).ThenBy(i => i.Agency).ToArray();
    }

    internal AgencyInvoice IssueMonthlyInvoice(DemoAccount actor, AgencyInvoice draft)
    {
        var current = MonthlyInvoices(actor, false).SingleOrDefault(i => i.Agency == draft.Agency &&
            i.Month == draft.Month && i.Currency == draft.Currency);
        if (current == null || !current.Lines.SequenceEqual(draft.Lines) || draft.Number.Length != 0)
            throw new ArgumentException("This selection changed or was already invoiced. Reopen monthly invoices.");
        if (current.Total < 0) throw new ArgumentException("Check the overpayment before invoicing.");
        var date = CairoToday();
        var used = Projects.Concat(archived).SelectMany(p => p.Finance?.Invoices ?? [])
            .Select(i => i.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int index = 1;
        while (used.Contains($"INV-{date:yyyyMM}-{index:D3}")) index++;
        var invoice = current with { Number = $"INV-{date:yyyyMM}-{index:D3}", Date = date };
        var batchId = Guid.NewGuid();
        var lines = invoice.Lines.ToDictionary(l => l.ProjectId);
        var updated = Projects.Select(p =>
        {
            if (!lines.TryGetValue(p.Id, out var line)) return p;
            ValidateFinanceDate(date, p);
            var ledger = FinanceRecords(p, invoice.Currency);
            var share = new InvoiceShare(line.Title, invoice.Agency, invoice.Month, line.Paid, line.Credits);
            var row = new ProjectInvoice(batchId, invoice.Number, date, null, line.Fee,
                invoice.Currency, $"Agency invoice · {invoice.Agency} · {invoice.Month:MMMM yyyy}", Share: share);
            return p with { Finance = ledger with { Invoices = [.. ledger.Invoices, row] } };
        }).ToArray();
        Save(updated, $"Issued {invoice.Number} · {invoice.Agency}");
        return invoice;
    }

    private void VoidAgencyInvoice(Guid id, FinanceCorrection correction)
    {
        var updated = Projects.Select(p =>
        {
            if (p.ActiveBatch?.Id != id) return p;
            var ledger = p.Finance!;
            if (ledger.Payments.Any(payment => payment.InvoiceId == id && payment.Void == null))
                throw new ArgumentException("Correct all linked transactions before voiding the agency invoice.");
            return p with { Finance = ledger with { Invoices = ledger.Invoices.Select(i =>
                i.Id == id ? i with { Void = correction } : i).ToArray() } };
        }).ToArray();
        Save(updated);
    }
}
