namespace LedgerFlow.Shared.Idempotency;

/// <summary>
/// Guarantees exactly-once side-effect execution for payment and financial mutation requests.
/// If the same Idempotency-Key is reused with an identical payload hash, the cached response is replayed.
/// If reused with a different payload hash, a 409 Conflict is returned.
/// </summary>
public sealed class IdempotencyRecord
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string RequestPath { get; private set; } = string.Empty;
    public string RequestHash { get; private set; } = string.Empty;
    public int StatusCode { get; private set; }
    public string ResponseBody { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; private set; } = DateTime.UtcNow.AddHours(24);

    private IdempotencyRecord() { }

    public static IdempotencyRecord Create(
        string idempotencyKey,
        string requestPath,
        string requestHash,
        int statusCode,
        string responseBody,
        TimeSpan? ttl = null)
    {
        var now = DateTime.UtcNow;
        return new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = idempotencyKey.Trim(),
            RequestPath = requestPath,
            RequestHash = requestHash,
            StatusCode = statusCode,
            ResponseBody = responseBody,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(ttl ?? TimeSpan.FromHours(24))
        };
    }
}

public sealed record IdempotencyExecutionResult<T>(
    T Value,
    bool IsReplayed,
    int StatusCode);

public interface IIdempotencyService
{
    Task<IdempotencyExecutionResult<T>> ExecuteAsync<T>(
        string idempotencyKey,
        string requestPath,
        object requestPayload,
        Func<CancellationToken, Task<T>> action,
        int successStatusCode = 201,
        CancellationToken ct = default);
}
