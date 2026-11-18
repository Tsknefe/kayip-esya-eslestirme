# Adım 34.7.3 — Yaklaşık kayıp/buluntu koordinatları

- Kullanıcı yalnızca açık onayla bir harita işareti seçebilir; konum metni zorunlu kalır.
- İlan koordinatları nullable `Latitude`, `Longitude` alanlarıdır. Eski ilanlar null kalır.
- Sunucu koordinat çiftini doğrular ve üç ondalığa yuvarlayarak (~100 m) kaydeder.
- `GET /api/v1/reports/map-pins`: yalnızca kimliği doğrulanmış kullanıcılar, `Active` ve `!IsHidden` ilanlar, en çok 200 kayıt; sahip/iletişim bilgisi yoktur.
- `PATCH /api/v1/reports/{id}/map-location`: yalnızca aktif, görünür ilanın sahibi güncelleyebilir ya da her ikisini `null` göndererek silebilir.
- İlan oluşturma `CreateReportRequest` koordinatları isteğe bağlı kabul eder; mevcut istemciler çalışmaya devam eder.
- Harita altlığı üçüncü taraf OpenStreetMap hizmetidir; kullanıcı onayı olmadan harita yüklenmez, cihaz GPS bilgisi istenmez.
- Koordinatların yaklaşık 100 m çözünürlüğü bazı ortamlarda yine hassas olabilir. Kamuya açmadan önce KVKK, kurum onayı, veri saklama ve moderasyon süreçleri değerlendirilmeli.
- Yeni SQLite ve PostgreSQL migration'ları yalnızca **üretilir**; mevcut veritabanına otomatik uygulanmaz.
- Gerçek API ve veritabanı entegrasyonu ayrıca izole test edilmelidir; JavaScript ve .NET birim testleri tek başına bunun yerini tutmaz.
