using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Reconciliation.Domain;

public enum BankTransactionDirection
{
    Debit = 0,
    Credit = 1
}

public enum BankTransactionMatchStatus
{
    Unmatched = 0,
    AutoMatched = 1,
    ManualMatched = 2,
    Discrepancy = 3
}

public sealed class BankStatementImport : Entity
{
    public Guid CompanyId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string BankName { get; private set; } = string.Empty;
    public string AccountIban { get; private set; } = string.Empty;
    public int TotalTransactions { get; private set; }
    public int DuplicateSkippedCount { get; private set; }
    public int MatchedCount { get; private set; }
    public int DiscrepancyCount { get; private set; }
    public Guid ImportedByUserId { get; private set; }
    public DateTime ImportedAtUtc { get; private set; } = DateTime.UtcNow;

    private BankStatementImport() { }

    public static BankStatementImport Create(
        Guid companyId,
        string fileName,
        string bankName,
        string accountIban,
        int totalTransactions,
        int duplicateSkippedCount,
        Guid importedByUserId)
    {
        return new BankStatementImport
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            FileName = string.IsNullOrWhiteSpace(fileName) ? "statement.csv" : fileName.Trim(),
            BankName = string.IsNullOrWhiteSpace(bankName) ? "Corporate Bank" : bankName.Trim(),
            AccountIban = IbanValidator.Normalize(accountIban),
            TotalTransactions = totalTransactions,
            DuplicateSkippedCount = duplicateSkippedCount,
            ImportedByUserId = importedByUserId,
            ImportedAtUtc = DateTime.UtcNow
        };
    }

    public void UpdateMatchingStats(int matchedCount, int discrepancyCount)
    {
        MatchedCount = matchedCount;
        DiscrepancyCount = discrepancyCount;
        MarkUpdated();
    }
}

public sealed class BankTransaction : AggregateRoot
{
    public Guid CompanyId { get; private set; }
    public Guid StatementImportId { get; private set; }
    public string ExternalTransactionId { get; private set; } = string.Empty;
    public DateTime TransactionDateUtc { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public BankTransactionDirection Direction { get; private set; } = BankTransactionDirection.Debit;
    public string CounterpartyName { get; private set; } = string.Empty;
    public string CounterpartyIban { get; private set; } = string.Empty;
    public string ReferenceText { get; private set; } = string.Empty;
    public BankTransactionMatchStatus Status { get; private set; } = BankTransactionMatchStatus.Unmatched;
    public Guid? MatchedPaymentOrderId { get; private set; }
    public decimal? MatchConfidence { get; private set; }
    public string? MatchStrategy { get; private set; }
    public string? DiscrepancyType { get; private set; }
    public string? DiscrepancyDetails { get; private set; }
    public decimal VarianceAmount { get; private set; }

    private BankTransaction() { }

    public static BankTransaction Create(
        Guid companyId,
        Guid statementImportId,
        string externalTransactionId,
        DateTime transactionDateUtc,
        decimal amount,
        string currency,
        BankTransactionDirection direction,
        string counterpartyName,
        string counterpartyIban,
        string referenceText)
    {
        if (string.IsNullOrWhiteSpace(externalTransactionId))
            throw new DomainException("External bank transaction ID is required for deduplication.");

        var money = Money.Of(Math.Abs(amount), currency);
        if (!money.IsPositive)
            throw new DomainException("Bank transaction amount must be greater than zero.");

        return new BankTransaction
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            StatementImportId = statementImportId,
            ExternalTransactionId = externalTransactionId.Trim().ToUpperInvariant(),
            TransactionDateUtc = DateTime.SpecifyKind(transactionDateUtc, DateTimeKind.Utc),
            Amount = money.Amount,
            Currency = money.Currency,
            Direction = direction,
            CounterpartyName = counterpartyName.Trim(),
            CounterpartyIban = IbanValidator.Normalize(counterpartyIban),
            ReferenceText = referenceText.Trim(),
            Status = BankTransactionMatchStatus.Unmatched,
            VarianceAmount = 0m
        };
    }

    public void MarkAutoMatched(Guid paymentOrderId, decimal confidence, string strategy)
    {
        Status = BankTransactionMatchStatus.AutoMatched;
        MatchedPaymentOrderId = paymentOrderId;
        MatchConfidence = decimal.Round(confidence, 2, MidpointRounding.ToEven);
        MatchStrategy = strategy;
        DiscrepancyType = null;
        DiscrepancyDetails = null;
        VarianceAmount = 0m;
        IncrementVersion();
    }

