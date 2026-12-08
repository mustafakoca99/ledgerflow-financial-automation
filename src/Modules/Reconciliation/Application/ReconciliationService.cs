using System.Globalization;
using LedgerFlow.Modules.Reconciliation.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Reconciliation.Application;

public interface IReconciliationDbContext
{
    DbSet<BankStatementImport> BankStatementImports { get; }
    DbSet<BankTransaction> BankTransactions { get; }
    DbSet<ReconciliationMatch> ReconciliationMatches { get; }
}

public sealed record BankTransactionImportItem(
    string ExternalTransactionId,
    DateTime TransactionDateUtc,
    decimal Amount,
    string Currency,
    string Direction,
    string CounterpartyName,
    string CounterpartyIban,
    string ReferenceText);

public sealed record ImportBankStatementRequest(
    string FileName,
    string BankName,
    string AccountIban,
    IReadOnlyList<BankTransactionImportItem> Transactions,
    bool RunMatchingImmediately = true);

public sealed record ImportCsvStatementRequest(
    string FileName,
    string BankName,
    string AccountIban,
    string CsvContent,
    bool RunMatchingImmediately = true);

public sealed record ManualReconcileRequest(
    Guid BankTransactionId,
    Guid PaymentOrderId,
    string? Notes,
    bool PostVarianceAsBankFee = true);

public sealed record BankTransactionDto(
    Guid Id,
    string ExternalTransactionId,
    DateTime TransactionDateUtc,
    decimal Amount,
    string Currency,
    string Direction,
    string CounterpartyName,
    string CounterpartyIban,
    string ReferenceText,
    string Status,
    Guid? MatchedPaymentOrderId,
    decimal? MatchConfidence,
    string? MatchStrategy,
    string? DiscrepancyType,
    string? DiscrepancyDetails,
    decimal VarianceAmount);

public sealed record ReconciliationMatchDto(
    Guid Id,
    Guid BankTransactionId,
    Guid PaymentOrderId,
    Guid InvoiceId,
    string PaymentReference,
    decimal BankAmount,
    decimal PaymentAmount,
    decimal VarianceAmount,
    decimal ConfidenceScore,
    string MatchStrategy,
    string MatchedBy,
    string? Notes,
    DateTime MatchedAtUtc);

public sealed record UnmatchedPaymentDiscrepancyDto(
    Guid PaymentOrderId,
    string PaymentReference,
    string InvoiceNumber,
    string BeneficiaryName,
    decimal Amount,
    string Currency,
    DateTime ExecutedAtUtc,
    int DaysSinceExecution);

public sealed record ReconciliationSummaryDto(
    DateTime GeneratedAtUtc,
    int TotalBankTransactions,
    int AutoMatchedCount,
    int ManualMatchedCount,
    int DiscrepancyCount,
    int UnmatchedPaymentsCount,
    decimal MatchRatePercent,
    decimal TotalMatchedAmount,
    decimal TotalDiscrepancyVariance,
    IReadOnlyList<BankTransactionDto> BankTransactions,
    IReadOnlyList<ReconciliationMatchDto> Matches,
    IReadOnlyList<UnmatchedPaymentDiscrepancyDto> UnmatchedPayments);

public sealed record ImportResultDto(
    Guid StatementImportId,
    int ImportedCount,
    int DuplicateSkippedCount,
    int AutoMatchedCount,
    int DiscrepancyCount);

