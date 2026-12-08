# LedgerFlow — Finansal Operasyon ve Mutabakat Platformu

[![LedgerFlow CI](https://github.com/mustafakoca99/ledgerflow-financial-automation/actions/workflows/ci.yml/badge.svg)](https://github.com/mustafakoca99/ledgerflow-financial-automation/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![React](https://img.shields.io/badge/React-19-61DAFB?logo=react&logoColor=black)
![TypeScript](https://img.shields.io/badge/TypeScript-5.8-3178C6?logo=typescript&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)

**LedgerFlow**, şirketlerin **fatura girişi, çok aşamalı finansal onay, idempotent ödeme talimatı yürütme, çift taraflı muhasebe (double-entry ledger), banka hareketi mutabakatı, uyuşmazlık raporlama ve değiştirilemez denetim izi (audit trail)** süreçlerini uçtan uca otomatikleştiren kurumsal bir finansal operasyon platformudur.

**.NET 10 Modüler Monolith** backend ve **React + TypeScript** operasyon arayüzü ile tek repository içinde geliştirilmiştir.

---

## Öne Çıkan Mühendislik Özellikleri

- **Net Sınırlı Modüler Monolith**: `Identity`, `Invoices`, `Approvals`, `Payments`, `Ledger`, `Reconciliation`, `Audit` ve `Reporting` olmak üzere 8 bağımsız iş modülü. Modüller birbirinin veritabanı bağlamına doğrudan erişmez; yalnızca `LedgerFlow.Shared` sözleşmeleri ve Transactional Outbox olayları üzerinden iletişim kurar. Gerektiğinde herhangi bir modül mikroservise dönüştürülebilir.
- **Çift Taraflı Muhasebe (Double-Entry Ledger)**: Kesin `Toplam Borç == Toplam Alacak` değişmezi, `Money` Value Object ile `decimal(18,4)` parasal hassasiyet, Banker's Rounding (`MidpointRounding.ToEven`), Hesap Planı (Chart of Accounts) ve Mizan (Trial Balance) doğrulaması.
- **Silinmeyen ve Değiştirilmeyen Finansal Kayıtlar**: Onaylanmış faturalar, işlenmiş yevmiye kayıtları, yürütülmüş ödemeler ve denetim kayıtları **asla silinmez veya geçmişe dönük değiştirilmez**. Tüm düzeltmeler yalnızca **ters kayıt (Reversal)** ve **düzeltme kaydı (Adjustment)** ile izlenebilirlik korunarak yapılır.
- **Idempotent Ödeme İşlemleri (`Idempotency-Key`)**: Redis hızlı yolu + kalıcı veritabanı kaydı ve SHA-256 istek gövdesi özeti (hash) ile iki katmanlı koruma. Aynı anahtar ve aynı içerikle tekrar gönderilen ödeme talepleri çift ödeme oluşturmadan `X-Idempotency-Replayed: true` başlığıyla geri döndürülür; aynı anahtar farklı içerikle kullanılırsa `409 Conflict` döner.
- **Optimistic Concurrency (İyimser Eşzamanlılık)**: Tüm finansal kök varlıklarda (`Invoice`, `ApprovalWorkflow`, `PaymentOrder`, `LedgerAccount`, `BankTransaction`) `[ConcurrencyCheck]` `Version` alanı ile çakışan eşzamanlı güncellemeler engellenir (`409 Conflict`).
- **Çok Aşamalı Onay Workflow ve Görevler Ayrılığı (Segregation of Duties)**: Fatura tutarına göre otomatik kademelendirme (`Manager` -> `FinanceDirector` -> `CFO`). Faturayı oluşturan kullanıcının kendi faturasını onaylaması domain seviyesinde engellenir.
- **Otomatik Banka Mutabakat Motoru**: CSV/JSON banka ekstresi içe aktarma (mükerrer işlem engelleme), 5 aşamalı güven puanlı eşleştirme (`ExactReferenceAndAmount`, `InvoiceNumberAndAmount`, `IbanAmountAndDateWindow`, `AmountMismatch`, `UnmatchedBankDebit`) ve tutar farkı (ör. banka havale komisyonu) için otomatik muhasebe fişi oluşturan manuel mutabakat akışı.
- **Transactional Outbox + Hangfire + RabbitMQ**: Domain değişiklikleri ile aynı ACID veritabanı işleminde kaydedilen olaylar arka plan işçileri ve Hangfire tekrarlayan görevleri (`outbox-dispatcher`, `overdue-invoice-scanner`) ile RabbitMQ'ya güvenilir biçimde iletilir.
- **SHA-256 Zincirli Denetim İzi (Audit Trail)**: Her finansal aksiyon, önceki kaydın SHA-256 özetiyle zincirlenerek saklanır; `GET /api/audit/verify-integrity` ucu tüm zincirde veri tahrifatı olup olmadığını kriptografik olarak doğrular.
- **CQRS-Lite Okuma Modeli (Dapper) ve QuestPDF Raporlama**: Yüksek performanslı Dapper SQL sorguları ile yönetici panosu, vade yaşlandırma (AP Aging) analizi ve QuestPDF ile Mizan, Mutabakat Uyuşmazlık Raporu ve Ödeme Dekontu PDF üretimi.

---

## Teknoloji Yığını

- **Backend**: .NET 10, ASP.NET Core Minimal API, EF Core (Yazma Tarafı), Dapper (Okuma & Raporlama)
- **Veritabanı & Önbellek**: PostgreSQL 17 (Docker/Prod), SQLite (Hızlı lokal geliştirme & entegrasyon testleri), Redis 7
- **Mesajlaşma & Arka Plan İşleri**: RabbitMQ 4, Hangfire, Transactional Outbox Worker
- **PDF & Doküman Üretimi**: QuestPDF
- **Frontend**: React 19, TypeScript 5.8, Vite 6
- **Altyapı & CI**: Docker, Docker Compose, GitHub Actions

---

## Repository Yapısı

```text
ledgerflow-financial-automation/
├── .github/workflows/ci.yml          # GitHub Actions CI (.NET 10 Test + React Build)
├── src/
│   ├── LedgerFlow.Api/               # ASP.NET Core Host, Persistence, Endpointler, Seeding
│   ├── Modules/
│   │   ├── Identity/                 # Şirketler, RBAC Kullanıcılar, PBKDF2, JWT
│   │   ├── Invoices/                 # Fatura Yönetimi, MOD-97 IBAN, Satır Hesabı, Ters Kayıt
│   │   ├── Approvals/                # Tutar Kuralları, Çok Aşamalı Onay, Görevler Ayrılığı
│   │   ├── Payments/                 # Idempotent Ödeme Talimatları, Mahsup, Ters Kayıt
│   │   ├── Ledger/                   # Hesap Planı, Değiştirilemez Yevmiye, Mizan
│   │   ├── Reconciliation/           # CSV Banka İçe Aktarma, Eşleştirme Motoru, Uyuşmazlıklar
│   │   ├── Audit/                    # SHA-256 Zincirli Finansal Denetim İzi
│   │   └── Reporting/                # Dapper Okuma Modelleri ve QuestPDF Raporları
│   ├── Shared/                       # Money VO, MOD-97 IBAN, Outbox, Idempotency, Sözleşmeler
│   └── Workers/                      # RabbitMQ EventBus, Outbox İşçisi, Hangfire Görevleri
├── frontend/                         # React + TypeScript Finansal Operasyon Arayüzü
├── tests/
│   ├── LedgerFlow.UnitTests/         # Domain kuralları, Money, IBAN, Ledger, SoD, Mutabakat testleri
│   └── LedgerFlow.IntegrationTests/  # Uçtan uca HTTP finansal yaşam döngüsü testleri
├── docs/
│   ├── architecture.md               # Sistem mimarisi ve modül sınırları
│   ├── domain-model.md               # Domain modeli ve muhasebe akışları
│   └── financial-integrity.md        # Finansal bütünlük, idempotency ve eşzamanlılık garantileri
├── docker-compose.yml                # PostgreSQL + Redis + RabbitMQ + API + Frontend
└── LedgerFlow.sln
```

---

## Hızlı Başlangıç

### Seçenek A: Docker Compose ile Tam Yığın (PostgreSQL + Redis + RabbitMQ + Hangfire)

```bash
docker compose up --build
```

- **Frontend Arayüzü**: `http://localhost:3000`
- **Backend API**: `http://localhost:5000` (OpenAPI: `/openapi/v1.json`, Hangfire: `/hangfire`)
- **RabbitMQ Yönetim Paneli**: `http://localhost:15672` (`ledgerflow` / `ledgerflow_dev`)

### Seçenek B: Lokal Geliştirme (Ek Servis Kurmadan — SQLite + Bellek İçi Cache/Hangfire)

1. **.NET 10 API'yi başlatın** (veritabanını ve örnek kurumsal finans verilerini otomatik oluşturur):
   ```bash
   dotnet run --project src/LedgerFlow.Api --urls http://localhost:5000
   ```

2. **React + TypeScript Frontend'i başlatın**:
   ```bash
   cd frontend
   npm install
   npm run dev
   ```
   Tarayıcıdan `http://localhost:5173` adresine gidin.

3. **Tüm Unit ve Entegrasyon Testlerini Çalıştırın**:
   ```bash
   dotnet test LedgerFlow.sln
   ```

---

## Hazır Demo Kullanıcıları (Otomatik Seed)

Tüm demo hesaplar için parola: `LedgerFlow123!`

| E-posta | Rol(ler) | Kullanım Senaryosu |
|---|---|---|
| `admin@ledgerflow.io` | `Admin`, `CFO` | Tam yetkili sistem yönetimi ve üst düzey onay |
| `accountant@ledgerflow.io` | `Accountant` | Fatura oluşturma, ödeme talimatı yürütme, banka CSV içe aktarma |
| `manager@ledgerflow.io` | `Manager` | 1. Kademe onaylayıcı (Görevler Ayrılığı testi için) |
| `director@ledgerflow.io` | `FinanceDirector` | 2. Kademe onaylayıcı (ör. bekleyen `INV-2026-1003` faturası) |
| `cfo@ledgerflow.io` | `CFO` | 75.000 TRY üzeri yüksek tutarlı faturalar için 3. Kademe onay |
| `auditor@ledgerflow.io` | `Auditor` | Salt-okunur muhasebe, PDF raporlar ve SHA-256 denetim zinciri doğrulama |

---

## Teknik Dokümantasyon

- [Sistem Mimarisi ve Modül Sınırları](docs/architecture.md)
- [Domain Modeli ve Çift Taraflı Muhasebe Akışı](docs/domain-model.md)
- [Finansal Bütünlük, Idempotency ve Eşzamanlılık Garantileri](docs/financial-integrity.md)
