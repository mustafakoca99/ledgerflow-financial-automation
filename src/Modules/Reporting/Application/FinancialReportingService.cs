using Dapper;
using LedgerFlow.Shared.Contracts;

namespace LedgerFlow.Modules.Reporting.Application;

public sealed record ExecutiveDashboardDto(
    DateTime GeneratedAtUtc,
    string BaseCurrency,
    int TotalInvoices,
    int PendingApprovalCount,
    decimal PendingApprovalAmount,
    int ApprovedUnpaidCount,
    decimal ApprovedUnpaidAmount,
    int PaidInvoicesCount,
    decimal TotalPaidAmount,
    int OverdueInvoicesCount,
    decimal CashAndBankBalance,
    decimal AccountsPayableBalance,
    decimal TotalExpenseBalance,
    int TotalBankTransactions,
    int MatchedBankTransactions,
    int DiscrepancyCount,
    decimal ReconciliationRatePercent,
    int PendingOutboxCount,
    int ProcessedOutboxCount,
    IReadOnlyList<AgingBucketDto> PayablesAging,
    IReadOnlyList<MonthlySpendDto> SpendByVendor);

public sealed record AgingBucketDto(
    string Bucket,
    int InvoiceCount,
    decimal TotalAmount);

public sealed record MonthlySpendDto(
    string VendorName,
    int InvoiceCount,
    decimal TotalAmount);

