using LedgerFlow.Shared.Domain;

namespace LedgerFlow.Modules.Ledger.Domain;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5
}

public enum JournalEntryType
{
    Standard = 0,
    Reversal = 1,
    Adjustment = 2
}

public enum JournalEntryStatus
{
    Posted = 0,
    Reversed = 1
}

public sealed class LedgerAccount : AggregateRoot
{
    public Guid CompanyId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public AccountType Type { get; private set; }
    public string Currency { get; private set; } = "TRY";
    public decimal CurrentBalance { get; private set; }
    public bool IsActive { get; private set; } = true;

    private LedgerAccount() { }

    public bool IsDebitNormal => Type is AccountType.Asset or AccountType.Expense;

    public static LedgerAccount Create(Guid companyId, string code, string name, AccountType type, string currency = "TRY")
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new DomainException("Ledger account code is required.");
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("Ledger account name is required.");

        return new LedgerAccount
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Code = code.Trim().ToUpperInvariant(),
            Name = name.Trim(),
            Type = type,
            Currency = Money.Zero(currency).Currency,
            CurrentBalance = 0m,
            IsActive = true
        };
    }

    public void ApplyMovement(decimal debit, decimal credit)
    {
        if (!IsActive)
            throw new DomainException($"Account '{Code} - {Name}' is inactive and cannot accept postings.");
        if (debit < 0m || credit < 0m)
            throw new DomainException("Debit and Credit amounts cannot be negative.");

        var delta = IsDebitNormal ? debit - credit : credit - debit;
        CurrentBalance = decimal.Round(CurrentBalance + delta, Money.Scale, MidpointRounding.ToEven);
        IncrementVersion();
    }
}

public sealed class JournalEntryLine : Entity
{
    public Guid JournalEntryId { get; private set; }
    public Guid AccountId { get; private set; }
    public string AccountCode { get; private set; } = string.Empty;
    public string AccountName { get; private set; } = string.Empty;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public string Description { get; private set; } = string.Empty;

    private JournalEntryLine() { }

    public static JournalEntryLine Create(
        Guid journalEntryId,
        LedgerAccount account,
        decimal debit,
        decimal credit,
        string description)
    {
        var d = decimal.Round(debit, Money.Scale, MidpointRounding.ToEven);
        var c = decimal.Round(credit, Money.Scale, MidpointRounding.ToEven);

        if (d < 0m || c < 0m)
            throw new DomainException("Journal entry line debit/credit must be non-negative.");
        if (d > 0m && c > 0m)
            throw new DomainException("A single journal line cannot carry both Debit and Credit amounts.");
        if (d == 0m && c == 0m)
            throw new DomainException("A journal line must have either a positive Debit or positive Credit amount.");

        return new JournalEntryLine
        {
            Id = Guid.NewGuid(),
            JournalEntryId = journalEntryId,
            AccountId = account.Id,
            AccountCode = account.Code,
            AccountName = account.Name,
            Debit = d,
            Credit = c,
            Description = string.IsNullOrWhiteSpace(description) ? account.Name : description.Trim()
        };
    }
}

/// <summary>
/// Immutable Double-Entry Journal Entry.
/// Financial entries are NEVER edited or deleted once posted; corrections are strictly
/// recorded via compensating Reversal or Adjustment journal entries.
/// </summary>
public sealed class JournalEntry : AggregateRoot
{
    private readonly List<JournalEntryLine> _lines = [];

    public Guid CompanyId { get; private set; }
    public string EntryNumber { get; private set; } = string.Empty;
    public string ReferenceNumber { get; private set; } = string.Empty;
    public string SourceModule { get; private set; } = string.Empty;
    public Guid? SourceEntityId { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string Currency { get; private set; } = "TRY";
    public DateTime EntryDateUtc { get; private set; }
    public JournalEntryType EntryType { get; private set; } = JournalEntryType.Standard;
    public JournalEntryStatus Status { get; private set; } = JournalEntryStatus.Posted;
    public decimal TotalDebit { get; private set; }
    public decimal TotalCredit { get; private set; }
    public Guid? ReversesEntryId { get; private set; }
    public Guid? ReversedByEntryId { get; private set; }
    public string? ReversalReason { get; private set; }
    public Guid PostedByUserId { get; private set; }

    public IReadOnlyCollection<JournalEntryLine> Lines => _lines.AsReadOnly();

    private JournalEntry() { }

    public static JournalEntry Post(
        Guid companyId,
        string entryNumber,
        string referenceNumber,
        string sourceModule,
        Guid? sourceEntityId,
        string description,
        string currency,
        DateTime entryDateUtc,
        Guid postedByUserId,
        IEnumerable<(LedgerAccount Account, decimal Debit, decimal Credit, string Description)> lineInputs,
        JournalEntryType entryType = JournalEntryType.Standard,
        Guid? reversesEntryId = null)
    {
        var normalizedCurrency = Money.Zero(currency).Currency;
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainException("Journal entry description is required.");

        var entry = new JournalEntry
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            EntryNumber = entryNumber.Trim().ToUpperInvariant(),
            ReferenceNumber = referenceNumber.Trim().ToUpperInvariant(),
            SourceModule = sourceModule.Trim(),
            SourceEntityId = sourceEntityId,
            Description = description.Trim(),
            Currency = normalizedCurrency,
            EntryDateUtc = DateTime.SpecifyKind(entryDateUtc, DateTimeKind.Utc),
            EntryType = entryType,
            Status = JournalEntryStatus.Posted,
            ReversesEntryId = reversesEntryId,
            PostedByUserId = postedByUserId
        };

        var inputs = lineInputs.ToList();
        if (inputs.Count < 2)
            throw new DomainException("Double-entry accounting requires at least two journal lines.");

        var totalDebit = Money.Zero(normalizedCurrency);
        var totalCredit = Money.Zero(normalizedCurrency);

        foreach (var (account, debit, credit, lineDesc) in inputs)
        {
            var line = JournalEntryLine.Create(entry.Id, account, debit, credit, lineDesc);
            entry._lines.Add(line);
            totalDebit += Money.Of(line.Debit, normalizedCurrency);
            totalCredit += Money.Of(line.Credit, normalizedCurrency);
        }

        if (!totalDebit.IsPositive)
            throw new DomainException("Journal entry total must be strictly greater than zero.");

        if (totalDebit.Amount != totalCredit.Amount)
            throw new DomainException(
                $"Unbalanced double-entry journal rejected: Total Debit ({totalDebit}) != Total Credit ({totalCredit}).",
                "UNBALANCED_JOURNAL_ENTRY");

        entry.TotalDebit = totalDebit.Amount;
        entry.TotalCredit = totalCredit.Amount;
        return entry;
    }

    /// <summary>
    /// Marks this immutable entry as reversed by pointing to the compensating reversal entry.
    /// Does NOT delete or alter any posted line amounts.
    /// </summary>
    public void MarkReversedBy(Guid reversalEntryId, string reason)
    {
        if (Status == JournalEntryStatus.Reversed || ReversedByEntryId.HasValue)
            throw new ConflictException($"Journal entry '{EntryNumber}' has already been reversed.", "ALREADY_REVERSED");
        if (EntryType == JournalEntryType.Reversal)
            throw new DomainException("A reversal entry cannot itself be reversed; post an adjustment entry instead.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A reversal reason is required.");

        Status = JournalEntryStatus.Reversed;
        ReversedByEntryId = reversalEntryId;
        ReversalReason = reason.Trim();
        IncrementVersion();
    }
}
