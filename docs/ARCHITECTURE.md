# Teknik mimari - v0.1

```text
Web (Mustafa) ------\
                    > HTTPS REST API (FastAPI) --> Uygulama servisleri --> SQLAlchemy --> SQLite (gelistirme)
Mobil (Mustafa) ----/                     |                  |
                                         |                  +-- Benzerlik puanlama servisi
                                         +-- JWT / yetkilendirme
```

## Mantıksal modüller

| Modül | Dosya | Görev |
|---|---|---|
| Kimlik | `app/api/routes/auth.py` | Kayıt, token, profil |
| Raporlar | `app/api/routes/reports.py` | Kayıp / bulunan kayıt ve durum değişikliği |
| Eşleştirme | `app/services/matching.py` | Benzerlik puanlama ve açıklanabilir kurallar |
| Eşleşme API | `app/api/routes/matches.py` | Sadece rapor sahibi için öneri listesi |
| Veritabanı | `app/models.py`, `alembic/` | Tablolar, indeksler, geçişler |
| Erişim kontrolü | `app/api/deps.py` | Token doğrulama ve kullanıcı yükleme |

## MVP veri modeli

- `users`: `id`, `email`, `display_name`, `password_hash`, `created_at`
- `reports`: `id`, `owner_id`, `report_type`, `status`, `category`, `title`, `description`, `color`, `brand`, `location_text`, `occurred_at`, `created_at`
- Bire-çok: `users.id` -> `reports.owner_id`

## İlk puanlama

Aynı kategori ve farklı kayıt türü zorunludur. Kategori, renk, marka, konum metni, başlık ve zaman yakınlığı karşılaştırılır. Hiçbir hesap sahibi bu puanla **otomatik hak sahibi** olmaz. İlk kurallar deneysel başlangıçtır; test seti ve pilot ölçümlerinden sonra kalibre edilmeli. Üretimde sabit eşik bir doğruluk garantisi vermez.

## Bilinçli tasarım sınırları

- Çoğul dil ve kategori standardizasyonu tam değildir (API `category` serbest metin). Kategori normalizasyonu/ID listesi sonraki adım.
- Rapor listesi yalnızca kişinin kendi kayıtlarını verir; rastgele rapor görüntüleme kapalıdır.
- Eşleşme yanıtında e-posta, kullanıcı ID veya açıklama yoktur; ancak eşya bilgileri yine de özel olabilir.
- Şimdilik 500 en yeni karşı aday incelenir; ölçeklenince filtreleme/kuyruk/index gerekiyor.
- Rate limiting, abuse detection, e-posta doğrulama, tutarlı hata izleme, auth recovery, CSRF/CORS stratejisi ve kişisel veri saklama politikaları gerçek pilot öncesinde eklenecek.