public sealed class FinancialReportingService(
    IDbConnectionFactory connectionFactory,
    ICurrentUser currentUser)
{
    private object CompanyParam() =>
        connectionFactory.IsPostgreSql
            ? currentUser.CompanyId
            : currentUser.CompanyId.ToString().ToUpperInvariant();

    public async Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(CancellationToken ct = default)
    {
        using var conn = await connectionFactory.OpenConnectionAsync(ct);
        var param = new { CompanyId = CompanyParam() };

        // High-performance Dapper read-side queries directly over operational tables
        var invoiceRows = (await conn.QueryAsync<InvoiceReadRow>(
            """
            SELECT "Status", "TotalAmount", "DueDateUtc", "VendorName", "Currency"
            FROM invoices
            WHERE "CompanyId" = @CompanyId
            """, param)).ToList();

        var accountRows = (await conn.QueryAsync<AccountReadRow>(
            """
            SELECT "Code", "CurrentBalance", "Currency"
            FROM ledger_accounts
            WHERE "CompanyId" = @CompanyId
            """, param)).ToList();

        var bankRows = (await conn.QueryAsync<BankTxReadRow>(
            """
            SELECT "Status", "Direction"
            FROM bank_transactions
            WHERE "CompanyId" = @CompanyId
            """, param)).ToList();

        var outboxRows = (await conn.QueryAsync<OutboxReadRow>(
            """
            SELECT "Status"
            FROM outbox_messages
            """)).ToList();

        var now = DateTime.UtcNow;
        var baseCurrency = accountRows.FirstOrDefault()?.Currency ?? "TRY";

        var pending = invoiceRows.Where(i => i.Status == "PendingApproval").ToList();
        var approved = invoiceRows.Where(i => i.Status is "Approved" or "ScheduledForPayment").ToList();
        var paid = invoiceRows.Where(i => i.Status == "Paid").ToList();
        var overdue = invoiceRows.Where(i =>
            i.Status is "PendingApproval" or "Approved" or "ScheduledForPayment" &&
            i.DueDateUtc < now).ToList();

        decimal GetBalance(string code) =>
            decimal.Round(accountRows.FirstOrDefault(a => a.Code == code)?.CurrentBalance ?? 0m, 2, MidpointRounding.ToEven);

        var debitTxs = bankRows.Where(b => b.Direction == "Debit").ToList();
        var matchedTxs = debitTxs.Count(b => b.Status is "AutoMatched" or "ManualMatched");
        var discrepancies = debitTxs.Count(b => b.Status == "Discrepancy");
        var recRate = debitTxs.Count == 0
            ? 100m
            : decimal.Round((decimal)matchedTxs / debitTxs.Count * 100m, 2, MidpointRounding.ToEven);

        // AP Aging buckets
        var openPayables = invoiceRows
            .Where(i => i.Status is "Approved" or "ScheduledForPayment" or "PendingApproval")
            .ToList();

        var agingBuckets = new List<AgingBucketDto>
        {
            BuildBucket("Current (Not Due)", openPayables.Where(i => (now - i.DueDateUtc).TotalDays <= 0)),
            BuildBucket("1-30 Days Overdue", openPayables.Where(i => (now - i.DueDateUtc).TotalDays is > 0 and <= 30)),
            BuildBucket("31-60 Days Overdue", openPayables.Where(i => (now - i.DueDateUtc).TotalDays is > 30 and <= 60)),
            BuildBucket("60+ Days Overdue", openPayables.Where(i => (now - i.DueDateUtc).TotalDays > 60))
        };

        var vendorSpend = invoiceRows
            .Where(i => i.Status is not ("Rejected" or "Reversed"))
            .GroupBy(i => i.VendorName)
            .Select(g => new MonthlySpendDto(
                g.Key,
                g.Count(),
                decimal.Round(g.Sum(x => x.TotalAmount), 2, MidpointRounding.ToEven)))
            .OrderByDescending(v => v.TotalAmount)
            .Take(8)
            .ToList();

        var pendingOutbox = outboxRows.Count(o => o.Status == 0 || o.Status == 2);
        var processedOutbox = outboxRows.Count(o => o.Status == 1);

        return new ExecutiveDashboardDto(
            GeneratedAtUtc: now,
            BaseCurrency: baseCurrency,
            TotalInvoices: invoiceRows.Count,
            PendingApprovalCount: pending.Count,
            PendingApprovalAmount: decimal.Round(pending.Sum(x => x.TotalAmount), 2, MidpointRounding.ToEven),
            ApprovedUnpaidCount: approved.Count,
            ApprovedUnpaidAmount: decimal.Round(approved.Sum(x => x.TotalAmount), 2, MidpointRounding.ToEven),
            PaidInvoicesCount: paid.Count,
            TotalPaidAmount: decimal.Round(paid.Sum(x => x.TotalAmount), 2, MidpointRounding.ToEven),
            OverdueInvoicesCount: overdue.Count,
            CashAndBankBalance: GetBalance(StandardAccountCodes.CashAndBank),
            AccountsPayableBalance: GetBalance(StandardAccountCodes.AccountsPayable),
            TotalExpenseBalance: GetBalance(StandardAccountCodes.VendorServicesExpense) + GetBalance(StandardAccountCodes.OperatingExpense),
            TotalBankTransactions: bankRows.Count,
            MatchedBankTransactions: matchedTxs,
            DiscrepancyCount: discrepancies,
            ReconciliationRatePercent: recRate,
            PendingOutboxCount: pendingOutbox,
            ProcessedOutboxCount: processedOutbox,
            PayablesAging: agingBuckets,
            SpendByVendor: vendorSpend);
    }

    private static AgingBucketDto BuildBucket(string label, IEnumerable<InvoiceReadRow> items)
    {
        var list = items.ToList();
        return new AgingBucketDto(label, list.Count, decimal.Round(list.Sum(x => x.TotalAmount), 2, MidpointRounding.ToEven));
    }

    private sealed class InvoiceReadRow
    {
        public string Status { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public DateTime DueDateUtc { get; set; }
        public string VendorName { get; set; } = string.Empty;
        public string Currency { get; set; } = "TRY";
    }

    private sealed class AccountReadRow
    {
        public string Code { get; set; } = string.Empty;
        public decimal CurrentBalance { get; set; }
        public string Currency { get; set; } = "TRY";
    }

    private sealed class BankTxReadRow
    {
        public string Status { get; set; } = string.Empty;
        public string Direction { get; set; } = string.Empty;
    }

    private sealed class OutboxReadRow
    {
        public int Status { get; set; }
    }
}
