using LedgerFlow.Modules.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Modules.Audit.Infrastructure;

public sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("audit_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Module).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EntityType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EntityId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ActorEmail).HasMaxLength(256).IsRequired();
        builder.Property(x => x.ActorRoles).HasMaxLength(256);
        builder.Property(x => x.CorrelationId).HasMaxLength(100);
        builder.Property(x => x.IpAddress).HasMaxLength(64);
        builder.Property(x => x.PreviousHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.EntryHash).HasMaxLength(64).IsRequired();

        builder.HasIndex(x => new { x.CompanyId, x.SequenceNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Module, x.TimestampUtc });
    }
}
