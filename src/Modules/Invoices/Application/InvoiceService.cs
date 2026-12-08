using LedgerFlow.Modules.Invoices.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Invoices.Application;

public interface IInvoicesDbContext
{
    DbSet<Invoice> Invoices { get; }
    DbSet<InvoiceLine> InvoiceLines { get; }
}

public sealed record CreateInvoiceLineRequest(
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal TaxRatePercent,
    string ExpenseAccountCode = "6100");

public sealed record CreateInvoiceRequest(
    string InvoiceNumber,
    string VendorName,
    string VendorTaxId,
    string VendorIban,
    string Currency,
    DateTime IssueDateUtc,
    DateTime DueDateUtc,
    string? Notes,
    IReadOnlyList<CreateInvoiceLineRequest> Lines);

public sealed record SubmitInvoiceRequest(long? ExpectedVersion = null);
public sealed record ReverseInvoiceRequest(string Reason, long? ExpectedVersion = null);

public sealed record InvoiceLineDto(
    Guid Id,
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal TaxRatePercent,
    decimal NetAmount,
    decimal TaxAmount,
    decimal LineTotal,
    string ExpenseAccountCode);

public sealed record InvoiceDto(
    Guid Id,
    string InvoiceNumber,
    string VendorName,
    string VendorTaxId,
    string VendorIban,
    string Currency,
    DateTime IssueDateUtc,
    DateTime DueDateUtc,
    string? Notes,
    decimal NetAmount,
    decimal TaxAmount,
    decimal TotalAmount,
    string Status,
    bool IsOverdue,
    Guid CreatedByUserId,
    Guid? ApprovalWorkflowId,
    Guid? PaymentOrderId,
    Guid? AccrualJournalEntryId,
    string? RejectionReason,
    string? ReversalReason,
    DateTime CreatedAtUtc,
    DateTime? SubmittedAtUtc,
    DateTime? ApprovedAtUtc,
    DateTime? PaidAtUtc,
    DateTime? ReversedAtUtc,
    long Version,
    IReadOnlyList<InvoiceLineDto> Lines);

