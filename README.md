# Kayıp Eşya Eşleştirme Sistemi — ASP.NET Core 10

Selçuk Üniversitesi Teknoloji Fakültesi Topluma Hizmet Uygulamaları projesi. Aynı REST API'yi Mustafa'nın web ve mobil istemcileri kullanabilir. Bu sürüm **Python/FastAPI başlangıcının C# karşılığıdır**.

## Teknolojiler

- C# 14, ASP.NET Core Web API (.NET 10 LTS)
- Entity Framework Core 10 + SQLite (yerel geliştirme)
- JWT Bearer + ASP.NET Core `PasswordHasher` (PBKDF2)
- Swagger UI: `http://localhost:5080/docs`
- xUnit v3 testleri ve GitHub Actions

## Windows'ta kurulum (CMD / PowerShell)

1. Microsoft **.NET 10 SDK** yükle: https://dotnet.microsoft.com/download/dotnet/10.0
2. `dotnet --version` ile doğrula.
3. GitHub'daki mevcut projeyi yedekle veya mevcut klasöründe yeni C# dosyalarını kopyala. **`.git` klasörünü silme.**
4. Repo kökünde sırayla:

```powershell
dotnet restore .\KayipEsya.slnx
dotnet user-secrets init --project .\src\KayipEsya.Api
```

PowerShell'de güvenli yerel JWT imza anahtarı üretip bilgisayarındaki user-secrets deposuna kaydet:

```powershell
$bytes = New-Object byte[] 48
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$secret = [Convert]::ToBase64String($bytes)
dotnet user-secrets set "Jwt:Secret" "$secret" --project .\src\KayipEsya.Api
```

Ardından:

```powershell
dotnet run --project .\src\KayipEsya.Api --launch-profile http
```

Aç: **http://localhost:5080/docs**. `GET /health` anonim erişilebilir. Geliştirme ortamında SQLite veritabanı otomatik açılır. `appsettings.json` içinde sır veya gerçek kişisel veri yoktur.

> CMD kullanıyorsan yalnızca rastgele anahtar üretme satırlarını **PowerShell** penceresinde çalıştır. `dotnet restore` / `dotnet run` komutları CMD'de de çalışır.

## İlk API akışı

1. `POST /api/v1/auth/register`: `{ "email":"deneme@example.com", "displayName":"Deneme", "password":"Deneme123!" }`. Yeni ve mevcut e-posta için aynı genel `202 Accepted` yanıtı döner; kullanıcı kimliği açıklanmaz. Kaydın gerçekten açıldığını doğrulamak için ayrı oturum açılır.
2. `POST /api/v1/auth/token`: aynı e-posta/parola -> `accessToken` döner.
3. Swagger'da **Authorize** -> erişim tokenını yapıştır.
4. `POST /api/v1/reports/` ile kayıp kayıt oluştur.
5. İkinci kullanıcıyla bulunan eşya oluştur. Birinci kullanıcıyla tekrar giriş yap.
6. `GET /api/v1/reports/{id}/matches` ile olası eşleşmelere bak.

İstek örneği:

```json
{
  "reportType": "Lost",
  "category": "Kulaklık",
  "title": "Siyah kablosuz kulaklık",
  "description": "Kutusu var",
  "color": "Siyah",
  "brand": "Sony",
  "locationText": "Teknoloji Fakültesi A Blok",
  "occurredAt": "2026-10-24T10:00:00+03:00"
}
```

## Test

```powershell
dotnet test .\KayipEsya.slnx
```

## GitHub'a C# geçişi

Bu ZIP **bir Git deposu değildir** ve mevcut `.git` klasörünü içermez. Mevcut GitHub reponu sıfırlamadan geçiş için:

1. Mevcut yerel klasörde `.git` klasörünü **koru**.
2. Eski Python'a ait `app`, `alembic`, `tests`, `docs`, `pyproject.toml`, `alembic.ini`, `.env.example` ve eski workflow dosyasını yedek aldıktan sonra kaldır. Not: Bu ZIP'deki `tests` yeni **C#** testlerini içerir.
3. Bu arşivin **içeriğini** mevcut repo klasörüne çıkart.
4. `dotnet restore`, `dotnet build` ve `dotnet test` çalıştırıp sonuçları kontrol et.
5. `git status` ile değişiklikleri kontrol et. Sonra `git add -A`, `git commit -m "refactor: migrate backend to ASP.NET Core 10"` ve `git push origin main`.

