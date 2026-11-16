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

## 6. Gerçek PostgreSQL yedeği ve ayrı ortamda geri yükleme

11 Kasım 2026 tarihli salt-okunur envanterde PostgreSQL **17.11**,
**2 kullanıcı**, **3 ilan**, **0 sahiplik talebi** ve yalnızca
`20261109110301_PostgresInitial` uygulanmış olarak görüldü.
Diğer üç migration bekliyor. Bunlar gerçek veritabanına henüz uygulanmadı.

Doğrulanmış 18/18 geçici PostgreSQL testinden ve başarılı salt-okunur
envanterden sonra **Adım 28.8.4** olarak şu betik hazırlandı:

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresBackupRestore.ps1
```

İstenirse çıktı klasörü `-BackupDirectory 'D:\KayipEsya-Backups'`
ile belirlenebilir. Varsayılan D: sürücüsü varsa `D:\KayipEsya-Backups`,
yoksa kullanıcının `Documents\KayipEsya-Backups` klasörüdür.

Betik *yalnızca* çalışan `kayip-esya-local` Compose projesindeki
`postgres` konteynerini kaynak kabul eder. Bu konteynerde `pg_dump -Fc`
okuma işlemini çalıştırır ve arşivi kısa süreliğine konteynerin
`/tmp` klasörüne yazar; kalıcı `pgdata` dizinine yazmaz.
Arşivi Docker `cp` ile ikili dosya olarak host bilgisayara taşır,
`PGDMP` başlığını ve SHA-256 özetini kontrol eder. Ardından şifresi
ayrı oluşturulan, port yayınlamayan ve `tmpfs` kullanan **yeni**
PostgreSQL 17 konteynerinde `pg_restore --single-transaction` çalıştırır.
Kullanıcı, ilan, sahiplik ve migration kayıt sayılarını karşılaştırır.

Test sonunda yalnızca kendisinin açtığı geçici konteyneri ve geçici
dosyaları siler. **Asıl yedek dosyası bilgisayarda kalır.**
Kaynak veritabanına migration uygulanmaz, hiçbir veri satırı
değiştirilmez, var olan Compose konteyneri durdurulmaz ve Docker
volume'u kaldırılmaz.

**Not:** Bu yedek gerçek kullanıcı ve ilan verileri içerebilir.
GitHub'a veya sohbete yüklemeyin; yetkisiz erişime karşı koruyun ve
mümkünse şifrelenmiş haricî depolamada ikinci bir kopya saklayın.
Test sonucu başarılı değilse migration'a geçilmemelidir.

**Durum:** Betik kod incelemesinden geçirildi; kullanıcının Windows
bilgisayarında `pg_dump` + `pg_restore` testi henüz çalıştırılmadı.

## 7. Adım 28.8.5 — Gerçek yedeğin izole kopyasında migration provası

**Adım 28.8.4 doğrulandı:** 11 Kasım 2026 tarihinde PostgreSQL
yedekleme ve ayrı veritabanına geri yükleme kontrolleri **18/18 geçti**.
Yedek dosyası proje dışında `D:\KayipEsya-Backups` konumunda saklanıyor.
Kaynak PostgreSQL'de **2 kullanıcı**, **3 ilan**, **0 sahiplik talebi**,
**1 migration** bulunuyor; bekleyen diğer üç migration halen uygulamaya
geçirilmedi.

Yalnızca bu doğrulanmış yedeğe karşı izole migration provası:

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresMigrationRehearsal.ps1 -RepoRoot (Get-Location).Path -BackupPath 'D:\KayipEsya-Backups\kayipesya_pg17_20261111_155420_c657ba24.dump'
```

Betik asıl PostgreSQL konteynerine **hiç bağlanmaz**. Kullanıcının
gösterdiği `.dump` dosyasını yeni, rastgele portlu, yalnızca
loopback üzerinden erişilebilir `ke-migrate28-...` konteynerine
geri yükler. `postgres:17-alpine` imajı ve `tmpfs` kullanılır;
kalıcı volume oluşturulmaz, gerçek `5434` portu kullanılmaz.

Bir migration uygulanmadan API'nin reddettiğini doğrular;
sonra açık izinle yalnızca **yedeğin geçici kopyasında**
üç migration uygulanır. Migration geçmişi 1'den 4'e geçmeli;
yeni tablolar ve `Role` / `IsHidden` alanları bulunmalı;
eski kullanıcıların varsayılan rolü `User`, ilanların görünürlüğü
aktif olmalıdır. Eski kullanıcı, ilan ve sahiplik kayıtlarının
sayılarının yanında yeni alanlardan etkilenmeyen eski veri
alanlarının kimliksiz MD5 özetleri de öncesi/sonrası karşılaştırılır.
Bu MD5 değerleri gizlilik/şifreleme aracı değil, yalnızca geçici
test içi değişiklik tespitidir. Kullanıcı adı, parola hash'i veya
ilan içerikleri PowerShell'e çıkarılmaz.

