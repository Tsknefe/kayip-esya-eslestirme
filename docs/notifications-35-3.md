# Adım 35.3.1 — Kullanıcıya özel uygulama içi bildirim merkezi (geliştirme dalı)

> Durum: Kod hazırlığı tamamlandı; henüz yerel .NET/HTTP testleri yapılmadı, SQLite/PostgreSQL EF migration dosyaları scaffold edilmedi ve `main` dalına birleştirilmedi.

## Kapsam

- Başlangıç olayları: sahiplik talebi alındı, talep incelendi, özel talep mesajı alındı, eşya teslim edildi.
- Mesaj içeriği, e-posta, telefon, kullanıcı adı, ilan açıklaması veya bildirim yazarı/karşı taraf kimliği bildirim tablosunda **tutulmaz**.
- `UserNotifications`: `Id`, `RecipientId`, `Kind`, `ResourceId` (sahiplik talebi kimliği), `EventKey` (tekil olay anahtarı), `CreatedAtUtc`, `ReadAtUtc`.
- Aynı alıcıya aynı `EventKey` tekrar eklenmesini önleyen benzersiz veritabanı indeksi. Olay oluşturma mevcut API transaction/SaveChanges işlemine dahildir.
- Aynı kişinin kendi gerçekleştirdiği eylem için bildirim üretilmez.

## API

JWT gerektirir; bildirimler sadece token kimliğiyle eşleşen alıcıya döner. `RecipientId` istemciden alınmaz.

- `GET /api/v1/notifications/` — en yeni ilk 50 bildirim, `id/kind/resourceId/createdAtUtc/isRead`; olay anahtarı veya kişisel veri dönmez.
- `GET /api/v1/notifications/unread-count` — yalnızca kendi okunmamış bildirim sayısı.
- `POST /api/v1/notifications/{id}/read` — yalnızca kendi bildirimi; aynı bildirim tekrar okunmuş işaretlenebilir, yabancı bildirim 404.
- JWT kimliği veya IP'ye göre dakikada 60 bildirim API isteği (ayrı hız sınırı).

## Sınırlar ve devam işleri

- İlk aşama uygulama içi bildirimlerdir; gerçek zamanlı push, e-posta, SMS ve FCM yoktur.
- Teslim noktası görevlilerinin mesaj bildirimleri, eşleşme önerileri, filtreler, sayfalama ve kullanıcı arayüzü **sonraki aşamalardır**.
- Bildirim `ResourceId` kullanıcı tarafında gezinme amaçlıdır. Gerçek sahiplik talebine erişim yine ilgili API'nin mevcut yetki/gizlilik kurallarından geçmelidir.
- Saklama ve silme politikaları Adım 35.2'de ele alınacak; dağıtımdan önce tamamlanmalı.
- SQLite ve PostgreSQL migration dosyalarını her provider için EF Core aracıyla ayrı üretin ve `has-pending-model-changes` kontrollerinden geçirin.
- Yeni migration asla gerçek PostgreSQL'e otomatik uygulanmamalı; mevcut üretim/Compose DB'ye geçiş ancak açık onayla yapılmalı.

## Doğrulama kapıları

1. Ayrı branch ile `dotnet build`, tüm .NET testleri, her iki EF Core model snapshot kontrolü.
2. Test betiği `tests/e2e/Run-ApiE2E.ps1` yalnızca geçici SQLite kullanır. Bildirim üyeliği, üçüncü kişi 404, anonim 401, okundu/tekrar okundu, okunmamış sayaç ve event-kind kontrolleri içerir.
3. Geçici PostgreSQL 17'de güncel migration zinciri ve olay akışı ayrıca sınanacak.
4. GitHub Actions çalıştırılması ve gerçek DB migration onayı sonraki adımlardır.

Bu dosya doğrulanmadan özellik 'tamamlandı' olarak etiketlenmez.