Daha ayrıntılı talimat: [`docs/MIGRATION.md`](docs/MIGRATION.md).

## Güncel backend özellikleri (Kasım 2026)

Bu sürüm JWT kimlik doğrulaması, bildirimler, PostgreSQL migration, metin/fotoğraf/hibrit
eşleştirme, sahiplik talebi durumları, yetkili fotoğraf erişimi, RabbitMQ,
Elasticsearch, opsiyonel Redis ve Grafana/Prometheus/Tempo/OpenTelemetry altyapısını içerir.

### İsteğe bağlı yerel yapay zekâ

Ollama üzerinde `gemma3:4b` kuruluysa, API'yi başlattığın PowerShell oturumunda
şunları etkinleştirebilirsin. Varsayılan ayar: model kapalı.

```powershell
$env:LocalAi__Enabled = "true"
$env:LocalAi__BaseUrl = "http://127.0.0.1:11434/"
$env:LocalAi__ChatModel = "gemma3:4b"
$env:LocalAi__VisionModel = "gemma3:4b"
$env:LocalAi__RequestTimeoutSeconds = "110"
```

- JWT korumalı sohbet: `POST /api/v1/assistant/ai-message` (`{"text":"..."}`).
  `aiUsed=false` ise yerel model yerine kurallı asistan yanıt vermiştir.
- Sahibi olunan fotoğraf için doğrudan tanıma:
  `POST /api/v1/reports/{id}/photo/recognize`.
- Fotoğraf yüklerken **isteğe bağlı** tanıma:
  `POST /api/v1/reports/{id}/photo/?autoRecognize=true` (multipart `file`).
  Varsayılan `false` olduğundan mevcut yükleme akışı AI çağırmaz.
- Fotoğraf EXIF/GPS temizlenmiş özel JPEG kopyasından yalnızca yerel modele gider.
  Yükleme HTTP 201 başarılıysa `aiStatus` (`not_requested`, `disabled`,
  `unavailable`, `ready`) ve `aiSuggestion` yanıt alanları bulunur.
  Modelin erişilememesi kaydedilen fotoğrafı silmez.
- Kategori, renk, marka kesin bilgi değil, **kullanıcı onayı gerektiren önerilerdir**.
  Model hiçbir eşya bildirimini kendiliğinden güncellemez.
- Yüklenen fotoğraf ve model çağrıları kullanıcı başına hız sınırına tabidir.
  Yerel model aynı anda tek çıkarım yapar, yoğunlukta sohbet kurallı yanıta döner.
  Süre sınırı 10–180 saniye arasında ayarlanabilir (varsayılan: 110 saniye).

### Otomatik test

