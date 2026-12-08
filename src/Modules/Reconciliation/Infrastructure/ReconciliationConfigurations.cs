using LedgerFlow.Modules.Reconciliation.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Modules.Reconciliation.Infrastructure;

public sealed class BankStatementImportConfiguration : IEntityTypeConfiguration<BankStatementImport>
{
    public void Configure(EntityTypeBuilder<BankStatementImport> builder)
    {
        builder.ToTable("bank_statement_imports");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FileName).HasMaxLength(256).IsRequired();
        builder.Property(x => x.BankName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.AccountIban).HasMaxLength(34).IsRequired();
        builder.HasIndex(x => x.CompanyId);
    }
}

public sealed class BankTransactionConfiguration : IEntityTypeConfiguration<BankTransaction>
{
    public void Configure(EntityTypeBuilder<BankTransaction> builder)
    {
        builder.ToTable("bank_transactions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ExternalTransactionId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Amount).HasPrecision(18, 4);
        builder.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        builder.Property(x => x.Direction).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.CounterpartyName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.CounterpartyIban).HasMaxLength(34);
        builder.Property(x => x.ReferenceText).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        builder.Property(x => x.MatchConfidence).HasPrecision(5, 2);
        builder.Property(x => x.MatchStrategy).HasMaxLength(64);
        builder.Property(x => x.DiscrepancyType).HasMaxLength(64);
        builder.Property(x => x.DiscrepancyDetails).HasMaxLength(1000);
        builder.Property(x => x.VarianceAmount).HasPrecision(18, 4);
        builder.Property(x => x.Version).IsConcurrencyToken();

        builder.HasIndex(x => new { x.CompanyId, x.ExternalTransactionId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status });
    }
}

public sealed class ReconciliationMatchConfiguration : IEntityTypeConfiguration<ReconciliationMatch>
{
    public void Configure(EntityTypeBuilder<ReconciliationMatch> builder)
    {
        builder.ToTable("reconciliation_matches");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.PaymentReference).HasMaxLength(64).IsRequired();
        builder.Property(x => x.BankAmount).HasPrecision(18, 4);
        builder.Property(x => x.PaymentAmount).HasPrecision(18, 4);
        builder.Property(x => x.VarianceAmount).HasPrecision(18, 4);
        builder.Property(x => x.ConfidenceScore).HasPrecision(5, 2);
        builder.Property(x => x.MatchStrategy).HasMaxLength(64).IsRequired();
        builder.Property(x => x.MatchedBy).HasMaxLength(256).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.HasIndex(x => x.CompanyId);
        builder.HasIndex(x => x.BankTransactionId).IsUnique();
        builder.HasIndex(x => x.PaymentOrderId).IsUnique();
    }
}
