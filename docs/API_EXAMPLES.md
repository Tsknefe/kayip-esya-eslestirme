# API örnekleri

`/docs` arayüzüyle denemek en kolayıdır. Aşağıdakiler JSON örneğidir.

## Kullanıcı oluşturma

`POST /api/v1/auth/register`

```json
{
  "email": "ogrenci@example.com",
  "display_name": "Örnek Öğrenci",
  "password": "BuSadeceOrnek123!"
}
```

`POST /api/v1/auth/token` **JSON değil**, `application/x-www-form-urlencoded` kabul eder: `username=ogrenci@example.com&password=...`. Yanıt `access_token` içerir. Sonraki isteklerin `Authorization: Bearer <token>` başlığı olmalıdır.

## Kayıp eşya

`POST /api/v1/reports`

```json
{
  "report_type": "LOST",
  "category": "Kulaklık",
  "title": "Siyah Sony kulaklık",
  "description": "Şarj kutulu kablosuz kulaklık",
  "color": "Siyah",
  "brand": "Sony",
  "location_text": "Teknoloji Fakültesi Kütüphane",
  "occurred_at": "2026-10-20T12:00:00+03:00"
}
```

Aynı veriyle başka oturumda `report_type=FOUND` girildiğinde iki kayıt `GET /api/v1/reports/{id}/matches` ile kıyaslanabilir.

## Durum değişikliği

`PATCH /api/v1/reports/{id}/status`

```json
{"status": "RESOLVED"}
```

Geçerli durumlar `ACTIVE`, `RESOLVED`, `CANCELLED`. Bir kayıt `RESOLVED` olunca yeni eşleşme önerilerinden çıkar.