Gerçek veritabanına dokunmayan geçici SQLite testleri:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-ApiE2E.ps1 -RepoRoot (Get-Location).Path
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-LocalAiRealSmoke.ps1 -RepoRoot (Get-Location).Path
```

İkinci test için yerel Ollama ve `gemma3:4b` gerekir. Görsel test
gerçek kullanıcı fotoğrafı değil, geçici oluşturulan çizim kullanır.

## Yönetici API'si (Adım 28.2 — kalıcı roller ve denetim)

Artık normal kullanıcı, görevli (Staff), moderatör (Moderator) ve yönetici
(Administrator) rolleri veritabanında saklanır. Kayıt olan her yeni kullanıcı
`User` rolüyle başlar; mevcut kullanıcılar yeni migration ile `User` kalır.
Roller JWT içinden değil, **her istekte veritabanından** okunur; rol iptali
mevcut erişim anahtarlarında da hemen etkili olur.

| Endpoint | En düşük yetki |
| --- | --- |
| GET /api/v1/admin/summary | Staff |
| GET /api/v1/admin/reports | Staff |
| GET /api/v1/admin/claims | Staff |
| GET /api/v1/admin/users | Moderator |
| GET /api/v1/admin/audit | Administrator |
| PUT /api/v1/admin/users/{id}/role | Yalnızca bootstrap yöneticisi |

Rol ataması örneği: `PUT /api/v1/admin/users/{id}/role`
isteğine `{"role":"Staff"}` gövdesi gönderilir. Her rol değişikliği
`AdminAuditLogs` tablosuna aktör, hedef, eski/yeni rol ve zaman bilgisiyle
atomik biçimde kaydedilir. Şifre, özel fotoğraf veya e-posta loglanmaz.
Rol zaten aynıysa yeni denetim kaydı oluşturulmaz.

**İlk yönetici belirleme:** Normal kayıt isteği rol veremez. Yalnızca
geliştirme sunucusunda bir kez, güvenilir hesabın GUID değerini
`GET /api/v1/auth/me` ile öğrendikten sonra user-secrets üzerinden ekle:

```powershell
dotnet user-secrets set "Admin:UserIds:0" "<GUID>" --project .\src\KayipEsya.Api
```

Bu GUID'yi GitHub'a, ekran görüntülerine veya README'ye yazma.
İzin listesi değişince API'yi yeniden başlat. Bu izin listesindeki hesap
diğer hesaplara kalıcı rol verebilir; kalıcı Administrator rolü tek başına
başka yönetici atayamaz. Başlangıç yöneticisi izni sunucu ayarında kaldığı
için ancak sunucu sahibi geri alabilir.

### Veritabanı geçişi ve test

İki ayrı **eklemeli** migration bulunmaktadır: SQLite `AddAdminRolesAndAudit`
ve PostgreSQL `PostgresAdminRolesAndAudit`. Eski verileri silmek için bir
komut kullanılmaz. Geliştirme API'si başlarken EF Core bunları uygulayabilir.
**PostgreSQL üzerinde çalıştırmadan önce güncel yedeği doğrula.**

Kalıcı PostgreSQL'e dokunmadan yetkileri, rol iptalini ve logları test etmek için:

```powershell
dotnet test --solution .\KayipEsya.slnx
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-ApiE2E.ps1 -RepoRoot (Get-Location).Path
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-AdminRolesE2E.ps1 -RepoRoot (Get-Location).Path
```

Bu testler rastgele bir geçici dizindeki SQLite veritabanını kullanır ve
başarılı tamamlandıklarında test verilerini siler. Başarısız testlerde
log dosyaları hata ayıklamak için geçici dizinde bırakılır.

**Sınır:** Bu paket yönetici *backend* yetkilerini sağlar; web arayüzü,
2FA, yetkili teslim tutanağı ve kurum bazlı moderasyon henüz hazır değil.
Kalıcı pilot öncesinde bu özellikler ve daha güçlü denetim gereklidir.

## Moderasyon ve inceleme kuyruğu (Adım 28.3 — ilk paket)

**Yeni özellik:** Kayıtlı kullanıcılar başka bir kullanıcının aktif eşya
bildirimini veya tarafı oldukları bir sahiplik talebini şikâyet edebilir.
Şikâyet etmek eşya durumunu, teslimi veya sahiplik doğrulamasını otomatik değiştirmez.

| API | Yetki / görev |
| --- | --- |
| `POST /api/v1/moderation/flags` | JWT ile giriş yapan kullanıcı; neden ve açıklama gönderir |
| `GET /api/v1/moderation/mine` | Kullanıcı yalnızca kendi şikâyet durumlarını görür |
| `GET /api/v1/admin/moderation?status=Pending` | Moderator / Administrator; inceleme kuyruğu |
| `GET /api/v1/admin/moderation/{id}` | Moderator / Administrator; sınırlı vaka ayrıntısı |
| `PUT /api/v1/admin/moderation/{id}/decision` | Moderator / Administrator; tek seferlik gerekçeli karar |

Şikâyet gövdesi örneği:

```json
{ "targetType": "Report", "targetId": "00000000-0000-0000-0000-000000000000",
  "reason": "InappropriateContent", "note": "İncelenmesi gereken sorun ayrıntısı." }
```

`targetId` gerçek, erişim kapsamındaki kaydın GUID'si olmalıdır.
Neden değerleri: `IncorrectInformation`, `InappropriateContent`,
`SuspectedFraud`, `Other`. Açıklama en az 10, en fazla 500 karakterdir.
Aynı kullanıcı aynı nesneyi yalnızca bir kez bildirebilir. Her 10 dakikada
en fazla üç şikâyet isteğine izin verilir.

Karar gövdesi örneği:

```json
{ "status": "Escalated", "note": "Yetkili kurum biriminin ek incelemesi gerekiyor." }
```

Yalnızca `Dismissed` (şikâyet reddedildi) ve `Escalated` (ek inceleme gerekli)
nihai kararları kabul edilir. Karar zamanı, görevli kimliği ve not vaka
üzerinde saklanır. Aynı vaka tekrar sonuçlandırılamaz. Şikâyeti yapan
kişi, ilgili ilan sahibi veya sahiplik talebinin tarafı olan görevli
kendi vakasını inceleyemez.

**Gizlilik:** Şikâyet açıklamalarına kimlik numarası, adres,
şifre veya gereksiz kişisel bilgi yazılmamalı.
Fotoğraflar moderasyon API'si üzerinden paylaşılmaz. `Escalated` kararı
ilanı gizlemez veya eşyayı teslim etmez; bu işlem ancak sonraki kontrollü
kurumsal müdahale akışı tamamlandığında eklenebilir.

Yeni migration'lar `AddModerationCases` (SQLite) ve
`PostgresModerationCases` (PostgreSQL) olup yalnızca yeni tablo oluşturur.
Gerçek PostgreSQL'e otomatik migration uygulamadan önce yedek doğrulaması gerekir.

Yalnızca geçici SQLite ve sahte hesaplarla test:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-AdminRolesE2E.ps1 -RepoRoot (Get-Location).Path
```