Test sonunda API ve yalnızca kendisinin oluşturduğu geçici
konteyner kapatılır. Kaynak PostgreSQL ve yedek dosyası değişmez.
**Bu prova betiği hazır ancak Windows üzerinde henüz çalıştırılmadı.**

## 8. Migration provası sonucu ve gerçek veritabanına geçiş kararı

**11 Kasım 2026, Adım 28.8.5:** Kullanıcının Windows PowerShell
çıktısında **34/34** kontrol başarılı. Gerçek yedeğin geçici PostgreSQL
kopyası üzerindeki üç migration sorunsuz uygulandı; migration geçmişi
1 -> 4 oldu. İki kullanıcı, üç ilan ve sıfır sahiplik talebinin
sayıları ile migration öncesi ortak veri alanlarının parmak izleri
korundu. `Role=User` ve `IsHidden=false` varsayılanları doğrulandı.
API migration izni kapatılarak yeniden başlatıldı ve çalıştı.

**Gerçek kaynağın durumu halen: 1 uygulanmış, 3 bekleyen migration.**
Şu aşamaya kadar gerçek `pgdata` üzerinde güncelleme yapılmadı.

Üç yeni migration'ın `Up` metotları yalnızca yeni sütun, tablo
ve indeksler ekliyor; `Down` metotları ise sütunları ve tabloları
siliyor. Bu nedenle gerçek kaynağa uygulandıktan sonra güvenli
geri dönüş için sıradan `Down` migration'ı otomatik çalıştırılmamalı;
başarısızlık halinde önceden doğrulanmış tam yedekten geri yükleme
için bakım penceresi ve açık prosedür hazırlanmalı.

### Gerçek veritabanında migration öncesi GO / NO-GO

