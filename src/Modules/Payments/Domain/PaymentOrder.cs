using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Payments.Domain;

public enum PaymentStatus
{
    Draft = 0,
    Authorized = 1,
    Processing = 2,
    Executed = 3,
    Failed = 4,
    Reversed = 5
}

public enum PaymentMethod
{
    WireTransfer = 0,
    Eft = 1,
    Fast = 2,
    Swift = 3
}

public sealed class PaymentOrder : AggregateRoot
{
    public Guid CompanyId { get; private set; }
    public string PaymentReference { get; private set; } = string.Empty;
    public string IdempotencyKey { get; private set; } = string.Empty;
    public Guid InvoiceId { get; private set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    public string BeneficiaryName { get; private set; } = string.Empty;
    public string BeneficiaryIban { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public PaymentMethod Method { get; private set; } = PaymentMethod.Eft;
    public PaymentStatus Status { get; private set; } = PaymentStatus.Authorized;
    public DateTime ScheduledDateUtc { get; private set; }
    public DateTime? ExecutedAtUtc { get; private set; }
    public DateTime? ReversedAtUtc { get; private set; }
    public Guid? LedgerJournalEntryId { get; private set; }
    public Guid? ReversalJournalEntryId { get; private set; }
    public bool IsReconciled { get; private set; }
    public Guid? ReconciliationMatchId { get; private set; }
    public string? ReversalReason { get; private set; }
    public Guid CreatedByUserId { get; private set; }

    private PaymentOrder() { }

    public static PaymentOrder Create(
        Guid companyId,
        string paymentReference,
        string idempotencyKey,
        Guid invoiceId,
        string invoiceNumber,
        string beneficiaryName,
        string beneficiaryIban,
        decimal amount,
        string currency,
        PaymentMethod method,
        DateTime scheduledDateUtc,
        Guid createdByUserId)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ValidationException("Idempotency-Key is mandatory for all payment instructions.");
        if (!IbanValidator.IsValid(beneficiaryIban, out var ibanErr))
            throw new ValidationException($"Beneficiary IBAN is invalid: {ibanErr}");

        var money = Money.Of(amount, currency);
        if (!money.IsPositive)
            throw new DomainException("Payment amount must be strictly greater than zero.");

        return new PaymentOrder
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            PaymentReference = paymentReference.Trim().ToUpperInvariant(),
            IdempotencyKey = idempotencyKey.Trim(),
            InvoiceId = invoiceId,
            InvoiceNumber = invoiceNumber.Trim().ToUpperInvariant(),
            BeneficiaryName = beneficiaryName.Trim(),
            BeneficiaryIban = IbanValidator.Normalize(beneficiaryIban),
            Amount = money.Amount,
            Currency = money.Currency,
            Method = method,
            Status = PaymentStatus.Authorized,
            ScheduledDateUtc = DateTime.SpecifyKind(scheduledDateUtc, DateTimeKind.Utc),
            CreatedByUserId = createdByUserId
        };
    }

    public void MarkExecuted(Guid journalEntryId, DateTime executedAtUtc)
    {
        if (Status is not (PaymentStatus.Authorized or PaymentStatus.Draft or PaymentStatus.Processing))
            throw new DomainException($"Cannot execute payment in status {Status}.");

        Status = PaymentStatus.Executed;
        LedgerJournalEntryId = journalEntryId;
        ExecutedAtUtc = DateTime.SpecifyKind(executedAtUtc, DateTimeKind.Utc);
        IncrementVersion();
    }

    public void MarkReconciled(Guid reconciliationMatchId)
    {
        if (Status != PaymentStatus.Executed)
            throw new DomainException("Only Executed payments can be marked reconciled.");
        if (IsReconciled)
            throw new ConflictException($"Payment '{PaymentReference}' is already reconciled.", "ALREADY_RECONCILED");

        IsReconciled = true;
        ReconciliationMatchId = reconciliationMatchId;
        IncrementVersion();
    }

    /// <summary>
    /// Immutable reversal — payment orders are never deleted or overwritten.
    /// </summary>
    public void MarkReversed(Guid reversalJournalEntryId, string reason)
    {
        if (Status != PaymentStatus.Executed)
            throw new DomainException($"Only Executed payments can be reversed. Current status: {Status}.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A reversal reason is required.");

        Status = PaymentStatus.Reversed;
        ReversalJournalEntryId = reversalJournalEntryId;
        ReversalReason = reason.Trim();
        ReversedAtUtc = DateTime.UtcNow;
        IncrementVersion();
    }
}
