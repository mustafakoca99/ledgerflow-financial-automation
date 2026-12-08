using LedgerFlow.Modules.Ledger.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Outbox;
using LedgerFlow.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Modules.Ledger.Application;

public interface ILedgerDbContext
{
    DbSet<LedgerAccount> LedgerAccounts { get; }
    DbSet<JournalEntry> JournalEntries { get; }
    DbSet<JournalEntryLine> JournalEntryLines { get; }
}

public sealed record LedgerAccountDto(
    Guid Id,
    string Code,
    string Name,
    string Type,
    string NormalBalance,
    string Currency,
    decimal CurrentBalance,
    bool IsActive,
    long Version);

public sealed record JournalEntryLineDto(
    Guid Id,
    string AccountCode,
    string AccountName,
    decimal Debit,
    decimal Credit,
    string Description);

public sealed record JournalEntryDto(
    Guid Id,
    string EntryNumber,
    string ReferenceNumber,
    string SourceModule,
    Guid? SourceEntityId,
    string Description,
    string Currency,
    DateTime EntryDateUtc,
    string EntryType,
    string Status,
    decimal TotalDebit,
    decimal TotalCredit,
    Guid? ReversesEntryId,
    Guid? ReversedByEntryId,
    string? ReversalReason,
    DateTime CreatedAtUtc,
    IReadOnlyList<JournalEntryLineDto> Lines);

public sealed record CreateAdjustmentEntryRequest(
    string ReferenceNumber,
    string Description,
    string Currency,
    IReadOnlyList<JournalLineInput> Lines);

public sealed record ReverseJournalEntryRequest(string Reason);

public sealed record TrialBalanceRowDto(
    string AccountCode,
    string AccountName,
    string AccountType,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetBalance);

public sealed record TrialBalanceDto(
    DateTime GeneratedAtUtc,
    string Currency,
    decimal GrandTotalDebit,
    decimal GrandTotalCredit,
    bool IsBalanced,
    IReadOnlyList<TrialBalanceRowDto> Rows);

