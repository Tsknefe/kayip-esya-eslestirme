# Adım 34.8.4 — Teslim noktası mesajlaşma API taslağı

`/api/v1/pickup-conversations` altındaki tüm rotalar JWT ile korunur.
Kullanıcı–teslim noktası görüşmeleri, önceden oluşturulan `PickupConversations` ve
`PickupConversationMessages` tablolarında tutulur. Bu pakette **gerçek veritabanına
migration uygulanmaz**.

| İşlem | Metot | Rota |
|---|---|---|
| Görüşme başlat | POST | `/api/v1/pickup-conversations/` `{ "pickupLocationId": "GUID" }` |
| Kendi görüşmelerim | GET | `/api/v1/pickup-conversations/mine` |
| Yetkili görevli görüşmeleri | GET | `/api/v1/pickup-conversations/assigned` |
| Görüşme özeti | GET | `/api/v1/pickup-conversations/{id}` |
| Son 100 mesajı oku | GET | `/api/v1/pickup-conversations/{id}/messages` |
| Mesaj gönder | POST | `/api/v1/pickup-conversations/{id}/messages` `{ "body": "Merhaba" }` |
| Kendi görüşmeni kapat | PATCH | `/api/v1/pickup-conversations/{id}/close` |

- Görüşmeyi başlatmak için onaylı, aktif ve yapılandırılmış bir teslim noktası gerekir.
- Her istekte geçerli JWT öznesi, güncel veritabanı rolü ve aktif görevli ataması
  doğrulanır; istekte gönderilen görevli kimliğine güvenilmez.
- Yetkisiz görüşmelerin içeriği veya varlığı açıklanmaz (404).
- Mesaj uzunluğu 2–500; satır sonu ve kontrol karakterleri reddedilir.
  E-posta/telefon/IBAN/TC kimlik numarası şüphesi taşıyan metinler reddedilir,
  ancak bu kontrol tüm hassas metinleri yakalayamaz.
- Görevlinin rolü veya ataması iptal edilince sonraki isteklerinde erişimi kaldırılır.
- Kullanıcı kapattığı görüşmenin geçmişini okuyabilir; yeni mesaj gönderemez.
- Görüşme başına 100 mesaj sınırlaması, aynı görüşme üzerindeki mesaj yazmalarını
  sıralayan bir veritabanı işlemiyle uygulanır.
- **Sınırlama:** Görevli atamasının aynı anda iptali, mesaj gönderimi ve
  PostgreSQL/SQLite eşzamanlılık davranışı henüz uçtan uca yarış testleriyle
  doğrulanmadı. Üretimde açmadan önce test ve ek sertleştirme gerekir.
- Mesaj gövdeleri veritabanında **düz metindir**; uçtan uca şifreleme yoktur.
  Saklama/silme politikası, bildirim, denetim kaydı, kötüye kullanım kısıtları
  ve KVKK değerlendirmesi üretime çıkmadan önce gereklidir.
- Bu aşama arayüz, gerçek zamanlı bildirim veya canlı DB dağıtımı içermez.
