using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Persistence;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;

namespace LedgerFlow.Api.Services;

/// <summary>
/// Two-tier Idempotency Service backed by Redis (IDistributedCache) for sub-millisecond replay
/// and durable PostgreSQL/SQLite persistence (idempotency_records) for strict transactional guarantees.
/// </summary>
public sealed class IdempotencyService(
    LedgerFlowDbContext db,
    IDistributedCache cache) : IIdempotencyService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IdempotencyExecutionResult<T>> ExecuteAsync<T>(
        string idempotencyKey,
        string requestPath,
        object requestPayload,
        Func<CancellationToken, Task<T>> action,
        int successStatusCode = 201,
        CancellationToken ct = default)
    {
        var normalizedKey = idempotencyKey.Trim();
        var requestHash = ComputePayloadHash(requestPayload);
        var cacheKey = $"idemp:{requestPath}:{normalizedKey}";

        // 1. Check fast-path Redis/DistributedCache
        try
        {
            var cachedRaw = await cache.GetStringAsync(cacheKey, ct);
            if (!string.IsNullOrEmpty(cachedRaw))
            {
                var cachedEnvelope = JsonSerializer.Deserialize<CachedIdempotencyEnvelope>(cachedRaw, JsonOptions);
                if (cachedEnvelope is not null)
                {
                    if (!string.Equals(cachedEnvelope.RequestHash, requestHash, StringComparison.Ordinal))
                        throw new ConflictException(
                            $"Idempotency-Key '{normalizedKey}' was already used with a different request payload.",
                            "IDEMPOTENCY_PAYLOAD_MISMATCH");

                    var replayed = JsonSerializer.Deserialize<T>(cachedEnvelope.ResponseBody, JsonOptions)!;
                    return new IdempotencyExecutionResult<T>(replayed, true, cachedEnvelope.StatusCode);
                }
            }
        }
        catch (ConflictException)
        {
            throw;
        }
        catch
        {
            // Gracefully fall through to durable DB check if Redis is temporarily unavailable
        }

        // 2. Check durable DB idempotency_records table
        var existing = await db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.IdempotencyKey == normalizedKey && r.RequestPath == requestPath, ct);

        if (existing is not null)
        {
            if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                throw new ConflictException(
                    $"Idempotency-Key '{normalizedKey}' was already used with a different request payload.",
                    "IDEMPOTENCY_PAYLOAD_MISMATCH");

            var replayedValue = JsonSerializer.Deserialize<T>(existing.ResponseBody, JsonOptions)!;
            await TryCacheAsync(cacheKey, existing.RequestHash, existing.StatusCode, existing.ResponseBody, ct);
            return new IdempotencyExecutionResult<T>(replayedValue, true, existing.StatusCode);
        }

        // 3. Execute protected financial operation and persist idempotency record
        var result = await action(ct);
        var responseJson = JsonSerializer.Serialize(result, JsonOptions);

        var record = IdempotencyRecord.Create(normalizedKey, requestPath, requestHash, successStatusCode, responseJson);
        db.IdempotencyRecords.Add(record);
        await db.SaveChangesAsync(ct);

        await TryCacheAsync(cacheKey, requestHash, successStatusCode, responseJson, ct);
        return new IdempotencyExecutionResult<T>(result, false, successStatusCode);
    }

    private async Task TryCacheAsync(string cacheKey, string hash, int statusCode, string responseBody, CancellationToken ct)
    {
        try
        {
            var envelope = JsonSerializer.Serialize(new CachedIdempotencyEnvelope(hash, statusCode, responseBody), JsonOptions);
            await cache.SetStringAsync(cacheKey, envelope, new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12)
            }, ct);
        }
        catch
        {
            // Cache write failure never compromises DB durability
        }
    }

    private static string ComputePayloadHash(object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private sealed record CachedIdempotencyEnvelope(string RequestHash, int StatusCode, string ResponseBody);
}