public sealed class LedgerService(
    ILedgerDbContext db,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IOutboxWriter outbox,
    IAuditWriter auditWriter) : ILedgerService
{
    public async Task<PostedJournalEntryResult> PostJournalEntryAsync(PostJournalEntryCommand command, CancellationToken ct = default)
    {
        return await PostInternalAsync(command, JournalEntryType.Standard, null, ct);
    }

    public async Task<JournalEntryDto> PostAdjustmentEntryAsync(CreateAdjustmentEntryRequest request, CancellationToken ct = default)
    {
        var result = await PostInternalAsync(
            new PostJournalEntryCommand(
                request.ReferenceNumber,
                "Ledger",
                null,
                request.Description,
                request.Currency,
                DateTime.UtcNow,
                request.Lines),
            JournalEntryType.Adjustment,
            null,
            ct);

        return await GetJournalEntryByIdAsync(result.JournalEntryId, ct);
    }

    public async Task<PostedJournalEntryResult> ReverseJournalEntryAsync(Guid journalEntryId, string reason, CancellationToken ct = default)
    {
        var original = await db.JournalEntries
            .Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == journalEntryId && e.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(JournalEntry), journalEntryId);

        if (original.Status == JournalEntryStatus.Reversed || original.ReversedByEntryId.HasValue)
            throw new ConflictException($"Journal entry '{original.EntryNumber}' was already reversed.", "ALREADY_REVERSED");

        // Mirror-swap Debits and Credits to create the compensating reversal entry
        var reversedLines = original.Lines.Select(l => new JournalLineInput(
            l.AccountCode,
            Debit: l.Credit,
            Credit: l.Debit,
            Description: $"REVERSAL of {original.EntryNumber}: {l.Description}")).ToList();

        PostedJournalEntryResult reversalResult = null!;

        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            reversalResult = await PostInternalAsync(
                new PostJournalEntryCommand(
                    ReferenceNumber: $"REV-{original.ReferenceNumber}",
                    SourceModule: "Ledger",
                    SourceEntityId: original.Id,
                    Description: $"Reversal of {original.EntryNumber}: {reason}",
                    Currency: original.Currency,
                    EntryDateUtc: DateTime.UtcNow,
                    Lines: reversedLines),
                JournalEntryType.Reversal,
                reversesEntryId: original.Id,
                token);

            original.MarkReversedBy(reversalResult.JournalEntryId, reason);

            outbox.Enqueue("ledger.journal_reversed", new
            {
                OriginalEntryId = original.Id,
                OriginalEntryNumber = original.EntryNumber,
                ReversalEntryId = reversalResult.JournalEntryId,
                ReversalEntryNumber = reversalResult.EntryNumber,
                Reason = reason
            }, currentUser.CorrelationId);

            await unitOfWork.SaveChangesAsync(token);
        }, ct: ct);

        await auditWriter.RecordAsync(
            "Ledger",
            "JournalEntryReversed",
            nameof(JournalEntry),
            original.Id.ToString(),
            new { original.EntryNumber, Status = "Posted" },
            new { original.EntryNumber, Status = "Reversed", ReversalEntryId = reversalResult.JournalEntryId, Reason = reason },
            ct: ct);

        return reversalResult;
    }

    private async Task<PostedJournalEntryResult> PostInternalAsync(
        PostJournalEntryCommand command,
        JournalEntryType entryType,
        Guid? reversesEntryId,
        CancellationToken ct)
    {
        var codes = command.Lines.Select(l => l.AccountCode.Trim().ToUpperInvariant()).Distinct().ToList();
        var accounts = await db.LedgerAccounts
            .Where(a => a.CompanyId == currentUser.CompanyId && codes.Contains(a.Code))
            .ToDictionaryAsync(a => a.Code, StringComparer.OrdinalIgnoreCase, ct);

        foreach (var code in codes)
        {
            if (!accounts.ContainsKey(code))
                throw new NotFoundException(nameof(LedgerAccount), code);
        }

        var count = await db.JournalEntries.CountAsync(e => e.CompanyId == currentUser.CompanyId, ct);
        var entryNumber = $"JE-{DateTime.UtcNow:yyyyMMdd}-{count + 1:D5}";

        var resolvedLines = command.Lines.Select(l =>
            (accounts[l.AccountCode.Trim().ToUpperInvariant()], l.Debit, l.Credit, l.Description)).ToList();

        var entry = JournalEntry.Post(
            currentUser.CompanyId,
            entryNumber,
            command.ReferenceNumber,
            command.SourceModule,
            command.SourceEntityId,
            command.Description,
            command.Currency,
            command.EntryDateUtc,
            currentUser.UserId,
            resolvedLines,
            entryType,
            reversesEntryId);

        foreach (var line in entry.Lines)
        {
            accounts[line.AccountCode].ApplyMovement(line.Debit, line.Credit);
        }

        db.JournalEntries.Add(entry);

        outbox.Enqueue("ledger.journal_posted", new
        {
            entry.Id,
            entry.EntryNumber,
            entry.ReferenceNumber,
            entry.SourceModule,
            EntryType = entry.EntryType.ToString(),
            entry.TotalDebit,
            entry.TotalCredit,
            entry.Currency
        }, currentUser.CorrelationId);

        await unitOfWork.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            "Ledger",
            entryType == JournalEntryType.Adjustment ? "AdjustmentEntryPosted" : "JournalEntryPosted",
            nameof(JournalEntry),
            entry.Id.ToString(),
            null,
            new { entry.EntryNumber, entry.ReferenceNumber, EntryType = entry.EntryType.ToString(), entry.TotalDebit, entry.Currency },
            ct: ct);

        return new PostedJournalEntryResult(entry.Id, entry.EntryNumber, entry.TotalDebit, entry.Currency);
    }

    public async Task<IReadOnlyList<LedgerAccountDto>> GetAccountsAsync(CancellationToken ct = default)
    {
        var accounts = await db.LedgerAccounts
            .AsNoTracking()
            .Where(a => a.CompanyId == currentUser.CompanyId)
            .OrderBy(a => a.Code)
            .ToListAsync(ct);

        return accounts.Select(a => new LedgerAccountDto(
            a.Id,
            a.Code,
            a.Name,
            a.Type.ToString(),
            a.IsDebitNormal ? "Debit" : "Credit",
            a.Currency,
            a.CurrentBalance,
            a.IsActive,
            a.Version)).ToList();
    }

    public async Task<IReadOnlyList<JournalEntryDto>> GetJournalEntriesAsync(int take = 100, CancellationToken ct = default)
    {
        var entries = await db.JournalEntries
            .AsNoTracking()
            .Include(e => e.Lines)
            .Where(e => e.CompanyId == currentUser.CompanyId)
            .OrderByDescending(e => e.CreatedAtUtc)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct);

        return entries.Select(ToDto).ToList();
    }

    public async Task<JournalEntryDto> GetJournalEntryByIdAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await db.JournalEntries
            .AsNoTracking()
            .Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == currentUser.CompanyId, ct)
            ?? throw new NotFoundException(nameof(JournalEntry), id);

        return ToDto(entry);
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(CancellationToken ct = default)
    {
        var accounts = await db.LedgerAccounts
            .AsNoTracking()
            .Where(a => a.CompanyId == currentUser.CompanyId)
            .OrderBy(a => a.Code)
            .ToListAsync(ct);

        var entryIds = await db.JournalEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == currentUser.CompanyId)
            .Select(e => e.Id)
            .ToListAsync(ct);

        var lines = await db.JournalEntryLines
            .AsNoTracking()
            .Where(l => entryIds.Contains(l.JournalEntryId))
            .ToListAsync(ct);

        var grouped = lines
            .GroupBy(l => l.AccountCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (Debit: g.Sum(x => x.Debit), Credit: g.Sum(x => x.Credit)),
                StringComparer.OrdinalIgnoreCase);

        var rows = new List<TrialBalanceRowDto>();
        decimal grandDebit = 0m;
        decimal grandCredit = 0m;

        foreach (var account in accounts)
        {
            var (debit, credit) = grouped.TryGetValue(account.Code, out var sums) ? sums : (0m, 0m);
            grandDebit += debit;
            grandCredit += credit;

            rows.Add(new TrialBalanceRowDto(
                account.Code,
                account.Name,
                account.Type.ToString(),
                decimal.Round(debit, 2, MidpointRounding.ToEven),
                decimal.Round(credit, 2, MidpointRounding.ToEven),
                decimal.Round(account.CurrentBalance, 2, MidpointRounding.ToEven)));
        }

        var currency = accounts.FirstOrDefault()?.Currency ?? "TRY";
        return new TrialBalanceDto(
            DateTime.UtcNow,
            currency,
            decimal.Round(grandDebit, 2, MidpointRounding.ToEven),
            decimal.Round(grandCredit, 2, MidpointRounding.ToEven),
            grandDebit == grandCredit,
            rows);
    }

    private static JournalEntryDto ToDto(JournalEntry e) =>
        new(
            e.Id,
            e.EntryNumber,
            e.ReferenceNumber,
            e.SourceModule,
            e.SourceEntityId,
            e.Description,
            e.Currency,
            e.EntryDateUtc,
            e.EntryType.ToString(),
            e.Status.ToString(),
            e.TotalDebit,
            e.TotalCredit,
            e.ReversesEntryId,
            e.ReversedByEntryId,
            e.ReversalReason,
            e.CreatedAtUtc,
            e.Lines.Select(l => new JournalEntryLineDto(
                l.Id,
                l.AccountCode,
                l.AccountName,
                l.Debit,
                l.Credit,
                l.Description)).ToList());
}
