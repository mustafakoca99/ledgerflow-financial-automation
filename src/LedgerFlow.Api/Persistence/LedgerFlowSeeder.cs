using LedgerFlow.Modules.Approvals.Domain;
using LedgerFlow.Modules.Audit.Domain;
using LedgerFlow.Modules.Identity.Application;
using LedgerFlow.Modules.Identity.Domain;
using LedgerFlow.Modules.Invoices.Domain;
using LedgerFlow.Modules.Ledger.Domain;
using LedgerFlow.Modules.Payments.Domain;
using LedgerFlow.Modules.Reconciliation.Domain;
using LedgerFlow.Shared.Contracts;
using LedgerFlow.Shared.Domain;
using LedgerFlow.Shared.Outbox;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Api.Persistence;

public static class LedgerFlowSeeder
{
    public const string DemoPassword = "LedgerFlow123!";

    public static async Task SeedAsync(LedgerFlowDbContext db, IPasswordHasher passwordHasher, CancellationToken ct = default)
    {
        if (await db.Companies.AnyAsync(ct))
            return;

        var companyIban = IbanValidator.GenerateValidIban("TR", "0006200012345678901234");
        var company = Company.Create(
            "Anatolia Precision Technologies A.S.",
            "3240987654",
            "TRY",
            companyIban);
        db.Companies.Add(company);

        var pwHash = passwordHasher.Hash(DemoPassword);

        var admin = AppUser.Create(company.Id, "admin@ledgerflow.io", "Mustafa Yilmaz", pwHash, [LedgerFlowRoles.Admin, LedgerFlowRoles.CFO]);
        var accountant = AppUser.Create(company.Id, "accountant@ledgerflow.io", "Ayse Demir", pwHash, [LedgerFlowRoles.Accountant]);
        var manager = AppUser.Create(company.Id, "manager@ledgerflow.io", "Mehmet Kaya", pwHash, [LedgerFlowRoles.Manager]);
        var director = AppUser.Create(company.Id, "director@ledgerflow.io", "Zeynep Arslan", pwHash, [LedgerFlowRoles.FinanceDirector]);
        var cfo = AppUser.Create(company.Id, "cfo@ledgerflow.io", "Can Ozturk", pwHash, [LedgerFlowRoles.CFO]);
        var auditor = AppUser.Create(company.Id, "auditor@ledgerflow.io", "Elif Sahin", pwHash, [LedgerFlowRoles.Auditor]);

        db.Users.AddRange(admin, accountant, manager, director, cfo, auditor);

        // Chart of Accounts
        var cash = LedgerAccount.Create(company.Id, StandardAccountCodes.CashAndBank, "Cash & Corporate Bank", AccountType.Asset, "TRY");
        var ar = LedgerAccount.Create(company.Id, StandardAccountCodes.AccountsReceivable, "Accounts Receivable", AccountType.Asset, "TRY");
        var vat = LedgerAccount.Create(company.Id, StandardAccountCodes.InputVatReceivable, "Input VAT Receivable (KDV)", AccountType.Asset, "TRY");
        var ap = LedgerAccount.Create(company.Id, StandardAccountCodes.AccountsPayable, "Accounts Payable", AccountType.Liability, "TRY");
        var accrued = LedgerAccount.Create(company.Id, StandardAccountCodes.AccruedExpenses, "Accrued Operating Expenses", AccountType.Liability, "TRY");
        var suspense = LedgerAccount.Create(company.Id, StandardAccountCodes.ReconciliationSuspense, "Reconciliation Suspense", AccountType.Liability, "TRY");
        var equity = LedgerAccount.Create(company.Id, StandardAccountCodes.RetainedEarnings, "Paid-in Capital & Retained Earnings", AccountType.Equity, "TRY");
        var revenue = LedgerAccount.Create(company.Id, StandardAccountCodes.OperatingRevenue, "Operating Revenue", AccountType.Revenue, "TRY");
        var opex = LedgerAccount.Create(company.Id, StandardAccountCodes.OperatingExpense, "General Operating Expense", AccountType.Expense, "TRY");
        var vendorExp = LedgerAccount.Create(company.Id, StandardAccountCodes.VendorServicesExpense, "Vendor Services & Cloud Expense", AccountType.Expense, "TRY");
        var bankFee = LedgerAccount.Create(company.Id, StandardAccountCodes.BankFeeExpense, "Bank Wire & Transfer Fees", AccountType.Expense, "TRY");

        db.LedgerAccounts.AddRange(cash, ar, vat, ap, accrued, suspense, equity, revenue, opex, vendorExp, bankFee);

        // Multi-Stage Approval Rules
        var tier1 = ApprovalRule.Create(company.Id, "Tier 1 — Operational (< 15,000 TRY)", 0m, 15_000m, [LedgerFlowRoles.Manager], 1);
        var tier2 = ApprovalRule.Create(company.Id, "Tier 2 — Departmental (15,000 - 75,000 TRY)", 15_000.01m, 75_000m, [LedgerFlowRoles.Manager, LedgerFlowRoles.FinanceDirector], 2);
        var tier3 = ApprovalRule.Create(company.Id, "Tier 3 — Executive (> 75,000 TRY)", 75_000.01m, null, [LedgerFlowRoles.Manager, LedgerFlowRoles.FinanceDirector, LedgerFlowRoles.CFO], 3);
        db.ApprovalRules.AddRange(tier1, tier2, tier3);

        var now = DateTime.UtcNow;

        // Opening Balance Journal Entry (DR Cash 2,500,000 / CR Retained Earnings 2,500,000)
        var jeOpening = JournalEntry.Post(
            company.Id,
            "JE-20261201-00001",
            "OPENING-2026",
            "Ledger",
            null,
            "Opening treasury bank balance & operating capital",
            "TRY",
            now.AddDays(-14),
            admin.Id,
            [
                (cash, 2_500_000m, 0m, "Opening corporate bank balance"),
                (equity, 0m, 2_500_000m, "Paid-in treasury working capital")
            ]);
        cash.ApplyMovement(2_500_000m, 0m);
        equity.ApplyMovement(0m, 2_500_000m);
        db.JournalEntries.Add(jeOpening);

        // Valid deterministic Vendor IBANs (ISO-7064 MOD-97 compliant)
        var cloudScaleIban = IbanValidator.GenerateValidIban("TR", "0006400099887766554433");
        var bosphorusIban = IbanValidator.GenerateValidIban("TR", "0001000022334455667788");
        var nordicIban = IbanValidator.GenerateValidIban("DE", "370400440532013000");
        var apexIban = IbanValidator.GenerateValidIban("TR", "0004600055443322110099");
        var marmaraIban = IbanValidator.GenerateValidIban("TR", "0006700011223344556677");

        // --- Invoice 1: Paid & Auto-Reconciled (CloudScale Infrastructure, 36,000 TRY) ---
        var inv1 = Invoice.Create(
            company.Id, "INV-2026-1001", "CloudScale Infrastructure Ltd.", "8110445566", cloudScaleIban, "TRY",
            now.AddDays(-12), now.AddDays(18), "Q4 Kubernetes cluster & managed PostgreSQL hosting", accountant.Id,
            [("Production Cloud Cluster & Managed DB", 1m, 30_000m, 20m, StandardAccountCodes.VendorServicesExpense)]);
        inv1.Submit();
        var wf1 = ApprovalWorkflow.Start(company.Id, inv1.Id, inv1.InvoiceNumber, inv1.VendorName, inv1.TotalAmount, inv1.Currency, accountant.Id, tier2.Name, tier2.GetRequiredRoles());
        inv1.MarkPendingApproval(wf1.Id);
        wf1.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Infrastructure budget verified.");
        wf1.ApproveCurrentStep(director.Id, director.Email, director.GetRoles(), "Approved for settlement.");

        var jeInv1Accrual = JournalEntry.Post(
            company.Id, "JE-20261203-00002", $"AP-{inv1.InvoiceNumber}", "Invoices", inv1.Id,
            $"Invoice approval accrual for {inv1.VendorName} ({inv1.InvoiceNumber})", "TRY", now.AddDays(-10), director.Id,
            [
                (vendorExp, 30_000m, 0m, "CloudScale hosting net expense"),
                (vat, 6_000m, 0m, "Input VAT 20%"),
                (ap, 0m, 36_000m, "Accounts Payable accrual")
            ]);
        vendorExp.ApplyMovement(30_000m, 0m);
        vat.ApplyMovement(6_000m, 0m);
        ap.ApplyMovement(0m, 36_000m);
        inv1.MarkApproved(jeInv1Accrual.Id);

        var pay1 = PaymentOrder.Create(
            company.Id, "PAY-20261204-00001", "seed-idemp-pay-1001", inv1.Id, inv1.InvoiceNumber,
            inv1.VendorName, inv1.VendorIban, inv1.TotalAmount, inv1.Currency, PaymentMethod.Eft, now.AddDays(-9), accountant.Id);
        var jePay1 = JournalEntry.Post(
            company.Id, "JE-20261204-00003", pay1.PaymentReference, "Payments", pay1.Id,
            $"Vendor payment settlement to {pay1.BeneficiaryName}", "TRY", now.AddDays(-9), accountant.Id,
            [
                (ap, 36_000m, 0m, "Clear AP for INV-2026-1001"),
                (cash, 0m, 36_000m, $"Bank transfer {pay1.PaymentReference}")
            ]);
        ap.ApplyMovement(36_000m, 0m);
        cash.ApplyMovement(0m, 36_000m);
        pay1.MarkExecuted(jePay1.Id, now.AddDays(-9));
        inv1.MarkPaid(pay1.Id, now.AddDays(-9));

        // --- Invoice 2: Paid, Bank debited +45 TRY wire fee -> AmountMismatch Discrepancy ---
        var inv2 = Invoice.Create(
            company.Id, "INV-2026-1002", "Bosphorus Logistics A.S.", "5220998877", bosphorusIban, "TRY",
            now.AddDays(-10), now.AddDays(5), "Hardware delivery & customs freight", accountant.Id,
            [("Server Rack Freight & Insurance", 1m, 12_000m, 20m, StandardAccountCodes.OperatingExpense)]);
        inv2.Submit();
        var wf2 = ApprovalWorkflow.Start(company.Id, inv2.Id, inv2.InvoiceNumber, inv2.VendorName, inv2.TotalAmount, inv2.Currency, accountant.Id, tier1.Name, tier1.GetRequiredRoles());
        inv2.MarkPendingApproval(wf2.Id);
        wf2.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Delivery note confirmed.");

        var jeInv2Accrual = JournalEntry.Post(
            company.Id, "JE-20261205-00004", $"AP-{inv2.InvoiceNumber}", "Invoices", inv2.Id,
            $"Invoice approval accrual for {inv2.VendorName} ({inv2.InvoiceNumber})", "TRY", now.AddDays(-8), manager.Id,
            [
                (opex, 12_000m, 0m, "Bosphorus freight expense"),
                (vat, 2_400m, 0m, "Input VAT 20%"),
                (ap, 0m, 14_400m, "Accounts Payable accrual")
            ]);
        opex.ApplyMovement(12_000m, 0m);
        vat.ApplyMovement(2_400m, 0m);
        ap.ApplyMovement(0m, 14_400m);
        inv2.MarkApproved(jeInv2Accrual.Id);

        var pay2 = PaymentOrder.Create(
            company.Id, "PAY-20261206-00002", "seed-idemp-pay-1002", inv2.Id, inv2.InvoiceNumber,
            inv2.VendorName, inv2.VendorIban, inv2.TotalAmount, inv2.Currency, PaymentMethod.WireTransfer, now.AddDays(-6), accountant.Id);
        var jePay2 = JournalEntry.Post(
            company.Id, "JE-20261206-00005", pay2.PaymentReference, "Payments", pay2.Id,
            $"Vendor payment settlement to {pay2.BeneficiaryName}", "TRY", now.AddDays(-6), accountant.Id,
            [
                (ap, 14_400m, 0m, "Clear AP for INV-2026-1002"),
                (cash, 0m, 14_400m, $"Bank transfer {pay2.PaymentReference}")
            ]);
        ap.ApplyMovement(14_400m, 0m);
        cash.ApplyMovement(0m, 14_400m);
        pay2.MarkExecuted(jePay2.Id, now.AddDays(-6));
        inv2.MarkPaid(pay2.Id, now.AddDays(-6));

        // --- Invoice 3: High-Value Tier 3 Pending Approval (Manager approved, awaiting FinanceDirector -> CFO) ---
        var inv3 = Invoice.Create(
            company.Id, "INV-2026-1003", "Nordic Security Audit GmbH", "DE299881122", nordicIban, "TRY",
            now.AddDays(-5), now.AddDays(25), "Annual PCI-DSS & SOC2 Penetration Testing Engagement", accountant.Id,
            [
                ("PCI-DSS Infrastructure Audit", 1m, 52_000m, 20m, StandardAccountCodes.VendorServicesExpense),
                ("SOC2 Type II Penetration Test", 1m, 25_000m, 20m, StandardAccountCodes.VendorServicesExpense)
            ]);
        inv3.Submit();
        var wf3 = ApprovalWorkflow.Start(company.Id, inv3.Id, inv3.InvoiceNumber, inv3.VendorName, inv3.TotalAmount, inv3.Currency, accountant.Id, tier3.Name, tier3.GetRequiredRoles());
        inv3.MarkPendingApproval(wf3.Id);
        wf3.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Scope & deliverables verified by security lead.");

        // --- Invoice 4: Approved & Ready for Idempotent Payment (Overdue by 2 days to show Aging!) ---
        var inv4 = Invoice.Create(
            company.Id, "INV-2026-1004", "Apex ERP Consulting A.S.", "6140332211", apexIban, "TRY",
            now.AddDays(-20), now.AddDays(-2), "Ledger integration & treasury API consulting", accountant.Id,
            [("Senior ERP Architect Retainer", 40m, 500m, 20m, StandardAccountCodes.VendorServicesExpense)]);
        inv4.Submit();
        var wf4 = ApprovalWorkflow.Start(company.Id, inv4.Id, inv4.InvoiceNumber, inv4.VendorName, inv4.TotalAmount, inv4.Currency, accountant.Id, tier2.Name, tier2.GetRequiredRoles());
        inv4.MarkPendingApproval(wf4.Id);
        wf4.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Timesheets approved.");
        wf4.ApproveCurrentStep(director.Id, director.Email, director.GetRoles(), "Ready for payment batch.");

        var jeInv4Accrual = JournalEntry.Post(
            company.Id, "JE-20261207-00006", $"AP-{inv4.InvoiceNumber}", "Invoices", inv4.Id,
            $"Invoice approval accrual for {inv4.VendorName} ({inv4.InvoiceNumber})", "TRY", now.AddDays(-4), director.Id,
            [
                (vendorExp, 20_000m, 0m, "ERP consulting retainer"),
                (vat, 4_000m, 0m, "Input VAT 20%"),
                (ap, 0m, 24_000m, "Accounts Payable accrual")
            ]);
        vendorExp.ApplyMovement(20_000m, 0m);
        vat.ApplyMovement(4_000m, 0m);
        ap.ApplyMovement(0m, 24_000m);
        inv4.MarkApproved(jeInv4Accrual.Id);

        // --- Invoice 5: Draft ready to submit ---
        var inv5 = Invoice.Create(
            company.Id, "INV-2026-1005", "Marmara Office & Equipment Ltd.", "7350112233", marmaraIban, "TRY",
            now.AddDays(-1), now.AddDays(29), "Ergonomic monitors & conference room audio", accountant.Id,
            [("4K Ultrawide Monitors", 2m, 3_500m, 20m, StandardAccountCodes.OperatingExpense)]);

        db.Invoices.AddRange(inv1, inv2, inv3, inv4, inv5);
        db.ApprovalWorkflows.AddRange(wf1, wf2, wf3, wf4);
        db.JournalEntries.AddRange(jeInv1Accrual, jePay1, jeInv2Accrual, jePay2, jeInv4Accrual);
        db.PaymentOrders.AddRange(pay1, pay2);

        // --- Bank Statement Import & Automated Reconciliation Demo ---
        var stmtImport = BankStatementImport.Create(company.Id, "garanti_corporate_dec2026.csv", "Garanti BBVA Corporate", companyIban, 3, 0, accountant.Id);
        var btx1 = BankTransaction.Create(
            company.Id, stmtImport.Id, "BNK-TX-9901", now.AddDays(-9), 36_000m, "TRY",
            BankTransactionDirection.Debit, "CloudScale Infrastructure Ltd.", cloudScaleIban, "EFT PAY-20261204-00001 INV-2026-1001");
        var btx2 = BankTransaction.Create(
            company.Id, stmtImport.Id, "BNK-TX-9902", now.AddDays(-6), 14_445m, "TRY",
            BankTransactionDirection.Debit, "Bosphorus Logistics A.S.", bosphorusIban, "WIRE PAY-20261206-00002 INCL 45 TRY FEE");
        var btx3 = BankTransaction.Create(
            company.Id, stmtImport.Id, "BNK-TX-9903", now.AddDays(-3), 3_250m, "TRY",
            BankTransactionDirection.Debit, "Unknown SaaS Charge USD-CONV", IbanValidator.GenerateValidIban("TR", "0001500088776655443322"), "CARD AUTO DEBIT REF-88291");

        var match1 = ReconciliationMatch.Create(
            company.Id, btx1.Id, pay1.Id, inv1.Id, pay1.PaymentReference,
            btx1.Amount, pay1.Amount, 1.00m, "ExactReferenceAndAmount", "AutoMatchingEngine");
        btx1.MarkAutoMatched(pay1.Id, 1.00m, "ExactReferenceAndAmount");
        pay1.MarkReconciled(match1.Id);

        btx2.FlagDiscrepancy(
            "AmountMismatch",
            "Bank debited 14,445.00 TRY vs Payment PAY-20261206-00002 (14,400.00 TRY). Variance: +45.00 TRY.",
            45.00m,
            pay2.Id);

        btx3.FlagDiscrepancy(
            "UnmatchedBankDebit",
            "Bank debit 'BNK-TX-9903' (3,250.00 TRY to Unknown SaaS Charge USD-CONV) has no matching payment instruction in LedgerFlow.",
            3_250.00m);

        stmtImport.UpdateMatchingStats(1, 2);

        db.BankStatementImports.Add(stmtImport);
        db.BankTransactions.AddRange(btx1, btx2, btx3);
        db.ReconciliationMatches.Add(match1);

        // Seed Cryptographically Chained Audit Trail
        var audit1 = AuditEntry.Create(1, company.Id, "Ledger", "OpeningBalancePosted", nameof(JournalEntry), jeOpening.Id.ToString(), admin.Id, admin.Email, "Admin,CFO", null, "{\"entryNumber\":\"JE-20261201-00001\",\"totalDebit\":2500000}", "Initial treasury capitalization", "seed-001", "127.0.0.1", AuditEntry.GenesisHash);
        var audit2 = AuditEntry.Create(2, company.Id, "Invoices", "InvoiceApproved", nameof(Invoice), inv1.Id.ToString(), director.Id, director.Email, "FinanceDirector", "{\"status\":\"PendingApproval\"}", "{\"status\":\"Approved\",\"invoiceNumber\":\"INV-2026-1001\"}", "Tier 2 approval completed", "seed-002", "127.0.0.1", audit1.EntryHash);
        var audit3 = AuditEntry.Create(3, company.Id, "Payments", "PaymentExecuted", nameof(PaymentOrder), pay1.Id.ToString(), accountant.Id, accountant.Email, "Accountant", "{\"status\":\"Authorized\"}", "{\"status\":\"Executed\",\"reference\":\"PAY-20261204-00001\",\"amount\":36000}", "Idempotent settlement posted", "seed-003", "127.0.0.1", audit2.EntryHash);
        var audit4 = AuditEntry.Create(4, company.Id, "Reconciliation", "ReconciliationMatchingExecuted", nameof(BankStatementImport), stmtImport.Id.ToString(), accountant.Id, accountant.Email, "Accountant", null, "{\"matched\":1,\"discrepancies\":2}", "Automated bank statement matching", "seed-004", "127.0.0.1", audit3.EntryHash);
        db.AuditEntries.AddRange(audit1, audit2, audit3, audit4);

        // Seed Processed Outbox Message to display event pipeline health
        var outboxSeed = OutboxMessage.Create("reconciliation.matching_completed", "{\"matched\":1,\"discrepancies\":2}", "seed-004");
        outboxSeed.MarkProcessed();
        db.OutboxMessages.Add(outboxSeed);

        await db.SaveChangesAsync(ct);
    }
}
