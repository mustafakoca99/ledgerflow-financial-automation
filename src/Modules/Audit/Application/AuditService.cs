using System.Text.Json;
using LedgerFlow.Modules.Audit.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Audit.Application;

public interface IAuditDbContext
{
    DbSet<AuditEntry> AuditEntries { get; }
}

public sealed record AuditEntryDto(
    Guid Id,
    long SequenceNumber,
    string Module,
    string Action,
    string EntityType,
    string EntityId,
    string ActorEmail,
    string ActorRoles,
    string? BeforeStateJson,
    string? AfterStateJson,
    string? Metadata,
    string CorrelationId,
    string IpAddress,
    DateTime TimestampUtc,
    string PreviousHash,
    string EntryHash);

public sealed record AuditIntegrityResultDto(
    bool IsIntact,
    int TotalChecked,
    Guid? BrokenAtEntryId,
    string Message,
    DateTime VerifiedAtUtc);

public sealed class AuditService(
    IAuditDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser) : IAuditWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task RecordAsync(
        string module,
        string action,
        string entityType,
        string entityId,
        object? beforeState,
        object? afterState,
        string? metadata = null,
        CancellationToken ct = default)
    {
        var companyId = currentUser.CompanyId;
        var lastEntry = await db.AuditEntries
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderByDescending(a => a.SequenceNumber)
            .Select(a => new { a.SequenceNumber, a.EntryHash })
            .FirstOrDefaultAsync(ct);

        var nextSeq = (lastEntry?.SequenceNumber ?? 0L) + 1L;
        var prevHash = lastEntry?.EntryHash ?? AuditEntry.GenesisHash;

        var entry = AuditEntry.Create(
            nextSeq,
            companyId,
            module,
            action,
            entityType,
            entityId,
            currentUser.IsAuthenticated ? currentUser.UserId : null,
            string.IsNullOrWhiteSpace(currentUser.Email) ? "system@ledgerflow.io" : currentUser.Email,
            string.Join(',', currentUser.Roles),
            beforeState is null ? null : JsonSerializer.Serialize(beforeState, JsonOptions),
            afterState is null ? null : JsonSerializer.Serialize(afterState, JsonOptions),
            metadata,
            currentUser.CorrelationId,
            currentUser.IpAddress,
            prevHash);

        db.AuditEntries.Add(entry);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AuditEntryDto>> GetLogsAsync(
        string? module = null,
        string? entityType = null,
        string? search = null,
        int take = 150,
        CancellationToken ct = default)
    {
        var query = db.AuditEntries
            .AsNoTracking()
            .Where(a => a.CompanyId == currentUser.CompanyId);

        if (!string.IsNullOrWhiteSpace(module))
            query = query.Where(a => a.Module == module);

        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(a => a.EntityType == entityType);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(a =>
                a.Action.ToLower().Contains(term) ||
                a.ActorEmail.ToLower().Contains(term) ||
                a.EntityId.ToLower().Contains(term) ||
                (a.AfterStateJson != null && a.AfterStateJson.ToLower().Contains(term)));
        }

        var items = await query
            .OrderByDescending(a => a.SequenceNumber)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct);

        return items.Select(a => new AuditEntryDto(
            a.Id,
            a.SequenceNumber,
            a.Module,
            a.Action,
            a.EntityType,
            a.EntityId,
            a.ActorEmail,
            a.ActorRoles,
            a.BeforeStateJson,
            a.AfterStateJson,
            a.Metadata,
            a.CorrelationId,
            a.IpAddress,
            a.TimestampUtc,
            a.PreviousHash,
            a.EntryHash)).ToList();
    }

    public async Task<AuditIntegrityResultDto> VerifyIntegrityAsync(CancellationToken ct = default)
    {
        var entries = await db.AuditEntries
            .AsNoTracking()
            .Where(a => a.CompanyId == currentUser.CompanyId)
            .OrderBy(a => a.SequenceNumber)
            .ToListAsync(ct);

        var expectedPrev = AuditEntry.GenesisHash;
        foreach (var entry in entries)
        {
            var recomputed = entry.ComputeExpectedHash();
            if (!string.Equals(entry.PreviousHash, expectedPrev, StringComparison.Ordinal) ||
                !string.Equals(entry.EntryHash, recomputed, StringComparison.Ordinal))
            {
                return new AuditIntegrityResultDto(
                    false,
                    entries.Count,
                    entry.Id,
                    $"Tampering detected at sequence #{entry.SequenceNumber} (Entry {entry.Id}).",
                    DateTime.UtcNow);
            }

            expectedPrev = entry.EntryHash;
        }

        return new AuditIntegrityResultDto(
            true,
            entries.Count,
            null,
            $"All {entries.Count} audit entries verified cryptographically intact (SHA-256 hash chain valid).",
            DateTime.UtcNow);
    }
}
