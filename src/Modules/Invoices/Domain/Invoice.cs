using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Invoices.Domain;

public enum InvoiceStatus
{
    Draft = 0,
    Submitted = 1,
    PendingApproval = 2,
    Approved = 3,
    Rejected = 4,
    ScheduledForPayment = 5,
    Paid = 6,
    Reversed = 7
}

public sealed class InvoiceLine : Entity
{
    public Guid InvoiceId { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TaxRatePercent { get; private set; }
    public decimal NetAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal LineTotal { get; private set; }
    public string ExpenseAccountCode { get; private set; } = "6100";

    private InvoiceLine() { }

    public static InvoiceLine Create(
        Guid invoiceId,
        string description,
        decimal quantity,
        decimal unitPrice,
        decimal taxRatePercent,
        string currency,
        string expenseAccountCode = "6100")
    {
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainException("Invoice line description is required.");
        if (quantity <= 0m)
            throw new DomainException("Invoice line quantity must be greater than zero.");
        if (unitPrice <= 0m)
            throw new DomainException("Invoice line unit price must be greater than zero.");
        if (taxRatePercent < 0m || taxRatePercent > 100m)
            throw new DomainException("Tax rate must be between 0% and 100%.");

        var net = Money.Of(unitPrice, currency).Multiply(quantity);
        var tax = net.Percentage(taxRatePercent);
        var total = net + tax;

        return new InvoiceLine
        {
            Id = Guid.NewGuid(),
            InvoiceId = invoiceId,
            Description = description.Trim(),
            Quantity = decimal.Round(quantity, 4, MidpointRounding.ToEven),
            UnitPrice = Money.Of(unitPrice, currency).Amount,
            TaxRatePercent = decimal.Round(taxRatePercent, 2, MidpointRounding.ToEven),
            NetAmount = net.Amount,
            TaxAmount = tax.Amount,
            LineTotal = total.Amount,
            ExpenseAccountCode = string.IsNullOrWhiteSpace(expenseAccountCode) ? "6100" : expenseAccountCode.Trim()
        };
    }
}

public sealed class Invoice : AggregateRoot
{
    private readonly List<InvoiceLine> _lines = [];

    public Guid CompanyId { get; private set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    public string VendorName { get; private set; } = string.Empty;
    public string VendorTaxId { get; private set; } = string.Empty;
    public string VendorIban { get; private set; } = string.Empty;
    public string Currency { get; private set; } = "TRY";
    public DateTime IssueDateUtc { get; private set; }
    public DateTime DueDateUtc { get; private set; }
    public string? Notes { get; private set; }

    public decimal NetAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal TotalAmount { get; private set; }

    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Draft;
    public Guid CreatedByUserId { get; private set; }
    public Guid? ApprovalWorkflowId { get; private set; }
    public Guid? PaymentOrderId { get; private set; }
    public Guid? AccrualJournalEntryId { get; private set; }
    public string? RejectionReason { get; private set; }
    public string? ReversalReason { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public DateTime? PaidAtUtc { get; private set; }
    public DateTime? ReversedAtUtc { get; private set; }

    public IReadOnlyCollection<InvoiceLine> Lines => _lines.AsReadOnly();

    private Invoice() { }

    public static Invoice Create(
        Guid companyId,
        string invoiceNumber,
        string vendorName,
        string vendorTaxId,
        string vendorIban,
        string currency,
        DateTime issueDateUtc,
        DateTime dueDateUtc,
        string? notes,
        Guid createdByUserId,
        IEnumerable<(string Description, decimal Quantity, decimal UnitPrice, decimal TaxRatePercent, string ExpenseAccountCode)> lineInputs)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
            throw new DomainException("Invoice number is required.");
        if (string.IsNullOrWhiteSpace(vendorName))
            throw new DomainException("Vendor name is required.");
        if (string.IsNullOrWhiteSpace(vendorTaxId))
            throw new DomainException("Vendor tax ID is required.");
        if (!IbanValidator.IsValid(vendorIban, out var ibanError))
            throw new ValidationException($"Invalid vendor IBAN: {ibanError}");

        var normalizedCurrency = Money.Zero(currency).Currency;

        if (dueDateUtc.Date < issueDateUtc.Date)
            throw new DomainException("Due date cannot be earlier than the invoice issue date.");

        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            InvoiceNumber = invoiceNumber.Trim().ToUpperInvariant(),
            VendorName = vendorName.Trim(),
            VendorTaxId = vendorTaxId.Trim(),
            VendorIban = IbanValidator.Normalize(vendorIban),
            Currency = normalizedCurrency,
            IssueDateUtc = DateTime.SpecifyKind(issueDateUtc, DateTimeKind.Utc),
            DueDateUtc = DateTime.SpecifyKind(dueDateUtc, DateTimeKind.Utc),
            Notes = notes?.Trim(),
            CreatedByUserId = createdByUserId,
            Status = InvoiceStatus.Draft
        };

        var lines = lineInputs.ToList();
        if (lines.Count == 0)
            throw new DomainException("An invoice must contain at least one line item.");

        var netSum = Money.Zero(normalizedCurrency);
        var taxSum = Money.Zero(normalizedCurrency);
        var totalSum = Money.Zero(normalizedCurrency);

        foreach (var item in lines)
        {
            var line = InvoiceLine.Create(
                invoice.Id,
                item.Description,
                item.Quantity,
                item.UnitPrice,
                item.TaxRatePercent,
                normalizedCurrency,
                item.ExpenseAccountCode);

            invoice._lines.Add(line);
            netSum += Money.Of(line.NetAmount, normalizedCurrency);
            taxSum += Money.Of(line.TaxAmount, normalizedCurrency);
            totalSum += Money.Of(line.LineTotal, normalizedCurrency);
        }

        if (!totalSum.IsPositive)
            throw new DomainException("Invoice total amount must be strictly positive.");

        invoice.NetAmount = netSum.Amount;
        invoice.TaxAmount = taxSum.Amount;
        invoice.TotalAmount = totalSum.Amount;

        return invoice;
    }