- Ana API ve yazma yapan diğer işçiler durdurularak yazmalar dondurulmalı
  (PostgreSQL konteynerinin kalıcı volume'u silinmeden).
- Yedek yeniden güncellenmeli; yeni `pg_dump` dosyası ayrı kopyada
  `pg_restore` ile tekrar doğrulanmalı. Eski yedek ikinci kopya olarak korunmalı.
- Gerçek veritabanındaki migration geçmişi ve şema yeniden salt okunur
  incelenmeli; beklenen 1/3 durumundan sapma varsa işlem durmalı.
- Geçici kopyada incelenmiş, yalnızca bekleyen 3 migration'a ait
  SQL ayrı üretim adımı olarak hazırlanmalı ve insan tarafından incelenmeli.
- Migration uygulaması açıkça gerçek `kayip-esya-local/postgres`
  hedefini göstermeli; rastgele/yanlış bağlantıya uygulama engellenmeli.
- Başarılı uygulama sonrası 4 migration, yeni tablolar ve 2 kullanıcı /
  3 ilan verilerinin korunması salt okunur kontrollerle doğrulanmalı.
- API normal modda, `Database:ApplyPostgresMigrationsOnStartup=false`
  durumunda tekrar başlatılmalı; sağlık ve yetki testleri çalışmalı.
- Bu adım için kullanıcıdan ayrıca açık onay alınmalı. GitHub'daki
  bu plan tek başına canlı migration izni değildir.

## 9. Adım 28.8.6 — Son yedek ve bekleyen SQL'in çevrimdışı incelemesi

34/34 migration provası başarılı olsa bile gerçek PostgreSQL'deki
üç migration henüz uygulanmadı. Canlı şemaya geçmeden önce
iki bağımsız kontrol tekrar yapılmalıdır:

**A. Güncel yedek ve geri yükleme doğrulaması:**

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresBackupRestore.ps1
```

Bu betik her çalıştırmada yeni isimli bir `pg_dump` dosyası
oluşturur, ayrı PostgreSQL konteynerine geri yükler ve
veri/migration kayıt sayılarını karşılaştırır. Önceki başarılı
yedek silinmez. Gerçek veritabanına migration uygulamaz.

**B. Bekleyen üç migration için SQL üretimi (hiçbir veritabanına bağlanmadan):**

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresPendingSqlReview.ps1 -RepoRoot (Get-Location).Path
```

Bu ikinci betik EF Core'un `migrations script` komutunu
`20261109110301_PostgresInitial` sonrasından
`20261110180000_PostgresReportVisibility` sonuna kadar
**idempotent** SQL üretmek üzere çalıştırır. Sadece yeni
`Role`, `IsHidden` alanları ile yönetici, moderasyon ve görünürlük
denetim tablolarını içermesini kontrol eder. SQL dosyasını
geçici bir konumda saklar ve SHA-256 özetini gösterir.
SQL **uygulanmaz**. Sonuçlar başarılı olsa da insan tarafından
SQL incelemesi ve güncel migration geçmişi denetimi gereklidir.

Betikler hazır ancak Windows üzerinde yeni çalıştırma sonuçları
gelmeden Adım 28.8.6 tamamlanmış sayılmaz.

## 10. Adım 28.8.7 — Üretilmiş idempotent SQL dosyasının birebir provası

**11 Kasım 2026:** İkinci güncel PostgreSQL yedeği ve ayrı geri yükleme
kontrolleri **18/18 geçti**. Yeni yedek:
`D:\KayipEsya-Backups\kayipesya_pg17_20261111_162718_1ae4ac62.dump`
(SHA-256: `E71F3315949E088A01EE2E67DC697263384D1A0BEC545A2B355F6BDCF7ACCAE0`).

Bekleyen **üç migration** için üretilen çevrimdışı SQL
temel güvenlik kontrollerinden geçti. Dosya:
`C:\Users\TR\AppData\Local\Temp\KE-PostgresPendingSQL-6f74c758c7ba405d8fc9eac686033e45\pending-3-postgres-migrations-REVIEW-ONLY.sql`
(SHA-256: `EEEBE24C5B48514A3FD39039474F0F73C214972D5AF15801F094446DA15FCD82`).

Son prova: `tests/e2e/Run-PostgresExactSqlRehearsal.ps1`

Bu betik iki dosyanın SHA-256 özetini beklenecek değerlerle karşılaştırır;
farklı içerik görürse durur. PostgreSQL 17 imajında yeni, **port
yayınlamayan** bir `tmpfs` konteyneri açar ve yedeği yalnızca burada
geri yükler. Böylece ilk migration durumunda birebir bir kopya oluşur.

İkinci adımda, EF `MigrateAsync` yerine **bu üretilmiş SQL dosyasını
aynen** geçici PostgreSQL kopyasında `psql -v ON_ERROR_STOP=1 -f`
komutuyla çalıştırır. Dört migration kimliğini, yeni tablo/sütunları
ve kullanıcı, ilan, sahiplik kayıtlarının sayı ve veri özetlerini
öncesi/sonrası karşılaştırır. Kaynak PostgreSQL'e bağlantı kurulmaz.

Komut (satır satır veya bir kerede yapıştırılabilir):

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
$backup = 'D:\KayipEsya-Backups\kayipesya_pg17_20261111_162718_1ae4ac62.dump'
$sql = 'C:\Users\TR\AppData\Local\Temp\KE-PostgresPendingSQL-6f74c758c7ba405d8fc9eac686033e45\pending-3-postgres-migrations-REVIEW-ONLY.sql'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresExactSqlRehearsal.ps1 -BackupPath $backup -SqlPath $sql -ExpectedBackupSha256 E71F3315949E088A01EE2E67DC697263384D1A0BEC545A2B355F6BDCF7ACCAE0 -ExpectedSqlSha256 EEEBE24C5B48514A3FD39039474F0F73C214972D5AF15801F094446DA15FCD82
```

**Bu kod henüz Windows üzerinde çalıştırılmadı.** Başarılı sonucu
görmeden gerçek PostgreSQL'e migration uygulanmamalıdır. Gerçek
migration için ayrıca açık, kontrollü uygulama adımı gereklidir.

## 11. Gerçek veritabanına geçmeden önce zorunlu kontroller

- Mevcut `pgdata` içeriği ve `__EFMigrationsHistory` **salt okunur** incelenmeli.
- Güncel `pg_dump` yedeği alınmalı, geri yüklemesi ayrı ortamda sınanmalı.
- Oluşturulan SQL ve veri taşıma etkileri gözden geçirilmeli.
- Ana API ve frontend ile geri dönüş/uyumluluk planı netleştirilmeli.
- Ancak ayrı onaylı uygulama adımından sonra gerçek PostgreSQL güncellenmeli.

Microsoft EF Core belgeleri de SQL inceleme ve test edilmiş deployment
yaklaşımını, veritabanını uygulama başlatılırken sessizce değiştirmeye tercih eder:
https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying
