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

1. `POST /api/v1/auth/register`: `{ "email":"deneme@example.com", "displayName":"Deneme", "password":"Deneme123!" }`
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

## Yönetici API'si (Adım 28.1 — yalnızca okuma)

Yönetici panelinin ilk backend API'leri:

- `GET /api/v1/admin/summary` — aktif kayıp/bulunan, kullanıcı, onay/teslim sayıları.
- `GET /api/v1/admin/users?offset=0&limit=20` — sınırlı kullanıcı özeti; e-posta veya parola özeti döndürmez.
- `GET /api/v1/admin/reports?status=Active&reportType=Lost&offset=0&limit=20` — ilan listesi.
- `GET /api/v1/admin/claims?status=Pending&offset=0&limit=20` — sahiplik talepleri.

**Güvenlik:** JWT tek başına yeterli değildir. Her istekte hesabın veritabanında
bulunması ve GUID'sinin açık yönetici izin listesinde olması gerekir. Normal
kayıt veya giriş işlemi yönetici yetkisi vermez. Liste boşsa hiçbir hesap
yönetici sayılmaz. Bu aşamada yönetici uç noktaları **yalnızca okunabilir**;
kullanıcı rolleri, kayıtlar veya teslim süreçleri değiştirilemez.

Yalnızca yerel geliştirme için, uygulamadaki mevcut kullanıcı hesabının GUID'sini
`GET /api/v1/auth/me` ile öğrendikten sonra aşağıdaki örnekle erişim verebilirsin:

```powershell
dotnet user-secrets set "Admin:UserIds:0" "<hesabın-guid-değeri>" --project .\src\KayipEsya.Api
```

Değişiklikten sonra API'yi yeniden başlat. GUID'yi asla koda, GitHub'a veya
paylaşılan ekran görüntülerine koyma. Yönetici izinleri JWT içindeki rol
bilgisine göre değil, sunucunun yerel izin listesine göre kontrol edilir.

Bu yöntem **geçici geliştirme çözümüdür**. Kalıcı ve denetimli rol yönetimi,
ayrı kurum/görevli izinleri, 2FA ve işlem geçmişi canlı kullanım öncesinde
geliştirilecektir.

## Proje sınırları

**Henüz pilot veya canlı kullanım için hazır değildir.**
Yönetici paneli ve görevli rolleri, e-posta doğrulaması, kullanıcı bildirimleri,
yetkili sahiplik teyidi ve denetim kayıtları, kötüye kullanım kontrolleri,
kurum izinleri, KVKK süreçleri ve uçtan uca web/mobil entegrasyonu geliştirme
planındadır. Mevcut sahiplik doğrulaması gerçek dünya için yeterli bağımsız
doğrulama değildir. Eşleşme puanı yalnızca öneridir, sahiplik kanıtı değildir.
İzinsiz gerçek kullanıcı/eşya verisi kaydetme.
