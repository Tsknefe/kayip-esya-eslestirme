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

## Proje sınırları

İlk geliştirme sürümüdür; **pilot veya canlı kullanım için hazır değildir**. Eksik: fotoğraf yükleme, e-posta doğrulama, güvenli sahiplik doğrulama ve teslim akışı, bildirim, abuse/rate-limit, kurum izinleri, denetim kaydı, EF Core migration ve KVKK süreçleri. Eşleşme puanı yalnızca öneridir, sahiplik kanıtı değildir. Gerçek kullanıcı/eşya verisini izinsiz kaydetme.