## İlan görünürlüğü ve güvenli geri alma (Adım 28.4)

İlanın yaşam döngüsü (`Active`, `Resolved`, `Cancelled`) ile moderasyon
görünürlüğü (`IsHidden`) **ayrı** tutulur. Gizleme ilanı silmez veya
sahiplik/teslim durumunu değiştirmez. Başlangıçta bütün eski ilanların
`IsHidden` alanı `false` olarak oluşturulur.

| API | Yetki ve işlem |
| --- | --- |
| `PUT /api/v1/admin/reports/{id}/visibility` | Moderator veya üstü gizleme; Administrator veya üstü geri açma |
| `GET /api/v1/admin/visibility-audit` | Administrator veya üstü; gerekçeli geçmiş |

Bir ilanı gizlemek için bağlı, **Escalated** durumunda bir moderasyon dosyası
zorunludur. Moderatör kendi ilanını veya kendi bildirdiği şikâyeti gizleyemez.
Tekrar eden aynı görünürlük kararı `409 Conflict` sonucunu üretir. Geri açma
yalnızca `Administrator` rolüyle yapılabilir; her iki işlemde de en az 10
ve en fazla 500 karakterlik gerekçe yazılmalıdır.

```json
{ "hidden": true, "moderationCaseId": "00000000-0000-0000-0000-000000000000",
  "reason": "Bağımsız moderasyon incelemesinin ardından geçici gizleme." }
```

Geri açma için aynı endpoint'e `hidden: false` ve yeni gerekçe gönderilir;
`moderationCaseId` gerekli değildir. GUID örnektir; gerçek şikâyet kimliği
kullanılmalıdır.

Yeni `ReportVisibilityAudits` tablosunda aktör, hedef ilan, eski/yeni
görünürlük, bağlı şikâyet, gerekçe ve UTC zaman saklanır. Değişiklik ile
denetim kaydı aynı SQL transaction içinde yazılır. Dosya ve resim içerikleri
bu denetim tablosuna kopyalanmaz.

**Gizlenen ilanların davranışı:**

- Sahibi ilanı kendi kayıtlarında ve kendi fotoğraf endpoint'inde görmeye devam eder.
- Diğer kullanıcıların metin araması, Elasticsearch destekli arama,
  fotoğraf ve hibrit eşleştirme sonuçlarında aday olarak dönmez.
- Önbellekten gelen eşleşme adayları da her istekte veritabanıyla doğrulanır.
- Gizlenen ilan için sahiplik talebi oluşturulamaz; mevcut onaylı talep
  gizlilik kaldırılmadan teslim edilemez.
- Elasticsearch indeksindeki eski belge asenkron temizlenir; API veritabanını
  ayrıca kontrol ettiğinden arama sonuçlarında gizli kayıt gösterilmez.

