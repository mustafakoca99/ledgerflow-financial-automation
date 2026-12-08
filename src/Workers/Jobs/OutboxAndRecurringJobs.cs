using LedgerFlow.Modules.Invoices.Application;
using LedgerFlow.Modules.Invoices.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LedgerFlow.Workers.Jobs;

public interface IOutboxDbContext
{
    DbSet<OutboxMessage> OutboxMessages { get; }
}

/// <summary>
/// Reliably drains Pending/Failed OutboxMessages and publishes them to RabbitMQ / EventBus.
/// Invoked both by Hangfire recurring job and background worker loop.
/// </summary>
public sealed class OutboxProcessorJob(
    IOutboxDbContext db,
    IUnitOfWork unitOfWork,
    IEventBus eventBus,
    ILogger<OutboxProcessorJob> logger)
{
    public async Task<int> ProcessBatchAsync(int batchSize = 50, CancellationToken ct = default)
    {
        var messages = await db.OutboxMessages
            .Where(m => m.Status == OutboxStatus.Pending || m.Status == OutboxStatus.Failed)
            .OrderBy(m => m.OccurredOnUtc)
            .Take(batchSize)
            .ToListAsync(ct);

        if (messages.Count == 0)
            return 0;

        var processed = 0;
        foreach (var message in messages)
        {
            try
            {
                await eventBus.PublishAsync(message.EventType, message.Payload, message.CorrelationId, ct);
                message.MarkProcessed();
                processed++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to dispatch OutboxMessage {MessageId} ({EventType}). Retry #{Retry}",
                    message.Id, message.EventType, message.RetryCount + 1);
                message.MarkFailed(ex.Message);
            }
        }

        await unitOfWork.SaveChangesAsync(ct);
        return processed;
    }
}

/// <summary>
/// Hangfire recurring job that scans unpaid approved/pending invoices past their due date
/// and emits overdue alert events into the Transactional Outbox.
/// </summary>
public sealed class OverdueInvoiceScannerJob(
    IInvoicesDbContext invoicesDb,
    IOutboxWriter outbox,
    IUnitOfWork unitOfWork,
    ILogger<OverdueInvoiceScannerJob> logger)
{
    public async Task<int> ScanAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var overdue = await invoicesDb.Invoices
            .AsNoTracking()
            .Where(i =>
                (i.Status == InvoiceStatus.PendingApproval ||
                 i.Status == InvoiceStatus.Approved ||
                 i.Status == InvoiceStatus.ScheduledForPayment) &&
                i.DueDateUtc < now)
            .ToListAsync(ct);

        if (overdue.Count == 0)
            return 0;

        foreach (var inv in overdue)
        {
            outbox.Enqueue("invoice.overdue_alert", new
            {
                inv.Id,
                inv.InvoiceNumber,
                inv.VendorName,
                inv.TotalAmount,
                inv.Currency,
                inv.DueDateUtc,
                DaysOverdue = (int)(now - inv.DueDateUtc).TotalDays
            });
        }

        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("[OverdueScanner] Emitted overdue alerts for {Count} invoices.", overdue.Count);
        return overdue.Count;
    }
}

/// <summary>
/// Continuous lightweight background worker that polls the Transactional Outbox every 5 seconds.
/// </summary>
public sealed class OutboxBackgroundWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxBackgroundWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("LedgerFlow OutboxBackgroundWorker started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessorJob>();
                await processor.ProcessBatchAsync(50, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error while processing outbox batch.");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
