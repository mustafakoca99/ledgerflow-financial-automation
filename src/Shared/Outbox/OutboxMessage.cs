namespace LedgerFlow.Shared.Outbox;

public enum OutboxStatus
{
    Pending = 0,
    Processed = 1,
    Failed = 2,
    DeadLettered = 3
}

/// <summary>
/// Persisted atomically in the same database transaction as domain aggregate mutations.
/// Dispatched reliably by background workers to RabbitMQ / in-process subscribers.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string EventType { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public string? CorrelationId { get; private set; }
    public DateTime OccurredOnUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? ProcessedOnUtc { get; private set; }
    public OutboxStatus Status { get; private set; } = OutboxStatus.Pending;
    public int RetryCount { get; private set; }
    public string? LastError { get; private set; }

    private OutboxMessage() { }

    public static OutboxMessage Create(string eventType, string payload, string? correlationId = null)
    {
        return new OutboxMessage
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            Payload = payload,
            CorrelationId = correlationId,
            OccurredOnUtc = DateTime.UtcNow,
            Status = OutboxStatus.Pending,
            RetryCount = 0
        };
    }

    public void MarkProcessed()
    {
        Status = OutboxStatus.Processed;
        ProcessedOnUtc = DateTime.UtcNow;
        LastError = null;
    }

    public void MarkFailed(string error, int maxRetries = 5)
    {
        RetryCount++;
        LastError = error.Length > 2000 ? error[..2000] : error;
        Status = RetryCount >= maxRetries ? OutboxStatus.DeadLettered : OutboxStatus.Failed;
    }
}