SQLite için `AddReportVisibility`, PostgreSQL için `PostgresReportVisibility`
eklemeli migration'ları bulunur. **Gerçek PostgreSQL'e uygulamadan önce
yedek alıp geri yüklenebilirliğini doğrula.** Bu aşamadaki otomatik testler
geçici SQLite veritabanıyla çalışır:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-ApiE2E.ps1 -RepoRoot (Get-Location).Path
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-AdminRolesE2E.ps1 -RepoRoot (Get-Location).Path
```

## Yönetim paneli frontend entegrasyonu (Adım 28.5)

Yönetim ekranları için veritabanından güncel rol ve yetkileri veren
`GET /api/v1/admin/me` endpoint'i eklenmiştir.
`GET /api/v1/admin/reports?isHidden=true|false` filtrelemesi vardır.
Ayrı porttaki tarayıcı frontend'i, `Cors:AllowedOrigins:0` ile **açıkça**
yetkilendirildiğinde JWT başlığıyla admin API'lerine erişebilir.

Ekran/API haritası ve TypeScript istemcisi:
[`docs/admin-panel/README.md`](docs/admin-panel/README.md) ve
[`docs/admin-panel/admin-api.ts`](docs/admin-panel/admin-api.ts).

**Not:** Bunlar frontend entegrasyon sözleşmeleridir. Admin panelinin
web arayüzü ve browser E2E testleri henüz tamamlanmadı; uygulamadaki
gerçek yetki kontrolleri sunucu tarafında kalır.

## Gerçek admin paneli web prototipi (Adım 28.6)

Backend API'siyle canlı çalışan, bağımsız HTML/CSS/JavaScript arayüzü
[`apps/admin-panel/`](apps/admin-panel/) dizinine eklendi. Panelde
oturum açma, dashboard, ilan ve talep listeleri, moderasyon, roller ve
denetim geçmişi bulunur. Mevcut web/mobil frontend ekibinin projesinden
ayrı tutulur; ileride React vb. yapıya taşınabilir.

Gerçek PostgreSQL'e dokunmadan geçici SQLite ve örnek kayıtlarla
çalıştırmak için (Windows PowerShell):

```powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\apps\admin-panel\Run-LocalDemo.ps1 -RepoRoot (Get-Location).Path
```

Demo tarayıcıda `http://127.0.0.1:5173` üzerinde açılır; PowerShell'de
üretilen **geçici demo** hesap bilgileriyle giriş yapılır. Durdurmak ve
örnek verileri silmek için başlatıcı PowerShell'de ENTER'a bas.
[Güvenli demo ve kabul adımları](apps/admin-panel/README.md).

## Yönetim paneli dayanıklılık ve tarayıcı testleri (Adım 28.7)

Bağımsız admin panelinde hızlı sayfa geçişlerinde eski API yanıtları
iptal edilir; yetkisi geri alınan kullanıcı oturumu kapatılır.
Klavyeyle ana içeriğe geçiş, odak görünürlüğü, responsive menü
durumu ve erişilebilir tablo başlıkları iyileştirilmiştir.

Gerçek Chrome üzerinde çalışan, ancak gerçek API veya veritabanı
kullanmayan 10 senaryolu izole test paketi eklenmiştir:

```powershell
python -m pip install playwright
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\browser\Run-AdminBrowserE2E.ps1 -RepoRoot (Get-Location).Path
```

Tarayıcı testleri mevcut demo açıkken de çalıştırılabilir ve
PostgreSQL'e dokunmaz. Testlerin yerel Windows/Chrome sonucu henüz
doğrulanmadı. [Detaylı yönergeler](apps/admin-panel/README.md).

## PostgreSQL migration güvenlik kapısı (Adım 28.8)

PostgreSQL, artık geliştirme ortamı dâhil hiçbir ortamda API
başlatılırken kendiliğinden migrate edilmez. Bekleyen migration varsa
API hata verip durur. SQLite geliştirme davranışı değişmedi.

Yeni **veritabanına bağlanmayan** SQL/migration preflight ve
**ayrı tmpfs PostgreSQL konteyneri** üzerinde entegrasyon testleri:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresMigrationPreflight.ps1 -RepoRoot (Get-Location).Path
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-PostgresIsolatedSmoke.ps1 -RepoRoot (Get-Location).Path
```

Testler için eski admin demosunu önceden kapatmak DLL derleme çakışmasını
önler. Betikler mevcut Docker Compose volume'larına ve gerçek
PostgreSQL verilerine dokunmaz. [Ayrıntılı denetim planı](docs/postgres-migration-safety.md).

## Proje sınırları

**Henüz pilot veya canlı kullanım için hazır değildir.**
Yönetici paneli ve görevli rolleri, e-posta doğrulaması, kullanıcı bildirimleri,
yetkili sahiplik teyidi ve denetim kayıtları, kötüye kullanım kontrolleri,
kurum izinleri, KVKK süreçleri ve uçtan uca web/mobil entegrasyonu geliştirme
planındadır. Mevcut sahiplik doğrulaması gerçek dünya için yeterli bağımsız
doğrulama değildir. Eşleşme puanı yalnızca öneridir, sahiplik kanıtı değildir.
İzinsiz gerçek kullanıcı/eşya verisi kaydetme.