public sealed class InvoiceService(
    IInvoicesDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IApprovalOrchestrator approvalOrchestrator,
    ILedgerService ledgerService,
    IOutboxWriter outbox,
    IAuditWriter auditWriter)
{
    public async Task<InvoiceDto> CreateInvoiceAsync(CreateInvoiceRequest request, CancellationToken ct = default)
    {
        var normalizedNumber = request.InvoiceNumber.Trim().ToUpperInvariant();
        var duplicateExists = await db.Invoices.AnyAsync(
            i => i.CompanyId == currentUser.CompanyId
                 && i.InvoiceNumber == normalizedNumber
                 && i.VendorTaxId == request.VendorTaxId.Trim(),
            ct);

        if (duplicateExists)
            throw new ConflictException(
                $"Duplicate invoice detected: invoice '{normalizedNumber}' already exists for vendor tax ID '{request.VendorTaxId}'.",
                "DUPLICATE_INVOICE");

        var invoice = Invoice.Create(
            currentUser.CompanyId,
            request.InvoiceNumber,
            request.VendorName,
            request.VendorTaxId,
            request.VendorIban,
            request.Currency,
            request.IssueDateUtc,
            request.DueDateUtc,
            request.Notes,
            currentUser.UserId,
            request.Lines.Select(l => (l.Description, l.Quantity, l.UnitPrice, l.TaxRatePercent, l.ExpenseAccountCode)));

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            db.Invoices.Add(invoice);
            outbox.Enqueue("invoice.created", new
            {
                invoice.Id,
                invoice.InvoiceNumber,
                invoice.VendorName,
                invoice.TotalAmount,
                invoice.Currency
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Invoices",
            "InvoiceCreated",
            nameof(Invoice),
            invoice.Id.ToString(),
            null,
            new { invoice.InvoiceNumber, invoice.VendorName, invoice.TotalAmount, invoice.Currency, Status = invoice.Status.ToString() },
            ct: ct);

        return ToDto(invoice);
    }

    public async Task<InvoiceDto> SubmitForApprovalAsync(Guid invoiceId, SubmitInvoiceRequest? request = null, CancellationToken ct = default)
    {
        var invoice = await db.Invoices
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);

        if (request?.ExpectedVersion.HasValue == true && invoice.Version != request.ExpectedVersion.Value)
            throw new ConflictException(
                $"Optimistic concurrency conflict on Invoice '{invoice.InvoiceNumber}'. Expected version {request.ExpectedVersion}, actual {invoice.Version}.",
                "CONCURRENCY_CONFLICT");

        var before = new { Status = invoice.Status.ToString(), invoice.Version };

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            invoice.Submit();
            await unitOfWork.SaveChangesAsync(token);

            var workflowId = await approvalOrchestrator.StartApprovalWorkflowAsync(
                invoice.Id,
                invoice.InvoiceNumber,
                invoice.VendorName,
                invoice.TotalAmount,
                invoice.Currency,
                invoice.CreatedByUserId,
                token);

            invoice.MarkPendingApproval(workflowId);

            outbox.Enqueue("invoice.submitted_for_approval", new
            {
                invoice.Id,
                invoice.InvoiceNumber,
                WorkflowId = workflowId,
                invoice.TotalAmount,
                invoice.Currency
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Invoices",
            "InvoiceSubmittedForApproval",
            nameof(Invoice),
            invoice.Id.ToString(),
            before,
            new { Status = invoice.Status.ToString(), invoice.ApprovalWorkflowId, invoice.Version },
            ct: ct);

        return ToDto(invoice);
    }

    public async Task<InvoiceDto> ReverseInvoiceAsync(Guid invoiceId, ReverseInvoiceRequest request, CancellationToken ct = default)
    {
        var invoice = await db.Invoices
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);

        if (request.ExpectedVersion.HasValue && invoice.Version != request.ExpectedVersion.Value)
            throw new ConflictException(
                $"Optimistic concurrency conflict on Invoice '{invoice.InvoiceNumber}'.",
                "CONCURRENCY_CONFLICT");

        var before = new { Status = invoice.Status.ToString(), invoice.AccrualJournalEntryId, invoice.Version };

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            if (invoice.AccrualJournalEntryId.HasValue)
            {
                await ledgerService.ReverseJournalEntryAsync(
                    invoice.AccrualJournalEntryId.Value,
                    $"Invoice {invoice.InvoiceNumber} reversal: {request.Reason}",
                    token);
            }

            invoice.MarkReversed(request.Reason);

            outbox.Enqueue("invoice.reversed", new
            {
                invoice.Id,
                invoice.InvoiceNumber,
                request.Reason,
                invoice.TotalAmount,
                invoice.Currency
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Invoices",
            "InvoiceReversed",
            nameof(Invoice),
            invoice.Id.ToString(),
            before,
            new { Status = invoice.Status.ToString(), invoice.ReversalReason, invoice.Version },
            ct: ct);

        return ToDto(invoice);
    }

    public async Task<IReadOnlyList<InvoiceDto>> GetInvoicesAsync(string? status = null, string? search = null, CancellationToken ct = default)
    {
        var query = db.Invoices
            .AsNoTracking()
            .Include(i => i.Lines)
            .Where(i => i.CompanyId == currentUser.CompanyId);

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<InvoiceStatus>(status, true, out var parsedStatus))
            query = query.Where(i => i.Status == parsedStatus);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(i =>
                i.InvoiceNumber.ToLower().Contains(term) ||
                i.VendorName.ToLower().Contains(term) ||
                i.VendorTaxId.ToLower().Contains(term));
        }

        var items = await query.OrderByDescending(i => i.CreatedAtUtc).ToListAsync(ct);
        return items.Select(ToDto).ToList();
    }

    public async Task<InvoiceDto> GetInvoiceByIdAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await db.Invoices
            .AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(Invoice), invoiceId);

        return ToDto(invoice);
    }

    private static InvoiceDto ToDto(Invoice inv) =>
        new(
            inv.Id,
            inv.InvoiceNumber,
            inv.VendorName,
            inv.VendorTaxId,
            inv.VendorIban,
            inv.Currency,
            inv.IssueDateUtc,
            inv.DueDateUtc,
            inv.Notes,
            inv.NetAmount,
            inv.TaxAmount,
            inv.TotalAmount,
            inv.Status.ToString(),
            inv.IsOverdue(DateTime.UtcNow),
            inv.CreatedByUserId,
            inv.ApprovalWorkflowId,
            inv.PaymentOrderId,
            inv.AccrualJournalEntryId,
            inv.RejectionReason,
            inv.ReversalReason,
            inv.CreatedAtUtc,
            inv.SubmittedAtUtc,
            inv.ApprovedAtUtc,
            inv.PaidAtUtc,
            inv.ReversedAtUtc,
            inv.Version,
            inv.Lines.Select(l => new InvoiceLineDto(
                l.Id,
                l.Description,
                l.Quantity,
                l.UnitPrice,
                l.TaxRatePercent,
                l.NetAmount,
                l.TaxAmount,
                l.LineTotal,
                l.ExpenseAccountCode)).ToList());
}
