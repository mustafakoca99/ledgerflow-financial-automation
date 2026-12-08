# LedgerFlow — Sistem Mimarisi

## 1. Mimari Yaklaşım: Modüler Monolith

LedgerFlow, **.NET 10** ve **ASP.NET Core** üzerinde **Modüler Monolith** mimarisiyle tasarlanmıştır. Her iş alanı `src/Modules/*` altında kendi bağımsız sınıf kütüphanesinde yaşar; kendi domain varlıklarına, uygulama servislerine ve EF Core tablo yapılandırmalarına sahiptir.

### Modül Sınırları ve Mikroservise Dönüşüm Hazırlığı

| Modül | Sorumluluk Alanı (Bounded Context) | Kalıcılık Arayüzü | Modüller Arası İletişim |
|---|---|---|---|
| **Identity** | Şirketler (multi-tenant), RBAC kullanıcı/rol yönetimi, PBKDF2 hash, JWT | `IIdentityDbContext` | Token talepleri (`ICurrentUser`) |
| **Invoices** | Fatura kaydı, satır bazlı vergi/toplam hesabı, MOD-97 IBAN kontrolü, yaşam döngüsü | `IInvoicesDbContext` | `IInvoiceGateway`, Outbox olayları |
| **Approvals** | Tutar eşiklerine göre çok aşamalı onay kuralları, Görevler Ayrılığı (SoD) | `IApprovalsDbContext` | `IApprovalOrchestrator`, Outbox |
| **Payments** | Idempotent ödeme talimatları, ödeme yürütme, ters kayıtla iptal | `IPaymentsDbContext` | `IPaymentGateway`, `ILedgerService` |
| **Ledger** | Hesap Planı, değiştirilemez çift taraflı yevmiye kayıtları, Mizan | `ILedgerDbContext` | `ILedgerService`, Outbox |
| **Reconciliation** | CSV/JSON banka ekstresi içe aktarma, 5 aşamalı eşleştirme motoru, uyuşmazlıklar | `IReconciliationDbContext` | `IPaymentGateway`, `ILedgerService` |
| **Audit** | Yalnızca eklenebilir (append-only), SHA-256 hash zincirli denetim kaydı | `IAuditDbContext` | `IAuditWriter` |
| **Reporting** | Dapper SQL okuma modelleri (Dashboard, Vade Yaşlandırma) ve QuestPDF çıktıları | `IDbConnectionFactory` (Dapper) | Salt-okunur SQL + PDF üretimi |

Hiçbir modül başka bir modülün `DbContext` sınıfına veya iç varlıklarına doğrudan erişemez. Modüller arası bağımlılıklar yalnızca `LedgerFlow.Shared.Contracts` içerisindeki arayüzler ve **Transactional Outbox** olayları üzerinden yürütülür. İleride herhangi bir modülün bağımsız mikroservise ayrılması gerektiğinde, yalnızca ilgili gateway uygulamasının HTTP/gRPC/RabbitMQ istemcisi ile değiştirilmesi ve modüle ayrı bir veritabanı bağlantı dizesi verilmesi yeterlidir.

## 2. Yüksek Seviye Sistem Topolojisi

```mermaid
flowchart LR
    UI["React + TypeScript Arayüzü"] -->|JWT + Idempotency-Key| API["LedgerFlow.Api (.NET 10)"]

    subgraph Monolith["Modüler Monolith Uygulama Sunucusu"]
        ID["Identity"]
        INV["Invoices"]
        APP["Approvals"]
        PAY["Payments"]
        LED["Çift Taraflı Ledger"]
        REC["Mutabakat Motoru"]
        AUD["SHA-256 Audit Trail"]
        REP["Dapper + QuestPDF Raporlama"]
    end

    API --> Monolith
    Monolith -->|EF Core Yazma + Outbox| PG[("PostgreSQL / SQLite")]
    REP -->|Dapper Okuma Sorguları| PG
    PAY -->|Hızlı Idempotency Kontrolü| REDIS[("Redis Önbellek")]
    OUTBOX["OutboxProcessor + Hangfire"] -->|Periyodik Tarama| PG
    OUTBOX -->|Topic Exchange Yayını| RMQ[("RabbitMQ")]
```

## 3. CQRS-Lite: EF Core (Yazma) + Dapper (Okuma)

- **Yazma Tarafı (EF Core)**: Aggregate köklerinin iş kurallarını, `decimal(18,4)` parasal hassasiyeti, iyimser eşzamanlılık (`Version`) kontrollerini ve `IUnitOfWork.ExecuteInTransactionAsync` içinde atomik Transactional Outbox yazımlarını yönetir.
- **Okuma Tarafı (Dapper)**: Yönetici panosu özetleri, borç yaşlandırma (AP Aging) dilimleri ve tedarikçi harcama dağılımı gibi raporlama sorguları, EF Core değişiklik izleme (change tracking) maliyeti olmadan parametreli Dapper SQL sorgularıyla çalıştırılır.

## 4. Asenkron İşleme ve Transactional Outbox

1. Her kritik finansal durum geçişi, domain değişikliğiyle **aynı ACID veritabanı işlemi (transaction)** içinde bir `OutboxMessage` kaydı oluşturur.
2. `OutboxBackgroundWorker` ve Hangfire tekrarlayan görevi (`outbox-dispatcher`), `Pending` veya `Failed` durumundaki mesajları okuyarak **RabbitMQ** (`ledgerflow.events` topic exchange) üzerine yayınlar ve `Processed` olarak işaretler.
3. Teslim edilemeyen mesajlar en fazla 5 kez yeniden denenir; ardından inceleme için `DeadLettered` durumuna geçirilir.
4. `OverdueInvoiceScannerJob` saatlik olarak çalışarak vadesi geçmiş ödenmemiş faturaları tespit eder ve `invoice.overdue_alert` olaylarını Outbox kuyruğuna ekler.