    public void Submit()
    {
        if (Status != InvoiceStatus.Draft)
            throw new DomainException($"Only Draft invoices can be submitted. Current status: {Status}.");

        Status = InvoiceStatus.Submitted;
        SubmittedAtUtc = DateTime.UtcNow;
        IncrementVersion();
    }

    public void MarkPendingApproval(Guid workflowId)
    {
        if (Status is not (InvoiceStatus.Submitted or InvoiceStatus.Draft))
            throw new DomainException($"Cannot attach approval workflow while invoice is in status {Status}.");

        ApprovalWorkflowId = workflowId;
        Status = InvoiceStatus.PendingApproval;
        SubmittedAtUtc ??= DateTime.UtcNow;
        IncrementVersion();
    }

    public void MarkApproved(Guid? accrualJournalEntryId = null)
    {
        if (Status != InvoiceStatus.PendingApproval)
            throw new DomainException($"Only PendingApproval invoices can be approved. Current status: {Status}.");

        Status = InvoiceStatus.Approved;
        ApprovedAtUtc = DateTime.UtcNow;
        if (accrualJournalEntryId.HasValue)
            AccrualJournalEntryId = accrualJournalEntryId;
        IncrementVersion();
    }

    public void AttachAccrualJournalEntry(Guid journalEntryId)
    {
        AccrualJournalEntryId = journalEntryId;
        IncrementVersion();
    }

    public void MarkRejected(string reason)
    {
        if (Status != InvoiceStatus.PendingApproval)
            throw new DomainException($"Only PendingApproval invoices can be rejected. Current status: {Status}.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A rejection reason is required.");

        Status = InvoiceStatus.Rejected;
        RejectionReason = reason.Trim();
        IncrementVersion();
    }

    public void MarkScheduledForPayment(Guid paymentOrderId)
    {
        if (Status != InvoiceStatus.Approved)
            throw new DomainException($"Only Approved invoices can be scheduled for payment. Current status: {Status}.");

        PaymentOrderId = paymentOrderId;
        Status = InvoiceStatus.ScheduledForPayment;
        IncrementVersion();
    }

    public void MarkPaid(Guid paymentOrderId, DateTime paidAtUtc)
    {
        if (Status is not (InvoiceStatus.Approved or InvoiceStatus.ScheduledForPayment))
            throw new DomainException($"Cannot mark invoice Paid from status {Status}.");

        PaymentOrderId = paymentOrderId;
        Status = InvoiceStatus.Paid;
        PaidAtUtc = DateTime.SpecifyKind(paidAtUtc, DateTimeKind.Utc);
        IncrementVersion();
    }

    /// <summary>
    /// Immutable reversal — financial records are never deleted or overwritten.
    /// </summary>
    public void MarkReversed(string reason)
    {
        if (Status is InvoiceStatus.Draft or InvoiceStatus.Rejected or InvoiceStatus.Reversed)
            throw new DomainException($"Cannot reverse invoice in status {Status}.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A reversal reason is required for audit traceability.");

        Status = InvoiceStatus.Reversed;
        ReversalReason = reason.Trim();
        ReversedAtUtc = DateTime.UtcNow;
        IncrementVersion();
    }

    public bool IsOverdue(DateTime utcNow) =>
        Status is InvoiceStatus.Approved or InvoiceStatus.ScheduledForPayment or InvoiceStatus.PendingApproval
        && DueDateUtc < utcNow;
}