    public void MarkManualMatched(Guid paymentOrderId, decimal varianceAmount, string notes)
    {
        Status = BankTransactionMatchStatus.ManualMatched;
        MatchedPaymentOrderId = paymentOrderId;
        MatchConfidence = 1.00m;
        MatchStrategy = "ManualMatch";
        VarianceAmount = decimal.Round(varianceAmount, Money.Scale, MidpointRounding.ToEven);
        DiscrepancyType = null;
        DiscrepancyDetails = string.IsNullOrWhiteSpace(notes) ? "Manually reconciled by finance operator." : notes.Trim();
        IncrementVersion();
    }

    public void FlagDiscrepancy(string discrepancyType, string details, decimal varianceAmount = 0m, Guid? suspectedPaymentId = null)
    {
        Status = BankTransactionMatchStatus.Discrepancy;
        DiscrepancyType = discrepancyType;
        DiscrepancyDetails = details;
        VarianceAmount = decimal.Round(varianceAmount, Money.Scale, MidpointRounding.ToEven);
        MatchedPaymentOrderId = suspectedPaymentId;
        IncrementVersion();
    }
}

public sealed class ReconciliationMatch : Entity
{
    public Guid CompanyId { get; private set; }
    public Guid BankTransactionId { get; private set; }
    public Guid PaymentOrderId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public string PaymentReference { get; private set; } = string.Empty;
    public decimal BankAmount { get; private set; }
    public decimal PaymentAmount { get; private set; }
    public decimal VarianceAmount { get; private set; }
    public decimal ConfidenceScore { get; private set; }
    public string MatchStrategy { get; private set; } = string.Empty;
    public string MatchedBy { get; private set; } = "System";
    public string? Notes { get; private set; }
    public DateTime MatchedAtUtc { get; private set; } = DateTime.UtcNow;

    private ReconciliationMatch() { }

    public static ReconciliationMatch Create(
        Guid companyId,
        Guid bankTransactionId,
        Guid paymentOrderId,
        Guid invoiceId,
        string paymentReference,
        decimal bankAmount,
        decimal paymentAmount,
        decimal confidenceScore,
        string matchStrategy,
        string matchedBy,
        string? notes = null)
    {
        return new ReconciliationMatch
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            BankTransactionId = bankTransactionId,
            PaymentOrderId = paymentOrderId,
            InvoiceId = invoiceId,
            PaymentReference = paymentReference,
            BankAmount = decimal.Round(bankAmount, Money.Scale, MidpointRounding.ToEven),
            PaymentAmount = decimal.Round(paymentAmount, Money.Scale, MidpointRounding.ToEven),
            VarianceAmount = decimal.Round(bankAmount - paymentAmount, Money.Scale, MidpointRounding.ToEven),
            ConfidenceScore = decimal.Round(confidenceScore, 2, MidpointRounding.ToEven),
            MatchStrategy = matchStrategy,
            MatchedBy = matchedBy,
            Notes = notes?.Trim(),
            MatchedAtUtc = DateTime.UtcNow
        };
    }
}

public sealed record MatchCandidateDecision(
    BankTransaction BankTransaction,
    PaymentReconciliationCandidateDto? MatchedPayment,
    decimal Confidence,
    string? Strategy,
    string? DiscrepancyType,
    string? DiscrepancyDetails,
    decimal VarianceAmount);

/// <summary>
/// Pure deterministic multi-pass bank reconciliation matching engine.
/// Evaluates outgoing bank debits against executed payment instructions in descending confidence order.
/// </summary>
public sealed class ReconciliationMatchingEngine
{
    public const int DateToleranceDays = 5;

