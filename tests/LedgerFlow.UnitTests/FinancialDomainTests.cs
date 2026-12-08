using LedgerFlow.Modules.Approvals.Domain;
using LedgerFlow.Modules.Audit.Domain;
using LedgerFlow.Modules.Ledger.Domain;
using LedgerFlow.Modules.Reconciliation.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using Xunit;

namespace LedgerFlow.UnitTests;

public sealed class FinancialDomainTests
{
    [Fact]
    public void Money_UsesBankersRoundingAndEnforcesCurrencySafety()
    {
        var a = Money.Of(100.12555m, "TRY");
        var b = Money.Of(25.00445m, "try");
        var sum = a + b;

        Assert.Equal("TRY", sum.Currency);
        Assert.Equal(125.1300m, sum.Amount);

        var usd = Money.Of(10m, "USD");
        Assert.Throws<DomainException>(() => a + usd);
        Assert.Throws<DomainException>(() => Money.Of(10m, "XYZ"));
    }

    [Fact]
    public void IbanValidator_ValidatesIso7064Mod97Checksum()
    {
        var validTr = IbanValidator.GenerateValidIban("TR", "0006200012345678901234");
        Assert.True(IbanValidator.IsValid(validTr, out var err));
        Assert.Null(err);

        // Corrupt last digit -> must fail MOD-97
        var corrupted = validTr[..^1] + (validTr[^1] == '9' ? '0' : '9');
        Assert.False(IbanValidator.IsValid(corrupted, out var modErr));
        Assert.Contains("MOD-97", modErr);
    }

    [Fact]
    public void DoubleEntryLedger_RejectsUnbalancedJournalAndPreservesImmutability()
    {
        var companyId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var cash = LedgerAccount.Create(companyId, "1020", "Cash", AccountType.Asset, "TRY");
        var ap = LedgerAccount.Create(companyId, "2000", "Accounts Payable", AccountType.Liability, "TRY");

        // Unbalanced entry must be rejected
        var ex = Assert.Throws<DomainException>(() =>
            JournalEntry.Post(
                companyId, "JE-001", "REF-1", "Payments", null, "Unbalanced test", "TRY", DateTime.UtcNow, userId,
                [
                    (ap, 1000m, 0m, "AP Debit"),
                    (cash, 0m, 999.99m, "Cash Credit short by 1 cent")
                ]));
        Assert.Equal("UNBALANCED_JOURNAL_ENTRY", ex.Code);

        // Balanced entry succeeds
        var entry = JournalEntry.Post(
            companyId, "JE-002", "REF-2", "Payments", null, "Balanced settlement", "TRY", DateTime.UtcNow, userId,
            [
                (ap, 1000m, 0m, "Clear AP"),
                (cash, 0m, 1000m, "Wire cash")
            ]);

        Assert.Equal(1000m, entry.TotalDebit);
        Assert.Equal(1000m, entry.TotalCredit);

        // Mark reversed once succeeds, second time throws ConflictException
        var reversalId = Guid.NewGuid();
        entry.MarkReversedBy(reversalId, "Duplicate wire");
        Assert.Equal(JournalEntryStatus.Reversed, entry.Status);
        Assert.Throws<ConflictException>(() => entry.MarkReversedBy(Guid.NewGuid(), "Double reversal"));
    }

    [Fact]
    public void ApprovalWorkflow_EnforcesSegregationOfDutiesAndMultiStageEscalation()
    {
        var companyId = Guid.NewGuid();
        var creatorId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var directorId = Guid.NewGuid();

        var workflow = ApprovalWorkflow.Start(
            companyId, Guid.NewGuid(), "INV-900", "Vendor Co", 50_000m, "TRY", creatorId,
            "Tier 2", [LedgerFlowRoles.Manager, LedgerFlowRoles.FinanceDirector]);

        // Segregation of Duties: Creator cannot approve their own invoice even with Manager role
        Assert.Throws<ForbiddenException>(() =>
            workflow.ApproveCurrentStep(creatorId, "creator@co.com", [LedgerFlowRoles.Manager], "Self approve"));

        // Wrong role cannot approve Step 1
        Assert.Throws<ForbiddenException>(() =>
            workflow.ApproveCurrentStep(directorId, "dir@co.com", [LedgerFlowRoles.FinanceDirector], "Skipping manager"));

        // Manager approves Step 1 -> escalates to Step 2
        var completedStep1 = workflow.ApproveCurrentStep(managerId, "mgr@co.com", [LedgerFlowRoles.Manager], "OK");
        Assert.False(completedStep1);
        Assert.Equal(2, workflow.CurrentStepOrder);
        Assert.Equal(ApprovalWorkflowStatus.InProgress, workflow.Status);

        // FinanceDirector approves Step 2 -> fully approved
        var completedStep2 = workflow.ApproveCurrentStep(directorId, "dir@co.com", [LedgerFlowRoles.FinanceDirector], "Approved");
        Assert.True(completedStep2);
        Assert.Equal(ApprovalWorkflowStatus.Approved, workflow.Status);
    }

