# Adım 28.8 — PostgreSQL migration güvenlik denetimi

Bu aşama **mevcut PostgreSQL veritabanına migration uygulamaz**.
Mevcut Docker Compose servisi `infra/compose.yaml` ile tanımlıdır:
PostgreSQL `postgres:17-alpine`, yalnızca yerel `127.0.0.1:5434` portuna
bağlıdır ve kalıcı `pgdata` volume'u kullanır. Bu volume'a dokunulmamalıdır.

## 1. Yeni güvenlik davranışı

`Database:Provider=Postgres` durumunda API artık varsayılan olarak
**migration uygulamaz**. Başlangıçta bekleyen migration varsa hata verip durur;
hiçbir tabloyu otomatik değiştirmez. `Production` ortamında açılıştan
migration uygulanması yasaktır. SQLite geliştirici demosu önceki gibi
ayrı migration zincirini kullanmaya devam eder.

`Database:ApplyPostgresMigrationsOnStartup=true` yalnızca
**geliştirme amaçlı, sıfırdan oluşturulan geçici PostgreSQL veritabanı**
testinde kullanılmalıdır. Bu ayarı gerçek Docker Compose veritabanında
kullanmayın. Canlı şema değişikliği için ayrıca incelenmiş SQL/migration
paketi ve geri dönüş planı gerekiyor.

## 2. Önce yerel demo sunucusunu kapatın

Test betikleri güncel .NET DLL'lerini derleyebilir. Açık olan
`Run-LocalDemo.ps1` penceresinde ENTER'a basarak geçici demoyu kapatın.
**Gerçek Docker Compose veritabanını kapatmayın, silmeyin.**

## 3. Tamamen çevrimdışı migration incelemesi

Windows PowerShell:

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
dotnet ef --version
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresMigrationPreflight.ps1 -RepoRoot (Get-Location).Path
```

`dotnet ef` yoksa, .NET 10 ile uyumlu aracı kurmak için:

```powershell
dotnet tool install --global dotnet-ef --version 10.0.13
```

Ön kontrol dört migration'ı sırasıyla sayar, son EF modelinin
migration snapshot ile uyuştuğunu doğrular ve *idempotent* SQL üretir.
SQL yalnızca rastgele geçici klasörde `postgres-schema-idempotent-REVIEW-ONLY.sql`
adıyla saklanır; çalıştırılmaz, veritabanına bağlanılmaz.
Betik DROP/TRUNCATE/DELETE gibi doğrudan yıkıcı ifadeleri yakalarsa
testi başarısız sayar. Bu desen kontrolü kapsamlı SQL denetimi yerine geçmez.

Beklenen migration sırası:

1. `20261109110301_PostgresInitial`
2. `20261110143000_PostgresAdminRolesAndAudit`
3. `20261110171500_PostgresModerationCases`
4. `20261110180000_PostgresReportVisibility`

## 4. Yalnızca yeni ve geçici bir PostgreSQL konteynerinde test

`postgres:17-alpine` imajının Docker'da önceden indirilmiş olması gerekir.
İmaj yoksa betik indirme yapmadan durur. Docker Desktop açıkken:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresIsolatedSmoke.ps1 -RepoRoot (Get-Location).Path
```

Bu betik yalnızca kendisinin oluşturduğu `ke-pg28-...` adlı
geçici konteyneri çalıştırır. `--tmpfs` kullanır, **named volume oluşturmaz**;
PostgreSQL portunu rastgele bir `127.0.0.1` portuna bağlar;
projenin gerçek `5434` portunu kullanmayı reddeder.
Test bittiğinde yalnızca kendi geçici konteynerini durdurur.
`docker compose down`, volume silme, `prune` veya gerçek
PostgreSQL'e bağlanma işlemi yapmaz.

Kontroller: açık izin olmadan migration reddi; dört migration'ın
yeni veritabanına uygulanması; `IsHidden`, `ModerationCases` ve
`ReportVisibilityAudits` şema denetimi; iki test kullanıcısının
girişi; bir ilan ve moderasyon şikâyetinin gerçekten PostgreSQL'e yazılması.

**Bu iki test kodu hazırdır ancak gerçek Windows/Docker ortamında
henüz çalıştırılmadı.** Sonuçlar geçmeden doğrulandı denmemelidir.

## 5. Mevcut Compose PostgreSQL'in salt-okunur denetimi

Geçici testte 18/18 kontrol geçtikten sonra, **mevcut veritabanına
migration uygulamadan önce** yalnızca şema bilgilerini ve satır
sayılarını incelemek için:

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresReadOnlyInventory.ps1
```

Betik yalnızca `com.docker.compose.project=kayip-esya-local` ve
`com.docker.compose.service=postgres` etiketlerini taşıyan **çalışan**
tek konteyneri hedefler. PostgreSQL'e yalnızca `BEGIN TRANSACTION READ ONLY`
içinde sorgular gönderir. Kullanıcı e-postası, parola hash'i veya ilan
içeriği okunmaz; yalnızca tablo adları, migration kimlikleri ve
toplam kayıt sayıları gösterilir. PostgreSQL konteynerini başlatıp
durdurmaz. Çalışan konteyner bulunmazsa güvenli biçimde durur.

Bu envanter bir yedek **değildir**; sonraki adımda ayrı bir
`pg_dump` yedeği oluşturulmalı, bütünlüğü ve başka bir veritabanında
geri yüklenebilirliği kontrol edilmelidir.

## 6. Gerçek veritabanına geçmeden önce zorunlu kontroller

- Mevcut `pgdata` içeriği ve `__EFMigrationsHistory` **salt okunur** incelenmeli.
- Güncel `pg_dump` yedeği alınmalı, geri yüklemesi ayrı ortamda sınanmalı.
- Oluşturulan SQL ve veri taşıma etkileri gözden geçirilmeli.
- Ana API ve frontend ile geri dönüş/uyumluluk planı netleştirilmeli.
- Ancak ayrı onaylı uygulama adımından sonra gerçek PostgreSQL güncellenmeli.

Microsoft EF Core belgeleri de SQL inceleme ve test edilmiş deployment
yaklaşımını, veritabanını uygulama başlatılırken sessizce değiştirmeye tercih eder:
https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying
