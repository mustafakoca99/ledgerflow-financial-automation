using System.Data;

namespace LedgerFlow.Shared.Contracts;

public static class LedgerFlowRoles
{
    public const string Admin = "Admin";
    public const string Accountant = "Accountant";
    public const string Manager = "Manager";
    public const string FinanceDirector = "FinanceDirector";
    public const string CFO = "CFO";
    public const string Auditor = "Auditor";

    public static readonly string[] All = [Admin, Accountant, Manager, FinanceDirector, CFO, Auditor];
}

public interface ICurrentUser
{
    Guid UserId { get; }
    Guid CompanyId { get; }
    string Email { get; }
    string FullName { get; }
    IReadOnlyCollection<string> Roles { get; }
    string CorrelationId { get; }
    string IpAddress { get; }
    bool IsAuthenticated { get; }
    bool IsInRole(string role);
}

public interface IDbConnectionFactory
{
    Task<IDbConnection> OpenConnectionAsync(CancellationToken ct = default);
    bool IsPostgreSql { get; }
}

public interface IEventBus
{
    Task PublishAsync(string eventType, string payloadJson, string? correlationId = null, CancellationToken ct = default);
}

public interface IAuditWriter
{
    Task RecordAsync(
        string module,
        string action,
        string entityType,
        string entityId,
        object? beforeState,
        object? afterState,
        string? metadata = null,
        CancellationToken ct = default);
}

public sealed record JournalLineInput(
    string AccountCode,
    decimal Debit,
    decimal Credit,
    string Description);

public sealed record PostJournalEntryCommand(
    string ReferenceNumber,
    string SourceModule,
    Guid? SourceEntityId,
    string Description,
    string Currency,
    DateTime EntryDateUtc,
    IReadOnlyList<JournalLineInput> Lines);

public sealed record PostedJournalEntryResult(
    Guid JournalEntryId,
    string EntryNumber,
    decimal TotalAmount,
    string Currency);

public interface ILedgerService
{
    Task<PostedJournalEntryResult> PostJournalEntryAsync(PostJournalEntryCommand command, CancellationToken ct = default);
    Task<PostedJournalEntryResult> ReverseJournalEntryAsync(Guid journalEntryId, string reason, CancellationToken ct = default);
}

public sealed record InvoiceSummaryDto(
    Guid Id,
    Guid CompanyId,
    string InvoiceNumber,
    string VendorName,
    string VendorTaxId,
    string VendorIban,
    decimal NetAmount,
    decimal TaxAmount,
    decimal TotalAmount,
    string Currency,
    string Status,
    Guid CreatedByUserId,
    DateTime IssueDateUtc,
    DateTime DueDateUtc,
    long Version);

public interface IInvoiceGateway
{
    Task<InvoiceSummaryDto?> GetInvoiceSummaryAsync(Guid invoiceId, CancellationToken ct = default);
    Task MarkPendingApprovalAsync(Guid invoiceId, Guid workflowId, CancellationToken ct = default);
    Task MarkApprovedAsync(Guid invoiceId, CancellationToken ct = default);
    Task MarkRejectedAsync(Guid invoiceId, string reason, CancellationToken ct = default);
    Task MarkScheduledForPaymentAsync(Guid invoiceId, Guid paymentOrderId, CancellationToken ct = default);
    Task MarkPaidAsync(Guid invoiceId, Guid paymentOrderId, DateTime paidAtUtc, CancellationToken ct = default);
    Task MarkReversedAsync(Guid invoiceId, string reason, CancellationToken ct = default);
}

public interface IApprovalOrchestrator
{
    Task<Guid> StartApprovalWorkflowAsync(
        Guid invoiceId,
        string invoiceNumber,
        string vendorName,
        decimal totalAmount,
        string currency,
        Guid requestedByUserId,
        CancellationToken ct = default);
}

public sealed record PaymentReconciliationCandidateDto(
    Guid PaymentOrderId,
    string PaymentReference,
    Guid InvoiceId,
    string InvoiceNumber,
    string BeneficiaryName,
    string BeneficiaryIban,
    decimal Amount,
    string Currency,
    DateTime ExecutedAtUtc,
    string Status,
    bool IsReconciled);

public interface IPaymentGateway
{
    Task<IReadOnlyList<PaymentReconciliationCandidateDto>> GetExecutedPaymentsForReconciliationAsync(
        Guid companyId,
        CancellationToken ct = default);

    Task MarkPaymentReconciledAsync(Guid paymentOrderId, Guid reconciliationMatchId, CancellationToken ct = default);
}

/// <summary>
/// Well-known Chart of Accounts codes for automated double-entry posting.
/// </summary>
public static class StandardAccountCodes
{
    public const string CashAndBank = "1020";             // Asset
    public const string AccountsReceivable = "1200";      // Asset
    public const string InputVatReceivable = "1910";      // Asset (KDV / Input Tax)
    public const string AccountsPayable = "2000";         // Liability
    public const string AccruedExpenses = "2100";         // Liability
    public const string RetainedEarnings = "3200";        // Equity
    public const string OperatingRevenue = "4000";        // Revenue
    public const string OperatingExpense = "6000";        // Expense
    public const string VendorServicesExpense = "6100";   // Expense
    public const string BankFeeExpense = "6500";          // Expense
    public const string ReconciliationSuspense = "2990";  // Liability / Suspense
}
