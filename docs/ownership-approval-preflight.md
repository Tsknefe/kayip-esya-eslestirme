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
