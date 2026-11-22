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

## Phase 5.1 uyarlaması

Phase 4 tabanı `b8e9007ce07543c26016b2beee0b0ab75cf1f87a`.
PR #21'deki `010f3e2492049623433dc154f41c66998449719d` sürümüyle
backend ve .NET testlerinin ortak tabanı karşılaştırıldı. Kısmi indeks,
sağlayıcı migration'ları ve snapshot'ları, atomik inceleme/bildirim yazımı
ve ilgili entegrasyon testleri ayrı dosya değişiklikleri olarak alındı.
Bu migration kimlikleri Phase 4 tabanında yoktu. Üç eşzamanlı isteği
kapsayan ek test, kaybeden iki kaydın beklemede kaldığını doğrular.

PostgreSQL yalnızca ilgili indeksin UNIQUE hatasını HTTP 409'a çevirir.
SQLite'ın yazma transaction'ı içinde mevcut kazanan sorgulanır. Kısmi
indeks her iki sağlayıcıda da kalıcı garantidir. Talep güncellemesiyle
bildirim aynı transaction'dadır. Başka bir UNIQUE ihlali karartılmaz.

İzole PostgreSQL 17 ve gerçek JWT'li HTTP koşusunda eski sürüm altı
eşzamanlı çiftte 200/200 verdi. Düzeltme sonrası altı çift 200/409,
üçlü koşu 200/409/409 verdi. Çakışan kazanan grubu sıfırdı. Üçlü koşuda
başarılı onay için tek bildirim yazıldı. Kaybeden taleplerden biri
reddedildi, diğeri başvuran tarafından iptal edildi. Yetkisiz onay
404 döndü. Eşzamanlı teslim doğrulamasında bir işlem başarılı oldu
ve diğeri 409 döndü. Geçersiz teslimde kod ve ilan durumları değişmedi.

Migration ön kontrolü üretim verisine uygulanmadı. İş kayıtlarıyla
yapılacak manuel inceleme ve üretim uygulaması bu çalışmanın dışındadır.
