# Sahiplik onayı migration ön kontrolü

Her bulunan ilan için en fazla bir talep `Approved` (1) veya `Delivered` (4)
olabilir. SQLite ve PostgreSQL migration'ları bu iki durumu aynı kısmi benzersiz
indekste kapsar. Kayıp/bulunan ilan çiftinin mevcut benzersizlik kısıtı korunur.

Aşağıdaki salt okunur sorgu her iki sağlayıcıda da çakışma bulunan ilanların
sayısını verir. Sorgu kullanıcı veya ilan kimliği döndürmez.

```sql
SELECT COUNT(*) AS conflicting_found_reports
FROM (
    SELECT "FoundReportId"
    FROM "OwnershipClaims"
    WHERE "Status" IN (1, 4)
    GROUP BY "FoundReportId"
    HAVING COUNT(*) > 1
) AS duplicates;
```

Sonuç sıfırdan büyükse yetkili ekip kayıtları incelemeli ve hangi talebin
geçerli olduğuna mevcut iş kayıtlarına göre karar vermelidir. Migration
çakışma halinde durur ve talep satırlarında değişiklik yapmaz. PostgreSQL
ön kontrolü ve indeks oluşturma, yazmaları bekleten tablo kilidi altında
aynı transaction içinde gerçekleşir. Büyük tablolarda uygulama için bakım
penceresi planlayın.

## PostgreSQL uygulama sınırları

EF Core, bu migration'ı ve migration geçmişine eklenen kaydı aynı
transaction'da uygular. Üretilen PostgreSQL idempotent SQL'inde de
`START TRANSACTION` ve `COMMIT` sınırları korunmalıdır. Tablo kilidi,
çakışma kontrolü ve indeks DDL'i ayrıca tek bir PostgreSQL `DO` bloğunda
yer alır. Yazmalar, ön kontrol ile indeksin oluşturulması arasına giremez.

Manuel uygulamada gözden geçirilmiş idempotent dosyayı bağlantı ayarları
önceden doğrulanmış bir PostgreSQL oturumunda, ilk hatada duracak şekilde
çalıştırın. Örneğin, hedefi doğrulanmış `PGSERVICE` ile:

```bash
psql -X -v ON_ERROR_STOP=1 -f ownership-approval-idempotent.sql
```

Script'i `--no-transactions` ile üretmeyin, transaction ifadelerini silmeyin
ve migration geçmişi kaydını ayrı çalıştırmayın. Bir hata alınırsa çakışmanın
nedenini inceleyin ve sonraki migration'lara geçmeden önce yeniden doğrulayın.
