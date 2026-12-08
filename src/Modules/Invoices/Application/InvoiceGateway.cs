using LedgerFlow.Modules.Invoices.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Invoices.Application;

/// <summary>
/// Cross-module gateway for other modules (Approvals, Payments) to query and transition Invoices
/// without introducing circular dependencies with ApprovalOrchestrator.
/// </summary>
public sealed class InvoiceGateway(
    IInvoicesDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    ILedgerService ledgerService,
    IOutboxWriter outbox) : IInvoiceGateway
{
    public async Task<InvoiceSummaryDto?> GetInvoiceSummaryAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var inv = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (inv is null) return null;

        return new InvoiceSummaryDto(
            inv.Id,
            inv.CompanyId,
            inv.InvoiceNumber,
            inv.VendorName,
            inv.VendorTaxId,
            inv.VendorIban,
            inv.NetAmount,
            inv.TaxAmount,
            inv.TotalAmount,
            inv.Currency,
            inv.Status.ToString(),
            inv.CreatedByUserId,
            inv.IssueDateUtc,
            inv.DueDateUtc,
            inv.Version);
    }

    public async Task MarkPendingApprovalAsync(Guid invoiceId, Guid workflowId, CancellationToken ct = default)
    {
        var inv = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);
        inv.MarkPendingApproval(workflowId);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkApprovedAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var inv = await db.Invoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);

        // Post Accounts Payable accrual in Double-Entry Ledger upon final invoice approval:
        // DR Expense Account(s) (Net) + DR Input VAT Receivable (Tax) / CR Accounts Payable (Total)
        var lines = new List<JournalLineInput>();
        foreach (var line in inv.Lines)
        {
            lines.Add(new JournalLineInput(
                line.ExpenseAccountCode,
                line.NetAmount,
                0m,
                $"Invoice {inv.InvoiceNumber} - {line.Description}"));
        }

        if (inv.TaxAmount > 0m)
        {
            lines.Add(new JournalLineInput(
                StandardAccountCodes.InputVatReceivable,
                inv.TaxAmount,
                0m,
                $"Input VAT for Invoice {inv.InvoiceNumber}"));
        }

        lines.Add(new JournalLineInput(
            StandardAccountCodes.AccountsPayable,
            0m,
            inv.TotalAmount,
            $"AP Accrual - {inv.VendorName} ({inv.InvoiceNumber})"));

        var posted = await ledgerService.PostJournalEntryAsync(new PostJournalEntryCommand(
            ReferenceNumber: $"AP-{inv.InvoiceNumber}",
            SourceModule: "Invoices",
            SourceEntityId: inv.Id,
            Description: $"Invoice approval accrual for {inv.VendorName} ({inv.InvoiceNumber})",
            Currency: inv.Currency,
            EntryDateUtc: DateTime.UtcNow,
            Lines: lines), ct);

        inv.MarkApproved(posted.JournalEntryId);

        outbox.Enqueue("invoice.approved", new
        {
            inv.Id,
            inv.InvoiceNumber,
            inv.VendorName,
            inv.TotalAmount,
            inv.Currency,
            JournalEntryId = posted.JournalEntryId
        }, currentUser.CorrelationId);

        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkRejectedAsync(Guid invoiceId, string reason, CancellationToken ct = default)
    {
        var inv = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);
        inv.MarkRejected(reason);

        outbox.Enqueue("invoice.rejected", new
        {
            inv.Id,
            inv.InvoiceNumber,
            Reason = reason
        }, currentUser.CorrelationId);

        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkScheduledForPaymentAsync(Guid invoiceId, Guid paymentOrderId, CancellationToken ct = default)
    {
        var inv = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);
        inv.MarkScheduledForPayment(paymentOrderId);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkPaidAsync(Guid invoiceId, Guid paymentOrderId, DateTime paidAtUtc, CancellationToken ct = default)
    {
        var inv = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);
        inv.MarkPaid(paymentOrderId, paidAtUtc);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task MarkReversedAsync(Guid invoiceId, string reason, CancellationToken ct = default)
    {
        var inv = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);
        inv.MarkReversed(reason);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