public sealed class ReconciliationService(
    IReconciliationDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IPaymentGateway paymentGateway,
    ILedgerService ledgerService,
    IOutboxWriter outbox,
    IAuditWriter auditWriter)
{
    private readonly ReconciliationMatchingEngine _engine = new();

    public async Task<ImportResultDto> ImportStatementAsync(ImportBankStatementRequest request, CancellationToken ct = default)
    {
        if (request.Transactions.Count == 0)
            throw new ValidationException("Bank statement must contain at least one transaction.");

        var externalIds = request.Transactions
            .Select(t => t.ExternalTransactionId.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();

        var existingIds = await db.BankTransactions
            .AsNoTracking()
            .Where(t => t.CompanyId == currentUser.CompanyId && externalIds.Contains(t.ExternalTransactionId))
            .Select(t => t.ExternalTransactionId)
            .ToHashSetAsync(StringComparer.OrdinalIgnoreCase, ct);

        var newItems = request.Transactions
            .Where(t => !existingIds.Contains(t.ExternalTransactionId.Trim().ToUpperInvariant()))
            .GroupBy(t => t.ExternalTransactionId.Trim().ToUpperInvariant())
            .Select(g => g.First())
            .ToList();

        var skippedCount = request.Transactions.Count - newItems.Count;

        var importRecord = BankStatementImport.Create(
            currentUser.CompanyId,
            request.FileName,
            request.BankName,
            request.AccountIban,
            newItems.Count,
            skippedCount,
            currentUser.UserId);

        var transactions = new List<BankTransaction>();
        foreach (var item in newItems)
        {
            var dir = Enum.TryParse<BankTransactionDirection>(item.Direction, true, out var parsedDir)
                ? parsedDir
                : BankTransactionDirection.Debit;

            transactions.Add(BankTransaction.Create(
                currentUser.CompanyId,
                importRecord.Id,
                item.ExternalTransactionId,
                item.TransactionDateUtc,
                item.Amount,
                item.Currency,
                dir,
                item.CounterpartyName,
                item.CounterpartyIban,
                item.ReferenceText));
        }

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            db.BankStatementImports.Add(importRecord);
            db.BankTransactions.AddRange(transactions);

            outbox.Enqueue("reconciliation.statement_imported", new
            {
                importRecord.Id,
                importRecord.FileName,
                ImportedCount = transactions.Count,
                DuplicateSkippedCount = skippedCount
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Reconciliation",
            "BankStatementImported",
            nameof(BankStatementImport),
            importRecord.Id.ToString(),
            null,
            new { importRecord.FileName, importRecord.BankName, ImportedCount = transactions.Count, DuplicateSkippedCount = skippedCount },
            ct: ct);

        int matched = 0, discrepancies = 0;
        if (request.RunMatchingImmediately)
        {
            (matched, discrepancies) = await RunMatchingEngineInternalAsync(currentUser.CompanyId, importRecord, ct);
        }

        return new ImportResultDto(importRecord.Id, transactions.Count, skippedCount, matched, discrepancies);
    }

    public async Task<ImportResultDto> ImportCsvStatementAsync(ImportCsvStatementRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.CsvContent))
            throw new ValidationException("CSV content cannot be empty.");

        var lines = request.CsvContent
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length < 2)
            throw new ValidationException("CSV must include a header row and at least one transaction row.");

        // Expected CSV columns: ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference
        var items = new List<BankTransactionImportItem>();
        for (var i = 1; i < lines.Length; i++)
        {
            var cols = lines[i].Split(',').Select(c => c.Trim().Trim('"')).ToArray();
            if (cols.Length < 8)
                throw new ValidationException($"CSV line {i + 1} has {cols.Length} columns; expected 8 (ExternalId,Date,Amount,Currency,Direction,CounterpartyName,CounterpartyIban,Reference).");

            if (!DateTime.TryParse(cols[1], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var txDate))
                throw new ValidationException($"Invalid date '{cols[1]}' on CSV line {i + 1}.");

            if (!decimal.TryParse(cols[2], NumberStyles.Any, CultureInfo.InvariantCulture, out var amount))
                throw new ValidationException($"Invalid decimal amount '{cols[2]}' on CSV line {i + 1}.");

            items.Add(new BankTransactionImportItem(
                cols[0], txDate, amount, cols[3], cols[4], cols[5], cols[6], cols[7]));
        }

        return await ImportStatementAsync(new ImportBankStatementRequest(
            request.FileName,
            request.BankName,
            request.AccountIban,
            items,
            request.RunMatchingImmediately), ct);
    }

    public async Task<ReconciliationSummaryDto> RunMatchingEngineAsync(CancellationToken ct = default)
    {
        await RunMatchingEngineInternalAsync(currentUser.CompanyId, null, ct);
        return await GetSummaryAsync(ct);
    }

    public async Task<(int MatchedCount, int DiscrepancyCount)> RunMatchingForCompanyAsync(Guid companyId, CancellationToken ct = default) =>
        await RunMatchingEngineInternalAsync(companyId, null, ct);

    private async Task<(int MatchedCount, int DiscrepancyCount)> RunMatchingEngineInternalAsync(
        Guid companyId,
        BankStatementImport? statementImport,
        CancellationToken ct)
    {
        var pendingTx = await db.BankTransactions
            .Where(t => t.CompanyId == companyId &&
                        (t.Status == BankTransactionMatchStatus.Unmatched || t.Status == BankTransactionMatchStatus.Discrepancy))
            .ToListAsync(ct);

        var candidates = await paymentGateway.GetExecutedPaymentsForReconciliationAsync(companyId, ct);
        var decisions = _engine.Evaluate(pendingTx, candidates);

        var matchedCount = 0;
        var discrepancyCount = 0;

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            foreach (var decision in decisions)
            {
                if (decision.DiscrepancyType is null && decision.MatchedPayment is not null)
                {
                    var match = ReconciliationMatch.Create(
                        companyId,
                        decision.BankTransaction.Id,
                        decision.MatchedPayment.PaymentOrderId,
                        decision.MatchedPayment.InvoiceId,
                        decision.MatchedPayment.PaymentReference,
                        decision.BankTransaction.Amount,
                        decision.MatchedPayment.Amount,
                        decision.Confidence,
                        decision.Strategy!,
                        "AutoMatchingEngine");

                    db.ReconciliationMatches.Add(match);
                    decision.BankTransaction.MarkAutoMatched(
                        decision.MatchedPayment.PaymentOrderId,
                        decision.Confidence,
                        decision.Strategy!);

                    await paymentGateway.MarkPaymentReconciledAsync(decision.MatchedPayment.PaymentOrderId, match.Id, token);
                    matchedCount++;
                }
                else if (decision.DiscrepancyType is not null)
                {
                    decision.BankTransaction.FlagDiscrepancy(
                        decision.DiscrepancyType,
                        decision.DiscrepancyDetails!,
                        decision.VarianceAmount,
                        decision.MatchedPayment?.PaymentOrderId);
                    discrepancyCount++;
                }
            }

            statementImport?.UpdateMatchingStats(matchedCount, discrepancyCount);

            outbox.Enqueue("reconciliation.matching_completed", new
            {
                CompanyId = companyId,
                MatchedCount = matchedCount,
                DiscrepancyCount = discrepancyCount
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Reconciliation",
            "ReconciliationMatchingExecuted",
            nameof(ReconciliationMatch),
            companyId.ToString(),
            null,
            new { MatchedCount = matchedCount, DiscrepancyCount = discrepancyCount },
            ct: ct);

        return (matchedCount, discrepancyCount);
    }

    public async Task<ReconciliationMatchDto> ManualMatchAsync(ManualReconcileRequest request, CancellationToken ct = default)
    {
        var tx = await db.BankTransactions
            .FirstOrDefaultAsync(t => t.Id == request.BankTransactionId && t.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(BankTransaction), request.BankTransactionId);

        if (tx.Status is BankTransactionMatchStatus.AutoMatched or BankTransactionMatchStatus.ManualMatched)
            throw new ConflictException("Bank transaction is already reconciled.", "ALREADY_RECONCILED");

        var candidates = await paymentGateway.GetExecutedPaymentsForReconciliationAsync(currentUser.CompanyId, ct);
        var payment = candidates.FirstOrDefault(p => p.PaymentOrderId == request.PaymentOrderId)
            ?? throw new NotFoundException("PaymentOrder", request.PaymentOrderId);

        if (payment.IsReconciled)
            throw new ConflictException($"Payment '{payment.PaymentReference}' is already reconciled.", "ALREADY_RECONCILED");

        var variance = decimal.Round(tx.Amount - payment.Amount, Money.Scale, MidpointRounding.ToEven);

        var match = ReconciliationMatch.Create(
            currentUser.CompanyId,
            tx.Id,
            payment.PaymentOrderId,
            payment.InvoiceId,
            payment.PaymentReference,
            tx.Amount,
            payment.Amount,
            1.00m,
            "ManualMatch",
            currentUser.Email,
            request.Notes);

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            db.ReconciliationMatches.Add(match);
            tx.MarkManualMatched(payment.PaymentOrderId, variance, request.Notes ?? "Manual reconciliation");
            await paymentGateway.MarkPaymentReconciledAsync(payment.PaymentOrderId, match.Id, token);

            // If bank debited extra (e.g., wire fee) and operator chose to book variance, post compensating Bank Fee ledger entry
            if (variance > 0m && request.PostVarianceAsBankFee)
            {
                await ledgerService.PostJournalEntryAsync(new PostJournalEntryCommand(
                    ReferenceNumber: $"FEE-{payment.PaymentReference}",
                    SourceModule: "Reconciliation",
                    SourceEntityId: match.Id,
                    Description: $"Bank wire fee variance on {payment.PaymentReference} ({tx.ExternalTransactionId})",
                    Currency: tx.Currency,
                    EntryDateUtc: tx.TransactionDateUtc,
                    Lines:
                    [
                        new JournalLineInput(StandardAccountCodes.BankFeeExpense, variance, 0m, "Bank wire fee / reconciliation variance"),
                        new JournalLineInput(StandardAccountCodes.CashAndBank, 0m, variance, $"Bank debit variance {tx.ExternalTransactionId}")
                    ]), token);
            }

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Reconciliation",
            "ManualReconciliationCompleted",
            nameof(ReconciliationMatch),
            match.Id.ToString(),
            null,
            new { tx.ExternalTransactionId, payment.PaymentReference, Variance = variance, request.Notes },
            ct: ct);

        return ToMatchDto(match);
    }

    public async Task<ReconciliationSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var transactions = await db.BankTransactions
            .AsNoTracking()
            .Where(t => t.CompanyId == currentUser.CompanyId)
            .OrderByDescending(t => t.TransactionDateUtc)
            .ToListAsync(ct);

        var matches = await db.ReconciliationMatches
            .AsNoTracking()
            .Where(m => m.CompanyId == currentUser.CompanyId)
            .OrderByDescending(m => m.MatchedAtUtc)
            .ToListAsync(ct);

        var payments = await paymentGateway.GetExecutedPaymentsForReconciliationAsync(currentUser.CompanyId, ct);
        var now = DateTime.UtcNow;
        var unmatchedPayments = payments
            .Where(p => !p.IsReconciled)
            .Select(p => new UnmatchedPaymentDiscrepancyDto(
                p.PaymentOrderId,
                p.PaymentReference,
                p.InvoiceNumber,
                p.BeneficiaryName,
                p.Amount,
                p.Currency,
                p.ExecutedAtUtc,
                Math.Max(0, (int)(now - p.ExecutedAtUtc).TotalDays)))
            .OrderByDescending(p => p.DaysSinceExecution)
            .ToList();

        var autoMatched = transactions.Count(t => t.Status == BankTransactionMatchStatus.AutoMatched);
        var manualMatched = transactions.Count(t => t.Status == BankTransactionMatchStatus.ManualMatched);
        var discrepancies = transactions.Count(t => t.Status == BankTransactionMatchStatus.Discrepancy);
        var totalDebits = transactions.Count(t => t.Direction == BankTransactionDirection.Debit);

        var matchRate = totalDebits == 0
            ? 100m
            : decimal.Round((decimal)(autoMatched + manualMatched) / totalDebits * 100m, 2, MidpointRounding.ToEven);

        var totalMatchedAmount = matches.Sum(m => m.BankAmount);
        var totalVariance = transactions
            .Where(t => t.Status == BankTransactionMatchStatus.Discrepancy)
            .Sum(t => Math.Abs(t.VarianceAmount));

        return new ReconciliationSummaryDto(
            DateTime.UtcNow,
            transactions.Count,
            autoMatched,
            manualMatched,
            discrepancies,
            unmatchedPayments.Count,
            matchRate,
            decimal.Round(totalMatchedAmount, 2, MidpointRounding.ToEven),
            decimal.Round(totalVariance, 2, MidpointRounding.ToEven),
            transactions.Select(t => new BankTransactionDto(
                t.Id,
                t.ExternalTransactionId,
                t.TransactionDateUtc,
                t.Amount,
                t.Currency,
                t.Direction.ToString(),
                t.CounterpartyName,
                t.CounterpartyIban,
                t.ReferenceText,
                t.Status.ToString(),
                t.MatchedPaymentOrderId,
                t.MatchConfidence,
                t.MatchStrategy,
                t.DiscrepancyType,
                t.DiscrepancyDetails,
                t.VarianceAmount)).ToList(),
            matches.Select(ToMatchDto).ToList(),
            unmatchedPayments);
    }

    private static ReconciliationMatchDto ToMatchDto(ReconciliationMatch m) =>
        new(
            m.Id,
            m.BankTransactionId,
            m.PaymentOrderId,
            m.InvoiceId,
            m.PaymentReference,
            m.BankAmount,
            m.PaymentAmount,
            m.VarianceAmount,
            m.ConfidenceScore,
            m.MatchStrategy,
            m.MatchedBy,
            m.Notes,
            m.MatchedAtUtc);
}
