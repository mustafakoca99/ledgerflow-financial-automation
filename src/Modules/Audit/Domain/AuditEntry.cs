using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Audit.Domain;

/// <summary>
/// Immutable, append-only financial audit trail entry protected by a SHA-256 hash chain.
/// Any unauthorized tampering or deletion breaks the cryptographic chain during integrity verification.
/// </summary>
public sealed class AuditEntry : Entity
{
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    public long SequenceNumber { get; private set; }
    public Guid CompanyId { get; private set; }
    public string Module { get; private set; } = string.Empty;
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public string EntityId { get; private set; } = string.Empty;
    public Guid? ActorUserId { get; private set; }
    public string ActorEmail { get; private set; } = string.Empty;
    public string ActorRoles { get; private set; } = string.Empty;
    public string? BeforeStateJson { get; private set; }
    public string? AfterStateJson { get; private set; }
    public string? Metadata { get; private set; }
    public string CorrelationId { get; private set; } = string.Empty;
    public string IpAddress { get; private set; } = string.Empty;
    public DateTime TimestampUtc { get; private set; } = DateTime.UtcNow;
    public string PreviousHash { get; private set; } = GenesisHash;
    public string EntryHash { get; private set; } = string.Empty;

    private AuditEntry() { }

    public static AuditEntry Create(
        long sequenceNumber,
        Guid companyId,
        string module,
        string action,
        string entityType,
        string entityId,
        Guid? actorUserId,
        string actorEmail,
        string actorRoles,
        string? beforeStateJson,
        string? afterStateJson,
        string? metadata,
        string correlationId,
        string ipAddress,
        string previousHash)
    {
        var now = DateTime.UtcNow;
        var timestamp = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, now.Millisecond, DateTimeKind.Utc);
        var prev = string.IsNullOrWhiteSpace(previousHash) ? GenesisHash : previousHash;

        var entry = new AuditEntry
        {
            Id = Guid.NewGuid(),
            SequenceNumber = sequenceNumber,
            CompanyId = companyId,
            Module = module,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            ActorUserId = actorUserId,
            ActorEmail = actorEmail,
            ActorRoles = actorRoles,
            BeforeStateJson = beforeStateJson,
            AfterStateJson = afterStateJson,
            Metadata = metadata,
            CorrelationId = correlationId,
            IpAddress = ipAddress,
            TimestampUtc = timestamp,
            PreviousHash = prev
        };

        entry.EntryHash = entry.ComputeExpectedHash();
        return entry;
    }

    public string ComputeExpectedHash()
    {
        var utcTimestamp = DateTime.SpecifyKind(TimestampUtc, DateTimeKind.Utc);
        var canonical = string.Join('|',
            SequenceNumber.ToString(CultureInfo.InvariantCulture),
            CompanyId.ToString("N"),
            Module,
            Action,
            EntityType,
            EntityId,
            ActorEmail,
            utcTimestamp.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            BeforeStateJson ?? string.Empty,
            AfterStateJson ?? string.Empty,
            PreviousHash);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
