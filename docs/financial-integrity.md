# LedgerFlow — Finansal Bütünlük ve Mühendislik Garantileri

## 1. Silinmeyen ve Değiştirilmeyen Finansal Kayıtlar (Immutability)

**Temel Tasarım Kararı**: Muhasebeleştirilmiş finansal kayıtlar (`JournalEntry`, `JournalEntryLine`, `PaymentOrder`, `AuditEntry`, onaylanmış/ödenmiş `Invoice`) **asla fiziksel olarak silinmez veya geçmişe dönük güncellenmez**.

- Hatalı tahakkuklar veya iptal edilmesi gereken ödemeler yalnızca **Ters Kayıt (`JournalEntryType.Reversal`)** ile düzeltilir. Sistem, orijinal yevmiye satırlarındaki Borç ve Alacak tutarlarını birebir ters çeviren yeni ve dengeli bir yevmiye kaydı oluşturur; iki kaydı `ReversesEntryId` ve `ReversedByEntryId` alanlarıyla çift yönlü bağlar.
- Dönem sonu veya fark düzeltmeleri `JournalEntryType.Adjustment` türünde yeni ve dengeli yevmiye kayıtlarıyla işlenir.
- Daha önce ters kaydı alınmış bir yevmiyenin ikinci kez ters çevrilmesi `409 Conflict` (`ALREADY_REVERSED`) ile reddedilir.

## 2. Idempotent Ödeme İşlemleri

Ağ zaman aşımları, istemci yeniden denemeleri veya çift tıklamalar asla mükerrer ödeme üretmemelidir.
- `POST /api/payments` ucu `Idempotency-Key` HTTP başlığını zorunlu tutar.
- `IdempotencyService`, gelen istek gövdesinin **SHA-256** özetini (fingerprint) hesaplar ve önce **Redis** (hızlı yol), ardından benzersiz indeksli `idempotency_records` tablosu üzerinden kontrol yapar:
  - **Aynı anahtar + aynı istek özeti**: Yan etki yeniden çalıştırılmadan orijinal yanıt `X-Idempotency-Replayed: true` başlığıyla hemen geri döndürülür.
  - **Aynı anahtar + farklı istek özeti**: İstek `409 Conflict` (`IDEMPOTENCY_PAYLOAD_MISMATCH`) hatasıyla reddedilir.
- Ek güvenlik katmanı olarak `PaymentOrder` tablosunda `(CompanyId, IdempotencyKey)` üzerinde veritabanı düzeyinde benzersiz (unique) indeks bulunur ve aynı fatura için ikinci bir aktif ödeme talimatı açılması engellenir.

## 3. İyimser Eşzamanlılık Kontrolü (Optimistic Concurrency)

Tüm finansal kök varlıklar (`Invoice`, `ApprovalWorkflow`, `PaymentOrder`, `LedgerAccount`, `BankTransaction`) her durum geçişinde artan `[ConcurrencyCheck] long Version` alanına sahiptir.
- İstemci durum değiştiren komutlarda (`submit`, `approve`, `reject`, `execute`, `reverse`) beklenen sürümü (`ExpectedVersion`) gönderir.
- Başka bir kullanıcı veya işlem aynı kaydı arada değiştirmişse güncelleme **HTTP 409 Conflict** (`CONCURRENCY_CONFLICT` / `OPTIMISTIC_CONCURRENCY_CONFLICT`) ile engellenir; kayıp güncelleme (lost update) ve çifte onay önlenir.

## 4. Kriptografik Olarak Doğrulanabilir Denetim İzi (SHA-256 Zinciri)

Her finansal işlem `AuditEntry` tablosuna sıra numarası (`SequenceNumber`), işlemi yapan kullanıcı/roller, önceki durum (`BeforeStateJson`), sonraki durum (`AfterStateJson`), `CorrelationId`, IP adresi ve **SHA-256 hash zinciri** ile eklenir:

```text
EntryHash[n] = SHA256(Sequence | CompanyId | Module | Action | EntityType | EntityId | ActorEmail | UtcTimestampMs | BeforeJson | AfterJson | EntryHash[n-1])
```

`GET /api/audit/verify-integrity` ucu başlangıç özetinden (`0000...0000`) itibaren tüm kayıtların hash değerlerini yeniden hesaplayarak zinciri doğrular. Veritabanı düzeyinde yapılan herhangi bir yetkisiz satır değişikliği veya silme işlemi zinciri kırar ve müdahalenin yapıldığı tam sıra numarasını raporlar.

## 5. Parasal Hassasiyet ve Para Birimi Güvenliği

- Veritabanındaki tüm parasal sütunlar `decimal(18, 4)` (`HasPrecision(18, 4)`) olarak tanımlanmıştır.
- Tüm fatura satır toplamları, KDV hesaplamaları, mizan toplamları ve mutabakat farkları `System.Decimal` + `MidpointRounding.ToEven` ile hesaplanarak kayan nokta (floating-point) sapmaları tamamen ortadan kaldırılır.
