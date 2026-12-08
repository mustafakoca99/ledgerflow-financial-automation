using System.Data;
using LedgerFlow.Modules.Approvals.Application;
using LedgerFlow.Modules.Approvals.Domain;
using LedgerFlow.Modules.Approvals.Infrastructure;
using LedgerFlow.Modules.Audit.Application;
using LedgerFlow.Modules.Audit.Domain;
using LedgerFlow.Modules.Audit.Infrastructure;
using LedgerFlow.Modules.Identity.Application;
using LedgerFlow.Modules.Identity.Domain;
using LedgerFlow.Modules.Identity.Infrastructure;
using LedgerFlow.Modules.Invoices.Application;
using LedgerFlow.Modules.Invoices.Domain;
using LedgerFlow.Modules.Invoices.Infrastructure;
using LedgerFlow.Modules.Ledger.Application;
using LedgerFlow.Modules.Ledger.Domain;
using LedgerFlow.Modules.Ledger.Infrastructure;
using LedgerFlow.Modules.Payments.Application;
using LedgerFlow.Modules.Payments.Domain;
using LedgerFlow.Modules.Payments.Infrastructure;
using LedgerFlow.Modules.Reconciliation.Application;
using LedgerFlow.Modules.Reconciliation.Domain;
using LedgerFlow.Modules.Reconciliation.Infrastructure;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Idempotency;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using LedgerFlow.Workers.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.Persistence;

/// <summary>
/// Modular Monolith transactional DbContext exposing isolated module DbSet interfaces.
/// Each module depends solely on its own I*DbContext interface and cannot directly query other modules' tables.
/// </summary>
public sealed class LedgerFlowDbContext(DbContextOptions<LedgerFlowDbContext> options) : DbContext(options),
    IIdentityDbContext,
    IInvoicesDbContext,
    IApprovalsDbContext,
    IPaymentsDbContext,
    ILedgerDbContext,
    IReconciliationDbContext,
    IAuditDbContext,
    IOutboxDbContext,
    IUnitOfWork,
    IOutboxWriter
{
    // Identity
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<AppUser> Users => Set<AppUser>();

    // Invoices
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();

    // Approvals
    public DbSet<ApprovalRule> ApprovalRules => Set<ApprovalRule>();
    public DbSet<ApprovalWorkflow> ApprovalWorkflows => Set<ApprovalWorkflow>();
    public DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();

    // Payments
    public DbSet<PaymentOrder> PaymentOrders => Set<PaymentOrder>();

    // Ledger
    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();

    // Reconciliation
    public DbSet<BankStatementImport> BankStatementImports => Set<BankStatementImport>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<ReconciliationMatch> ReconciliationMatches => Set<ReconciliationMatch>();

    // Audit
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    // Shared Infrastructure
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CompanyConfiguration).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InvoiceConfiguration).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApprovalRuleConfiguration).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentOrderConfiguration).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LedgerAccountConfiguration).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BankTransactionConfiguration).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AuditEntryConfiguration).Assembly);

        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.ToTable("outbox_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.EventType).HasMaxLength(150).IsRequired();
            b.Property(x => x.Payload).IsRequired();
            b.Property(x => x.CorrelationId).HasMaxLength(100);
            b.Property(x => x.LastError).HasMaxLength(2000);
            b.HasIndex(x => new { x.Status, x.OccurredOnUtc });
        });

        modelBuilder.Entity<IdempotencyRecord>(b =>
        {
            b.ToTable("idempotency_records");
            b.HasKey(x => x.Id);
            b.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            b.Property(x => x.RequestPath).HasMaxLength(256).IsRequired();
            b.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
            b.Property(x => x.ResponseBody).IsRequired();
            b.HasIndex(x => new { x.IdempotencyKey, x.RequestPath }).IsUnique();
        });
    }

    public void Enqueue(string eventType, object payload, string? correlationId = null)
    {
        var json = OutboxSerializer.Serialize(payload);
        OutboxMessages.Add(OutboxMessage.Create(eventType, json, correlationId));
    }

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            return await base.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(
                "Optimistic concurrency conflict detected: the record was modified by another transaction. Refresh and retry.",
                "OPTIMISTIC_CONCURRENCY_CONFLICT");
        }
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is not null || !Database.IsRelational())
        {
            await operation(ct);
            return;
        }

        await using var tx = await Database.BeginTransactionAsync(isolationLevel, ct);
        try
        {
            await operation(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is not null || !Database.IsRelational())
        {
            return await operation(ct);
        }

        await using var tx = await Database.BeginTransactionAsync(isolationLevel, ct);
        try
        {
            var result = await operation(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }
}