    [Fact]
    public void ReconciliationMatchingEngine_MatchesExactReferenceIbanAndFlagsDiscrepancies()
    {
        var companyId = Guid.NewGuid();
        var importId = Guid.NewGuid();
        var vendorIban = IbanValidator.GenerateValidIban("TR", "0006400099887766554433");
        var now = DateTime.UtcNow;

        var p1 = new PaymentReconciliationCandidateDto(Guid.NewGuid(), "PAY-2026-0001", Guid.NewGuid(), "INV-100", "Cloud Co", vendorIban, 10_000m, "TRY", now, "Executed", false);
        var p2 = new PaymentReconciliationCandidateDto(Guid.NewGuid(), "PAY-2026-0002", Guid.NewGuid(), "INV-200", "Freight Co", vendorIban, 5_000m, "TRY", now, "Executed", false);
        var p3 = new PaymentReconciliationCandidateDto(Guid.NewGuid(), "PAY-2026-0003", Guid.NewGuid(), "INV-300", "Audit Co", vendorIban, 7_500m, "TRY", now, "Executed", false);

        var txExact = BankTransaction.Create(companyId, importId, "TX-1", now, 10_000m, "TRY", BankTransactionDirection.Debit, "Cloud Co", vendorIban, "EFT PAY-2026-0001");
        var txIban = BankTransaction.Create(companyId, importId, "TX-2", now.AddDays(2), 5_000m, "TRY", BankTransactionDirection.Debit, "Freight Co", vendorIban, "BANK TRANSFER NO REF");
        var txMismatch = BankTransaction.Create(companyId, importId, "TX-3", now, 7_550m, "TRY", BankTransactionDirection.Debit, "Audit Co", vendorIban, "WIRE PAY-2026-0003 INCL FEE");
        var txUnknown = BankTransaction.Create(companyId, importId, "TX-4", now, 999m, "TRY", BankTransactionDirection.Debit, "Mystery Merchant", "", "UNKNOWN CHARGE");

        var engine = new ReconciliationMatchingEngine();
        var decisions = engine.Evaluate([txExact, txIban, txMismatch, txUnknown], [p1, p2, p3]);

        var d1 = decisions.Single(d => d.BankTransaction.ExternalTransactionId == "TX-1");
        Assert.Equal("ExactReferenceAndAmount", d1.Strategy);
        Assert.Equal(1.00m, d1.Confidence);
        Assert.Equal(p1.PaymentOrderId, d1.MatchedPayment?.PaymentOrderId);

        var d2 = decisions.Single(d => d.BankTransaction.ExternalTransactionId == "TX-2");
        Assert.Equal("IbanAmountAndDateWindow", d2.Strategy);
        Assert.Equal(0.90m, d2.Confidence);

        var d3 = decisions.Single(d => d.BankTransaction.ExternalTransactionId == "TX-3");
        Assert.Equal("AmountMismatch", d3.DiscrepancyType);
        Assert.Equal(50m, d3.VarianceAmount);

        var d4 = decisions.Single(d => d.BankTransaction.ExternalTransactionId == "TX-4");
        Assert.Equal("UnmatchedBankDebit", d4.DiscrepancyType);
    }

    [Fact]
    public void AuditEntry_Sha256HashChainIsDeterministic()
    {
        var companyId = Guid.NewGuid();
        var e1 = AuditEntry.Create(1, companyId, "Payments", "PaymentExecuted", "PaymentOrder", "1", Guid.NewGuid(), "a@b.com", "Accountant", null, "{\"amount\":100}", null, "c1", "127.0.0.1", AuditEntry.GenesisHash);
        var e2 = AuditEntry.Create(2, companyId, "Ledger", "JournalPosted", "JournalEntry", "2", Guid.NewGuid(), "a@b.com", "Accountant", null, "{\"debit\":100}", null, "c1", "127.0.0.1", e1.EntryHash);

        Assert.Equal(e1.EntryHash, e1.ComputeExpectedHash());
        Assert.Equal(e1.EntryHash, e2.PreviousHash);
        Assert.Equal(64, e2.EntryHash.Length);
    }
}
