using LedgerFlow.Modules.Payments.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Idempotency;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Payments.Application;

public interface IPaymentsDbContext
{
    DbSet<PaymentOrder> PaymentOrders { get; }
}

public sealed record CreatePaymentOrderRequest(
    Guid InvoiceId,
    string Method,
    DateTime? ScheduledDateUtc = null,
    bool ExecuteImmediately = false);

public sealed record ExecutePaymentRequest(long? ExpectedVersion = null);
public sealed record ReversePaymentRequest(string Reason, long? ExpectedVersion = null);

public sealed record PaymentOrderDto(
    Guid Id,
    string PaymentReference,
    string IdempotencyKey,
    Guid InvoiceId,
    string InvoiceNumber,
    string BeneficiaryName,
    string BeneficiaryIban,
    decimal Amount,
    string Currency,
    string Method,
    string Status,
    DateTime ScheduledDateUtc,
    DateTime? ExecutedAtUtc,
    DateTime? ReversedAtUtc,
    Guid? LedgerJournalEntryId,
    Guid? ReversalJournalEntryId,
    bool IsReconciled,
    Guid? ReconciliationMatchId,
    string? ReversalReason,
    DateTime CreatedAtUtc,
    long Version);

public sealed class PaymentService(
    IPaymentsDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IInvoiceGateway invoiceGateway,
    ILedgerService ledgerService,
    IIdempotencyService idempotencyService,
    IOutboxWriter outbox,
    IAuditWriter auditWriter) : IPaymentGateway
{
    public async Task<IdempotencyExecutionResult<PaymentOrderDto>> CreatePaymentOrderAsync(
        CreatePaymentOrderRequest request,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ValidationException("Header 'Idempotency-Key' is required when creating payment instructions.");

        return await idempotencyService.ExecuteAsync(
            idempotencyKey,
            "POST:/api/payments",
            request,
            async token =>
            {
                var invoice = await invoiceGateway.GetInvoiceSummaryAsync(request.InvoiceId, token)
                    ?? throw new NotFoundException("Invoice", request.InvoiceId);

                if (invoice.CompanyId != currentUser.CompanyId)
                    throw new ForbiddenException("Invoice does not belong to the active company.");

                if (!string.Equals(invoice.Status, "Approved", StringComparison.OrdinalIgnoreCase))
                    throw new DomainException(
                        $"Payment instruction can only be created for Approved invoices. Current invoice status: {invoice.Status}.",
                        "INVOICE_NOT_APPROVED");

                var existingActive = await db.PaymentOrders.AnyAsync(
                    p => p.InvoiceId == invoice.Id && p.Status != PaymentStatus.Failed && p.Status != PaymentStatus.Reversed,
                    token);
                if (existingActive)
                    throw new ConflictException(
                        $"An active payment order already exists for invoice '{invoice.InvoiceNumber}'.",
                        "DUPLICATE_PAYMENT_FOR_INVOICE");

                var method = Enum.TryParse<PaymentMethod>(request.Method, true, out var parsedMethod)
                    ? parsedMethod
                    : PaymentMethod.Eft;

                var count = await db.PaymentOrders.CountAsync(p => p.CompanyId == currentUser.CompanyId, token);
                var reference = $"PAY-{DateTime.UtcNow:yyyyMMdd}-{count + 1:D5}";

                var payment = PaymentOrder.Create(
                    currentUser.CompanyId,
                    reference,
                    idempotencyKey,
                    invoice.Id,
                    invoice.InvoiceNumber,
                    invoice.VendorName,
                    invoice.VendorIban,
                    invoice.TotalAmount,
                    invoice.Currency,
                    method,
                    request.ScheduledDateUtc ?? DateTime.UtcNow,
                    currentUser.UserId);

                await unitOfWork.ExecuteInTransactionAsync(async innerCt =>
                {
                    db.PaymentOrders.Add(payment);
                    await invoiceGateway.MarkScheduledForPaymentAsync(invoice.Id, payment.Id, innerCt);

                    outbox.Enqueue("payment.order_created", new
                    {
                        payment.Id,
                        payment.PaymentReference,
                        payment.InvoiceId,
                        payment.InvoiceNumber,
                        payment.Amount,
                        payment.Currency
                    }, currentUser.CorrelationId);

                    await unitOfWork.SaveChangesAsync(innerCt);

                    if (request.ExecuteImmediately)
                    {
                        await ExecuteCoreAsync(payment, innerCt);
                    }
                }, ct: token);

                await auditWriter.RecordAsync(
                    "Payments",
                    request.ExecuteImmediately ? "PaymentCreatedAndExecuted" : "PaymentOrderCreated",
                    nameof(PaymentOrder),
                    payment.Id.ToString(),
                    null,
                    new { payment.PaymentReference, payment.InvoiceNumber, payment.Amount, payment.Currency, Status = payment.Status.ToString(), payment.IdempotencyKey },
                    ct: token);

                return ToDto(payment);
            },
            successStatusCode: 201,
            ct: ct);
    }

    public async Task<PaymentOrderDto> ExecutePaymentAsync(Guid paymentId, ExecutePaymentRequest? request = null, CancellationToken ct = default)
    {
        var payment = await db.PaymentOrders
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(PaymentOrder), paymentId);

        if (request?.ExpectedVersion.HasValue == true && payment.Version != request.ExpectedVersion.Value)
            throw new ConflictException(
                $"Optimistic concurrency conflict on PaymentOrder '{payment.PaymentReference}'.",
                "CONCURRENCY_CONFLICT");

        var before = new { Status = payment.Status.ToString(), payment.Version };

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            await ExecuteCoreAsync(payment, token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Payments",
            "PaymentExecuted",
            nameof(PaymentOrder),
            payment.Id.ToString(),
            before,
            new { Status = payment.Status.ToString(), payment.LedgerJournalEntryId, payment.ExecutedAtUtc, payment.Version },
            ct: ct);

        return ToDto(payment);
    }

    public async Task<PaymentOrderDto> ReversePaymentAsync(Guid paymentId, ReversePaymentRequest request, CancellationToken ct = default)
    {
        var payment = await db.PaymentOrders
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(PaymentOrder), paymentId);

        if (request.ExpectedVersion.HasValue && payment.Version != request.ExpectedVersion.Value)
            throw new ConflictException(
                $"Optimistic concurrency conflict on PaymentOrder '{payment.PaymentReference}'.",
                "CONCURRENCY_CONFLICT");

        if (!payment.LedgerJournalEntryId.HasValue)
            throw new DomainException("Cannot reverse a payment that has no posted settlement journal entry.");

        var before = new { Status = payment.Status.ToString(), payment.LedgerJournalEntryId, payment.Version };

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            // Reverse the settlement double-entry in Ledger: DR Cash & Bank / CR Accounts Payable
            var reversal = await ledgerService.ReverseJournalEntryAsync(
                payment.LedgerJournalEntryId.Value,
                $"Payment {payment.PaymentReference} reversal: {request.Reason}",
                token);

            payment.MarkReversed(reversal.JournalEntryId, request.Reason);
            await invoiceGateway.MarkReversedAsync(payment.InvoiceId, $"Payment {payment.PaymentReference} reversed: {request.Reason}", token);

            outbox.Enqueue("payment.reversed", new
            {
                payment.Id,
                payment.PaymentReference,
                payment.InvoiceId,
                ReversalJournalEntryId = reversal.JournalEntryId,
                request.Reason
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Payments",
            "PaymentReversed",
            nameof(PaymentOrder),
            payment.Id.ToString(),
            before,
            new { Status = payment.Status.ToString(), payment.ReversalJournalEntryId, payment.ReversalReason, payment.Version },
            ct: ct);

        return ToDto(payment);
    }

    public async Task<IReadOnlyList<PaymentOrderDto>> GetPaymentsAsync(string? status = null, CancellationToken ct = default)
    {
        var query = db.PaymentOrders
            .AsNoTracking()
            .Where(p => p.CompanyId == currentUser.CompanyId);

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<PaymentStatus>(status, true, out var parsed))
            query = query.Where(p => p.Status == parsed);

        var list = await query.OrderByDescending(p => p.CreatedAtUtc).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<PaymentOrderDto> GetPaymentByIdAsync(Guid paymentId, CancellationToken ct = default)
    {
        var payment = await db.PaymentOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(PaymentOrder), paymentId);

        return ToDto(payment);
    }

    private async Task ExecuteCoreAsync(PaymentOrder payment, CancellationToken ct)
    {
        var executedAt = DateTime.UtcNow;

        // Post settlement double-entry: DR 2000 Accounts Payable / CR 1020 Cash & Bank
        var journal = await ledgerService.PostJournalEntryAsync(new PostJournalEntryCommand(
            ReferenceNumber: payment.PaymentReference,
            SourceModule: "Payments",
            SourceEntityId: payment.Id,
            Description: $"Vendor payment settlement to {payment.BeneficiaryName} ({payment.InvoiceNumber})",
            Currency: payment.Currency,
            EntryDateUtc: executedAt,
            Lines:
            [
                new JournalLineInput(StandardAccountCodes.AccountsPayable, payment.Amount, 0m, $"Clear AP for {payment.InvoiceNumber}"),
                new JournalLineInput(StandardAccountCodes.CashAndBank, 0m, payment.Amount, $"Bank transfer {payment.PaymentReference} to {payment.BeneficiaryIban}")
            ]), ct);

        payment.MarkExecuted(journal.JournalEntryId, executedAt);
        await invoiceGateway.MarkPaidAsync(payment.InvoiceId, payment.Id, executedAt, ct);

        outbox.Enqueue("payment.executed", new
        {
            payment.Id,
            payment.PaymentReference,
            payment.InvoiceId,
            payment.InvoiceNumber,
            payment.Amount,
            payment.Currency,
            JournalEntryId = journal.JournalEntryId,
            ExecutedAtUtc = executedAt
        }, currentUser.CorrelationId);

        await unitOfWork.SaveChangesAsync(ct);
    }

    // --- IPaymentGateway implementations ---

    public async Task<IReadOnlyList<PaymentReconciliationCandidateDto>> GetExecutedPaymentsForReconciliationAsync(
        Guid companyId,
        CancellationToken ct = default)
    {
        return await db.PaymentOrders
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.Status == PaymentStatus.Executed)
            .Select(p => new PaymentReconciliationCandidateDto(
                p.Id,
                p.PaymentReference,
                p.InvoiceId,
                p.InvoiceNumber,
                p.BeneficiaryName,
                p.BeneficiaryIban,
                p.Amount,
                p.Currency,
                p.ExecutedAtUtc ?? p.CreatedAtUtc,
                p.Status.ToString(),
                p.IsReconciled))
            .ToListAsync(ct);
    }

    public async Task MarkPaymentReconciledAsync(Guid paymentOrderId, Guid reconciliationMatchId, CancellationToken ct = default)
    {
        var payment = await db.PaymentOrders.FirstOrDefaultAsync(p => p.Id == paymentOrderId, ct)
            ?? throw new NotFoundException(nameof(PaymentOrder), paymentOrderId);
        payment.MarkReconciled(reconciliationMatchId);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private static PaymentOrderDto ToDto(PaymentOrder p) =>
        new(
            p.Id,
            p.PaymentReference,
            p.IdempotencyKey,
            p.InvoiceId,
            p.InvoiceNumber,
            p.BeneficiaryName,
            p.BeneficiaryIban,
            p.Amount,
            p.Currency,
            p.Method.ToString(),
            p.Status.ToString(),
            p.ScheduledDateUtc,
            p.ExecutedAtUtc,
            p.ReversedAtUtc,
            p.LedgerJournalEntryId,
            p.ReversalJournalEntryId,
            p.IsReconciled,
            p.ReconciliationMatchId,
            p.ReversalReason,
            p.CreatedAtUtc,
            p.Version);
}
