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
        var company = Company.Create("LedgerFlow", "0000000001", "TRY", companyIban);
        db.Companies.Add(company);

        var pwHash = passwordHasher.Hash(DemoPassword);

        var admin = AppUser.Create(company.Id, "admin@ledgerflow.io", "Yönetici", pwHash, [LedgerFlowRoles.Admin, LedgerFlowRoles.CFO]);
        var accountant = AppUser.Create(company.Id, "accountant@ledgerflow.io", "Muhasebeci", pwHash, [LedgerFlowRoles.Accountant]);
        var manager = AppUser.Create(company.Id, "manager@ledgerflow.io", "Müdür", pwHash, [LedgerFlowRoles.Manager]);
        var director = AppUser.Create(company.Id, "director@ledgerflow.io", "Finans Direktörü", pwHash, [LedgerFlowRoles.FinanceDirector]);
        var cfo = AppUser.Create(company.Id, "cfo@ledgerflow.io", "CFO", pwHash, [LedgerFlowRoles.CFO]);
        var auditor = AppUser.Create(company.Id, "auditor@ledgerflow.io", "Denetçi", pwHash, [LedgerFlowRoles.Auditor]);

        db.Users.AddRange(admin, accountant, manager, director, cfo, auditor);

        // Hesap Planı (Chart of Accounts)
        var cash = LedgerAccount.Create(company.Id, StandardAccountCodes.CashAndBank, "Kasa ve Bankalar", AccountType.Asset, "TRY");
        var ar = LedgerAccount.Create(company.Id, StandardAccountCodes.AccountsReceivable, "Alıcılar / Alacaklar", AccountType.Asset, "TRY");
        var vat = LedgerAccount.Create(company.Id, StandardAccountCodes.InputVatReceivable, "İndirilecek KDV", AccountType.Asset, "TRY");
        var ap = LedgerAccount.Create(company.Id, StandardAccountCodes.AccountsPayable, "Satıcılar (Ödenecek Borçlar)", AccountType.Liability, "TRY");
        var accrued = LedgerAccount.Create(company.Id, StandardAccountCodes.AccruedExpenses, "Gider Tahakkukları", AccountType.Liability, "TRY");
        var suspense = LedgerAccount.Create(company.Id, StandardAccountCodes.ReconciliationSuspense, "Mutabakat Geçici Hesabı", AccountType.Liability, "TRY");
        var equity = LedgerAccount.Create(company.Id, StandardAccountCodes.RetainedEarnings, "Sermaye ve Geçmiş Yıl Karları", AccountType.Equity, "TRY");
        var revenue = LedgerAccount.Create(company.Id, StandardAccountCodes.OperatingRevenue, "Faaliyet Gelirleri", AccountType.Revenue, "TRY");
        var opex = LedgerAccount.Create(company.Id, StandardAccountCodes.OperatingExpense, "Genel Yönetim Giderleri", AccountType.Expense, "TRY");
        var vendorExp = LedgerAccount.Create(company.Id, StandardAccountCodes.VendorServicesExpense, "Tedarikçi Hizmet Giderleri", AccountType.Expense, "TRY");
        var bankFee = LedgerAccount.Create(company.Id, StandardAccountCodes.BankFeeExpense, "Banka Masraf ve Komisyonları", AccountType.Expense, "TRY");

        db.LedgerAccounts.AddRange(cash, ar, vat, ap, accrued, suspense, equity, revenue, opex, vendorExp, bankFee);

        // Çok Aşamalı Onay Kuralları
        var tier1 = ApprovalRule.Create(company.Id, "1. Kademe — Operasyonel (< 15.000 TRY)", 0m, 15_000m, [LedgerFlowRoles.Manager], 1);
        var tier2 = ApprovalRule.Create(company.Id, "2. Kademe — Departman (15.000 - 75.000 TRY)", 15_000.01m, 75_000m, [LedgerFlowRoles.Manager, LedgerFlowRoles.FinanceDirector], 2);
        var tier3 = ApprovalRule.Create(company.Id, "3. Kademe — Üst Yönetim (> 75.000 TRY)", 75_000.01m, null, [LedgerFlowRoles.Manager, LedgerFlowRoles.FinanceDirector, LedgerFlowRoles.CFO], 3);
        db.ApprovalRules.AddRange(tier1, tier2, tier3);

        var now = DateTime.UtcNow;

        // Açılış Bakiyesi Yevmiye Kaydı
        var jeOpening = JournalEntry.Post(
            company.Id,
            "JE-20261201-00001",
            "ACILIS-2026",
            "Ledger",
            null,
            "Açılış banka bakiyesi ve işletme sermayesi",
            "TRY",
            now.AddDays(-14),
            admin.Id,
            [
                (cash, 2_500_000m, 0m, "Açılış kurumsal banka bakiyesi"),
                (equity, 0m, 2_500_000m, "Ödenmiş işletme sermayesi")
            ]);
        cash.ApplyMovement(2_500_000m, 0m);
        equity.ApplyMovement(0m, 2_500_000m);
        db.JournalEntries.Add(jeOpening);

        // Geçerli ISO-7064 MOD-97 IBAN'lar
        var ibanA = IbanValidator.GenerateValidIban("TR", "0006400099887766554433");
        var ibanB = IbanValidator.GenerateValidIban("TR", "0001000022334455667788");
        var ibanC = IbanValidator.GenerateValidIban("DE", "370400440532013000");
        var ibanD = IbanValidator.GenerateValidIban("TR", "0004600055443322110099");
        var ibanE = IbanValidator.GenerateValidIban("TR", "0006700011223344556677");

        // --- Fatura 1: Ödendi ve Otomatik Mutabık (Tedarikçi A, 36.000 TRY) ---
        var inv1 = Invoice.Create(
            company.Id, "INV-2026-1001", "Tedarikçi A", "1000000001", ibanA, "TRY",
            now.AddDays(-12), now.AddDays(18), "Bulut sunucu ve yönetilen veritabanı hizmeti", accountant.Id,
            [("Bulut Altyapı ve Yönetilen Veritabanı", 1m, 30_000m, 20m, StandardAccountCodes.VendorServicesExpense)]);
        inv1.Submit();
        var wf1 = ApprovalWorkflow.Start(company.Id, inv1.Id, inv1.InvoiceNumber, inv1.VendorName, inv1.TotalAmount, inv1.Currency, accountant.Id, tier2.Name, tier2.GetRequiredRoles());
        inv1.MarkPendingApproval(wf1.Id);
        wf1.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Altyapı bütçesi doğrulandı.");
        wf1.ApproveCurrentStep(director.Id, director.Email, director.GetRoles(), "Ödeme için onaylandı.");

        var jeInv1Accrual = JournalEntry.Post(
            company.Id, "JE-20261203-00002", $"AP-{inv1.InvoiceNumber}", "Invoices", inv1.Id,
            $"Fatura onay tahakkuku — {inv1.VendorName} ({inv1.InvoiceNumber})", "TRY", now.AddDays(-10), director.Id,
            [
                (vendorExp, 30_000m, 0m, "Tedarikçi A hizmet gideri"),
                (vat, 6_000m, 0m, "İndirilecek KDV %20"),
                (ap, 0m, 36_000m, "Satıcılar tahakkuku")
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
            $"Tedarikçi ödeme mahsubu — {pay1.BeneficiaryName}", "TRY", now.AddDays(-9), accountant.Id,
            [
                (ap, 36_000m, 0m, "INV-2026-1001 borç kapatma"),
                (cash, 0m, 36_000m, $"Banka transferi {pay1.PaymentReference}")
            ]);
        ap.ApplyMovement(36_000m, 0m);
        cash.ApplyMovement(0m, 36_000m);
        pay1.MarkExecuted(jePay1.Id, now.AddDays(-9));
        inv1.MarkPaid(pay1.Id, now.AddDays(-9));

        // --- Fatura 2: Ödendi, Banka +45 TRY havale komisyonu kesti -> Tutar Uyuşmazlığı ---
        var inv2 = Invoice.Create(
            company.Id, "INV-2026-1002", "Tedarikçi B", "1000000002", ibanB, "TRY",
            now.AddDays(-10), now.AddDays(5), "Donanım nakliye ve lojistik hizmeti", accountant.Id,
            [("Sunucu Nakliye ve Sigorta", 1m, 12_000m, 20m, StandardAccountCodes.OperatingExpense)]);
        inv2.Submit();
        var wf2 = ApprovalWorkflow.Start(company.Id, inv2.Id, inv2.InvoiceNumber, inv2.VendorName, inv2.TotalAmount, inv2.Currency, accountant.Id, tier1.Name, tier1.GetRequiredRoles());
        inv2.MarkPendingApproval(wf2.Id);
        wf2.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Teslimat irsaliyesi onaylandı.");

        var jeInv2Accrual = JournalEntry.Post(
            company.Id, "JE-20261205-00004", $"AP-{inv2.InvoiceNumber}", "Invoices", inv2.Id,
            $"Fatura onay tahakkuku — {inv2.VendorName} ({inv2.InvoiceNumber})", "TRY", now.AddDays(-8), manager.Id,
            [
                (opex, 12_000m, 0m, "Tedarikçi B lojistik gideri"),
                (vat, 2_400m, 0m, "İndirilecek KDV %20"),
                (ap, 0m, 14_400m, "Satıcılar tahakkuku")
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
            $"Tedarikçi ödeme mahsubu — {pay2.BeneficiaryName}", "TRY", now.AddDays(-6), accountant.Id,
            [
                (ap, 14_400m, 0m, "INV-2026-1002 borç kapatma"),
                (cash, 0m, 14_400m, $"Banka transferi {pay2.PaymentReference}")
            ]);
        ap.ApplyMovement(14_400m, 0m);
        cash.ApplyMovement(0m, 14_400m);
        pay2.MarkExecuted(jePay2.Id, now.AddDays(-6));
        inv2.MarkPaid(pay2.Id, now.AddDays(-6));

        // --- Fatura 3: 3. Kademe Onay Bekliyor (Müdür onayladı, Finans Direktörü -> CFO bekliyor) ---
        var inv3 = Invoice.Create(
            company.Id, "INV-2026-1003", "Tedarikçi C", "1000000003", ibanC, "TRY",
            now.AddDays(-5), now.AddDays(25), "Yıllık güvenlik ve sızma testi denetimi", accountant.Id,
            [
                ("Altyapı Güvenlik Denetimi", 1m, 52_000m, 20m, StandardAccountCodes.VendorServicesExpense),
                ("Uygulama Sızma Testi", 1m, 25_000m, 20m, StandardAccountCodes.VendorServicesExpense)
            ]);
        inv3.Submit();
        var wf3 = ApprovalWorkflow.Start(company.Id, inv3.Id, inv3.InvoiceNumber, inv3.VendorName, inv3.TotalAmount, inv3.Currency, accountant.Id, tier3.Name, tier3.GetRequiredRoles());
        inv3.MarkPendingApproval(wf3.Id);
        wf3.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Teknik kapsam doğrulandı.");

        // --- Fatura 4: Onaylı ve Ödemeye Hazır (2 gün gecikmiş — yaşlandırma analizi için) ---
        var inv4 = Invoice.Create(
            company.Id, "INV-2026-1004", "Tedarikçi D", "1000000004", ibanD, "TRY",
            now.AddDays(-20), now.AddDays(-2), "ERP entegrasyon danışmanlığı", accountant.Id,
            [("ERP Entegrasyon Danışmanlığı", 40m, 500m, 20m, StandardAccountCodes.VendorServicesExpense)]);
        inv4.Submit();
        var wf4 = ApprovalWorkflow.Start(company.Id, inv4.Id, inv4.InvoiceNumber, inv4.VendorName, inv4.TotalAmount, inv4.Currency, accountant.Id, tier2.Name, tier2.GetRequiredRoles());
        inv4.MarkPendingApproval(wf4.Id);
        wf4.ApproveCurrentStep(manager.Id, manager.Email, manager.GetRoles(), "Çalışma saatleri onaylandı.");
        wf4.ApproveCurrentStep(director.Id, director.Email, director.GetRoles(), "Ödeme listesine alındı.");

        var jeInv4Accrual = JournalEntry.Post(
            company.Id, "JE-20261207-00006", $"AP-{inv4.InvoiceNumber}", "Invoices", inv4.Id,
            $"Fatura onay tahakkuku — {inv4.VendorName} ({inv4.InvoiceNumber})", "TRY", now.AddDays(-4), director.Id,
            [
                (vendorExp, 20_000m, 0m, "ERP danışmanlık gideri"),
                (vat, 4_000m, 0m, "İndirilecek KDV %20"),
                (ap, 0m, 24_000m, "Satıcılar tahakkuku")
            ]);
        vendorExp.ApplyMovement(20_000m, 0m);
        vat.ApplyMovement(4_000m, 0m);
        ap.ApplyMovement(0m, 24_000m);
        inv4.MarkApproved(jeInv4Accrual.Id);

        // --- Fatura 5: Onaya gönderilmeye hazır Taslak ---
        var inv5 = Invoice.Create(
            company.Id, "INV-2026-1005", "Tedarikçi E", "1000000005", ibanE, "TRY",
            now.AddDays(-1), now.AddDays(29), "Ofis donanımı ve monitör alımı", accountant.Id,
            [("Monitör", 2m, 3_500m, 20m, StandardAccountCodes.OperatingExpense)]);

        db.Invoices.AddRange(inv1, inv2, inv3, inv4, inv5);
        db.ApprovalWorkflows.AddRange(wf1, wf2, wf3, wf4);
        db.JournalEntries.AddRange(jeInv1Accrual, jePay1, jeInv2Accrual, jePay2, jeInv4Accrual);
        db.PaymentOrders.AddRange(pay1, pay2);

        // --- Banka Ekstresi ve Otomatik Mutabakat Örneği ---
        var stmtImport = BankStatementImport.Create(company.Id, "banka_ekstre_aralik2026.csv", "Ana Banka Hesabı", companyIban, 3, 0, accountant.Id);
        var btx1 = BankTransaction.Create(
            company.Id, stmtImport.Id, "BNK-TX-9901", now.AddDays(-9), 36_000m, "TRY",
            BankTransactionDirection.Debit, "Tedarikçi A", ibanA, "EFT PAY-20261204-00001 INV-2026-1001");
        var btx2 = BankTransaction.Create(
            company.Id, stmtImport.Id, "BNK-TX-9902", now.AddDays(-6), 14_445m, "TRY",
            BankTransactionDirection.Debit, "Tedarikçi B", ibanB, "HAVALE PAY-20261206-00002 45 TRY MASRAF DAHIL");
        var btx3 = BankTransaction.Create(
            company.Id, stmtImport.Id, "BNK-TX-9903", now.AddDays(-3), 3_250m, "TRY",
            BankTransactionDirection.Debit, "Tanımsız Banka Çıkışı", IbanValidator.GenerateValidIban("TR", "0001500088776655443322"), "OTOMATIK KESINTI REF-88291");

        var match1 = ReconciliationMatch.Create(
            company.Id, btx1.Id, pay1.Id, inv1.Id, pay1.PaymentReference,
            btx1.Amount, pay1.Amount, 1.00m, "ExactReferenceAndAmount", "OtomatikEslestirmeMotoru");
        btx1.MarkAutoMatched(pay1.Id, 1.00m, "ExactReferenceAndAmount");
        pay1.MarkReconciled(match1.Id);

        btx2.FlagDiscrepancy(
            "AmountMismatch",
            "Banka 14.445,00 TRY çıkış yaptı; PAY-20261206-00002 ödeme talimatı 14.400,00 TRY. Fark: +45,00 TRY.",
            45.00m,
            pay2.Id);

        btx3.FlagDiscrepancy(
            "UnmatchedBankDebit",
            "BNK-TX-9903 (3.250,00 TRY) banka çıkışı için sistemde eşleşen onaylı ödeme talimatı bulunamadı.",
            3_250.00m);

        stmtImport.UpdateMatchingStats(1, 2);

        db.BankStatementImports.Add(stmtImport);
        db.BankTransactions.AddRange(btx1, btx2, btx3);
        db.ReconciliationMatches.Add(match1);

        // SHA-256 Zincirli Başlangıç Denetim Kayıtları
        var audit1 = AuditEntry.Create(1, company.Id, "Ledger", "AcilisBakiyesiIslendi", nameof(JournalEntry), jeOpening.Id.ToString(), admin.Id, admin.Email, "Admin,CFO", null, "{\"entryNumber\":\"JE-20261201-00001\",\"totalDebit\":2500000}", "Açılış sermaye kaydı", "seed-001", "127.0.0.1", AuditEntry.GenesisHash);
        var audit2 = AuditEntry.Create(2, company.Id, "Invoices", "FaturaOnaylandi", nameof(Invoice), inv1.Id.ToString(), director.Id, director.Email, "FinanceDirector", "{\"status\":\"PendingApproval\"}", "{\"status\":\"Approved\",\"invoiceNumber\":\"INV-2026-1001\"}", "2. Kademe onay tamamlandı", "seed-002", "127.0.0.1", audit1.EntryHash);
        var audit3 = AuditEntry.Create(3, company.Id, "Payments", "OdemeGerceklestirildi", nameof(PaymentOrder), pay1.Id.ToString(), accountant.Id, accountant.Email, "Accountant", "{\"status\":\"Authorized\"}", "{\"status\":\"Executed\",\"reference\":\"PAY-20261204-00001\",\"amount\":36000}", "Idempotent ödeme mahsubu", "seed-003", "127.0.0.1", audit2.EntryHash);
        var audit4 = AuditEntry.Create(4, company.Id, "Reconciliation", "MutabakatEslestirmeTamamlandi", nameof(BankStatementImport), stmtImport.Id.ToString(), accountant.Id, accountant.Email, "Accountant", null, "{\"matched\":1,\"discrepancies\":2}", "Otomatik banka mutabakatı", "seed-004", "127.0.0.1", audit3.EntryHash);
        db.AuditEntries.AddRange(audit1, audit2, audit3, audit4);

        var outboxSeed = OutboxMessage.Create("reconciliation.matching_completed", "{\"matched\":1,\"discrepancies\":2}", "seed-004");
        outboxSeed.MarkProcessed();
        db.OutboxMessages.Add(outboxSeed);

        await db.SaveChangesAsync(ct);
    }
}
