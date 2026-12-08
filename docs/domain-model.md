# LedgerFlow — Domain Modeli ve Finansal Kurallar

## 1. Temel Değer Nesneleri (Value Objects)

### `Money` Değer Nesnesi (`LedgerFlow.Shared.Domain`)
- Tüm parasal hesaplamalar yalnızca `System.Decimal` tipini kullanır (`float` veya `double` kesinlikle kullanılmaz).
- Desteklenen ISO-4217 para birimlerini (`TRY`, `USD`, `EUR`, `GBP`, `CHF`) zorunlu kılar.
- İç hesaplamalarda 4 ondalık basamak (`decimal(18,4)`) ve `MidpointRounding.ToEven` (Banker's Rounding) yuvarlama stratejisini uygular.
- Farklı para birimleri arasında toplama, çıkarma veya karşılaştırma yapılmaya çalışıldığında `DomainException` fırlatır.

### `IbanValidator` (`LedgerFlow.Shared.Domain`)
- Ülkeye özel IBAN uzunluklarını (ör. `TR` = 26 karakter, `DE` = 22 karakter) doğrular ve `BigInteger` kullanarak tam **ISO-7064 MOD-97-10** kontrol basamağı doğrulaması gerçekleştirir.

## 2. Uçtan Uca Fatura ve Ödeme Yaşam Döngüsü

```mermaid
stateDiagram-v2
    [*] --> Draft : Fatura Yüklendi (IBAN ve Decimal Doğrulandı)
    Draft --> PendingApproval : Onay Sürecine Gönderildi
    PendingApproval --> Rejected : Onaylayıcı Reddetti
    PendingApproval --> Approved : Tüm Kademeler Onaylandı + AP Tahakkuk Fişi Kesildi
    Approved --> ScheduledForPayment : Idempotent Ödeme Talimatı Oluşturuldu
    ScheduledForPayment --> Paid : Ödeme Gerçekleşti + Mahsup Fişi Kesildi
    Approved --> Reversed : Ters Kayıt + Karşı Yevmiye Fişi
    Paid --> Reversed : Ödeme Ters Kaydı + Karşı Yevmiye Fişi
```

## 3. Çift Taraflı Muhasebe (Double-Entry) Akışı

Sistemdeki her parasal dönüm noktası, `Toplam Borç == Toplam Alacak` şartını sağlayan ve sonradan değiştirilemeyen bir `JournalEntry` üretir:

| Finansal Olay | Borç (Debit) Hesabı | Alacak (Credit) Hesabı |
|---|---|---|
| **Fatura Nihai Onayı (AP Tahakkuku)** | `6100 Tedarikçi Hizmet Giderleri` (Net) + `1910 İndirilecek KDV` (Vergi) | `2000 Satıcılar / Ödenecek Hesaplar` (Toplam) |
| **Ödeme Yürütme (Mahsup)** | `2000 Satıcılar / Ödenecek Hesaplar` (Toplam) | `1020 Bankalar / Nakit` (Toplam) |
| **Ödeme veya Yevmiye Ters Kaydı** | Orijinal Alacak satırlarının birebir tersi | Orijinal Borç satırlarının birebir tersi |
| **Banka Masraf Farkı Mutabakatı** | `6500 Banka Masraf ve Komisyon Giderleri` (Fark) | `1020 Bankalar / Nakit` (Fark) |

## 4. Çok Aşamalı Onay Matrisi ve Görevler Ayrılığı (SoD)

Onay zinciri, şirket bazlı `ApprovalRule` tutar eşiklerine göre dinamik olarak belirlenir:
- **1. Kademe (`0 – 15.000 TRY`)**: `Manager`
- **2. Kademe (`15.000,01 – 75.000 TRY`)**: `Manager` -> `FinanceDirector`
- **3. Kademe (`> 75.000 TRY`)**: `Manager` -> `FinanceDirector` -> `CFO`

**Görevler Ayrılığı (Segregation of Duties)**: `ApprovalWorkflow` aggregate'i, faturayı oluşturan kullanıcının (`RequestedByUserId`) ilgili faturanın herhangi bir onay adımında onay veya ret kararı vermesini kesin olarak engeller (`403 Forbidden`).

## 5. Banka Mutabakat Eşleştirme Motoru

`ReconciliationMatchingEngine`, içe aktarılan banka çıkış işlemlerini (Debit) azalan güven puanı sırasıyla 5 geçişte değerlendirir:
1. **1. Geçiş (`ExactReferenceAndAmount`, Güven: 1.00)**: Banka açıklama metni `PaymentReference` kodunu içerir + kuruşu kuruşuna aynı tutar ve para birimi.
2. **2. Geçiş (`InvoiceNumberAndAmount`, Güven: 0.95)**: Banka açıklaması `InvoiceNumber` içerir + tam tutar ve para birimi eşleşmesi.
3. **3. Geçiş (`IbanAmountAndDateWindow`, Güven: 0.90)**: Normalize edilmiş karşı taraf IBAN eşleşmesi + tam tutar + işlem tarihi ±5 gün tolerans penceresi.
4. **4. Geçiş (`AmountMismatch` Uyuşmazlığı)**: Referans, fatura numarası veya IBAN açık bir ödemeyle eşleşiyor ancak tutar farklı (ör. ek banka havale komisyonu veya eksik tahsilat) -> kesin `VarianceAmount` hesaplanarak uyuşmazlık olarak işaretlenir.
5. **5. Geçiş (`UnmatchedBankDebit` Uyuşmazlığı)**: LedgerFlow tarafında karşılığı bulunmayan yetkisiz veya kayıtsız banka çıkışı olarak raporlanır.