    public IReadOnlyList<MatchCandidateDecision> Evaluate(
        IReadOnlyList<BankTransaction> unmatchedTransactions,
        IReadOnlyList<PaymentReconciliationCandidateDto> candidatePayments)
    {
        var results = new List<MatchCandidateDecision>();
        var availablePayments = candidatePayments
            .Where(p => !p.IsReconciled)
            .ToDictionary(p => p.PaymentOrderId);

        var remaining = unmatchedTransactions
            .Where(t => t.Direction == BankTransactionDirection.Debit)
            .OrderBy(t => t.TransactionDateUtc)
            .ToList();

        // Pass 1: Exact Payment Reference + Exact Amount + Same Currency (Confidence 1.00)
        for (var i = remaining.Count - 1; i >= 0; i--)
        {
            var tx = remaining[i];
            var refUpper = tx.ReferenceText.ToUpperInvariant();
            var match = availablePayments.Values.FirstOrDefault(p =>
                string.Equals(p.Currency, tx.Currency, StringComparison.OrdinalIgnoreCase) &&
                p.Amount == tx.Amount &&
                refUpper.Contains(p.PaymentReference, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                availablePayments.Remove(match.PaymentOrderId);
                remaining.RemoveAt(i);
                results.Add(new MatchCandidateDecision(tx, match, 1.00m, "ExactReferenceAndAmount", null, null, 0m));
            }
        }

        // Pass 2: Invoice Number in Reference + Exact Amount + Same Currency (Confidence 0.95)
        for (var i = remaining.Count - 1; i >= 0; i--)
        {
            var tx = remaining[i];
            var refUpper = tx.ReferenceText.ToUpperInvariant();
            var match = availablePayments.Values.FirstOrDefault(p =>
                string.Equals(p.Currency, tx.Currency, StringComparison.OrdinalIgnoreCase) &&
                p.Amount == tx.Amount &&
                refUpper.Contains(p.InvoiceNumber, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                availablePayments.Remove(match.PaymentOrderId);
                remaining.RemoveAt(i);
                results.Add(new MatchCandidateDecision(tx, match, 0.95m, "InvoiceNumberAndAmount", null, null, 0m));
            }
        }

        // Pass 3: Beneficiary IBAN + Exact Amount + Date Window (±5 days) (Confidence 0.90)
        for (var i = remaining.Count - 1; i >= 0; i--)
        {
            var tx = remaining[i];
            var txIban = IbanValidator.Normalize(tx.CounterpartyIban);
            var match = availablePayments.Values.FirstOrDefault(p =>
                string.Equals(p.Currency, tx.Currency, StringComparison.OrdinalIgnoreCase) &&
                p.Amount == tx.Amount &&
                !string.IsNullOrEmpty(txIban) &&
                string.Equals(IbanValidator.Normalize(p.BeneficiaryIban), txIban, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs((tx.TransactionDateUtc.Date - p.ExecutedAtUtc.Date).TotalDays) <= DateToleranceDays);

            if (match is not null)
            {
                availablePayments.Remove(match.PaymentOrderId);
                remaining.RemoveAt(i);
                results.Add(new MatchCandidateDecision(tx, match, 0.90m, "IbanAmountAndDateWindow", null, null, 0m));
            }
        }

        // Pass 4 & 5: Discrepancy Detection — Prioritize Reference/Invoice matches before IBAN-only fallback
        foreach (var tx in remaining)
        {
            var refUpper = tx.ReferenceText.ToUpperInvariant();
            var txIban = IbanValidator.Normalize(tx.CounterpartyIban);

            var amountMismatch = availablePayments.Values.FirstOrDefault(p =>
                string.Equals(p.Currency, tx.Currency, StringComparison.OrdinalIgnoreCase) &&
                (refUpper.Contains(p.PaymentReference, StringComparison.OrdinalIgnoreCase) ||
                 refUpper.Contains(p.InvoiceNumber, StringComparison.OrdinalIgnoreCase)))
                ?? availablePayments.Values.FirstOrDefault(p =>
                string.Equals(p.Currency, tx.Currency, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(txIban) &&
                string.Equals(IbanValidator.Normalize(p.BeneficiaryIban), txIban, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs((tx.TransactionDateUtc.Date - p.ExecutedAtUtc.Date).TotalDays) <= 3);

            if (amountMismatch is not null)
            {
                var variance = tx.Amount - amountMismatch.Amount;
                results.Add(new MatchCandidateDecision(
                    tx,
                    amountMismatch,
                    0.75m,
                    null,
                    "AmountMismatch",
                    $"Bank debited {tx.Amount:N2} {tx.Currency} vs Payment {amountMismatch.PaymentReference} ({amountMismatch.Amount:N2} {amountMismatch.Currency}). Variance: {variance:+0.00;-0.00;0.00} {tx.Currency}.",
                    variance));
                continue;
            }

            results.Add(new MatchCandidateDecision(
                tx,
                null,
                0m,
                null,
                "UnmatchedBankDebit",
                $"Bank debit '{tx.ExternalTransactionId}' ({tx.Amount:N2} {tx.Currency} to {tx.CounterpartyName}) has no matching payment instruction in LedgerFlow.",
                tx.Amount));
        }

        return results;
    }
}
