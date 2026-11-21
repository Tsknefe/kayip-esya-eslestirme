# Adım 35.5 — Gelişmiş arama ve filtreleme

## 35.5.1: Backend ve gizlilik (geliştirme dalı; henüz yerel test edilmedi)

Eski `GET /api/v1/search/reports?q=...&limit=...` sözleşmesi korunur.
`q` yalnızca serbest metin araması için kullanıldığında mevcut Elasticsearch
aday bulma ve veritabanı kontrolü yolu çalışmaya devam eder.

Yeni isteğe bağlı filtreler:

| Parametre | Anlamı | Sınır |
| --- | --- | --- |
| `q` | Serbest metin, başlık / kategori / konum / marka (yapılandırılmış yolda) | 2–120 karakter |
| `reportType` | Yalnızca `Lost` veya `Found` | Diğerleri reddedilir |
| `category` | İlan kategorisinde metin eşleşmesi | 2–60 karakter |
| `brand` | Markada metin eşleşmesi | 1–60 karakter |
| `color` | Renkte metin eşleşmesi | 1–40 karakter |
| `location` | Yaklaşık olay konumunda metin eşleşmesi | 2–140 karakter |
| `from`, `to` | Olay tarihi, UTC `yyyy-MM-dd` | 2000–2100; `to` dahil |
| `limit` | En fazla dönecek sonuç | 1–50; varsayılan 20 |

En az bir gerçek arama koşulu zorunludur; boş bir sorguyla tüm ilanların
listelenmesi reddedilir. Sonuçlar yeni ilandan eskiye, aynı zamanlarda sabit
kimlik sırasıyla sınırlanır. **Filtreler sonuç kümesi sınırlandırılmadan önce
veritabanında uygulanır**. Bu nedenle Elasticsearch'in sınırlı aday listesinden
filtrelemenin neden olduğu eksik sonuç riski yoktur.

### Örnekler

- `/api/v1/search/reports?reportType=Found&brand=Sony&color=Siyah&limit=20`
- `/api/v1/search/reports?q=kulaklik&category=Elektronik&from=2026-11-01&to=2026-11-21`
- `/api/v1/search/reports?location=Kutuphane&reportType=Lost`

### Güvenlik ve veri sınırları

- API **kimlik doğrulaması** ister, ayrıca kullanıcı başına 30/dakikalık hız sınırı
  uygulanır.
- Yetkili kullanıcı **kendi ilanlarını**, gizlenmiş ilanları, çözülen/iptal edilen
  kayıtları bu aramada göremez.
- `MatchPreview` yanıtında kullanıcı ID'si, e-posta, telefon,
  özel açıklama, sahiplik kanıtı veya JWT bulunmaz.
- Geçersiz tarih, terim veya sınır `400`, yetkisiz istek `401`,
  hız sınırı aşımı `429` ile karşılanır.
- Alanlar için basit veritabanı `lower/contains` eşleştirmesi kullanılır;
  **Türkçe karakterlerin aksan bağımsız eşdeğerliği henüz garanti edilmez**.
- Bu adım migration oluşturmaz veya çalıştırmaz. Veritabanı şeması aynı kalır.
- Büyük ölçekli üretim kullanımı öncesinde indeks, sayfalama ve yük testi gerekir.

### Test planı

- `ReportSearchFiltersTests`: argüman doğrulama, UTC tarihler, veri görünürlüğü,
  tüm alanların birlikte uygulanması, üst sınır.
- `Run-ApiE2E.ps1`: geçici SQLite üzerinden yetkisiz sorgu, geçersiz filtre,
  görünürlük, bağımsız alanların birlikte uygulanması, tarih sınırı,
  gizli alanların dönmemesi.
- PostgreSQL için sorgu çevirisi ayrı izole HTTP testinde doğrulanmalı;
  SQLite testi tek başına PostgreSQL'in canlı davranışını kanıtlamaz.
- Web portalındaki filtre formu **35.5.2** kapsamında geliştirilecektir.

> Bu belgede testler henüz tamamlanmış olarak sunulmamaktadır.
