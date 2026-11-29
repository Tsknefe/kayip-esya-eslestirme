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

## Aşama 5.41–5.42 — Kampüs dizini ve işaret grupları

Yerel dizin `apps/admin-panel/user-portal/campus-directory.js` dosyasında
tutulur. Tam ad ve açıkça listelenen yazım biçimleri eşleşir. Kısmi adlar ve ayrı
üniversitelerin fakülteleri eş anlamlı sayılmaz. Yeni kayıt eklerken ad ve
koordinat dayanaklarını ayrı doğrulayın. Güvenilir bina noktası yoksa `point: null`
bırakın. Dizin, ilan konumlarına koordinat yazmaz.

| Dizin kaydı | Ad kaynağı ve koordinat kapsamı |
| --- | --- |
| Alâeddin Keykubat Yerleşkesi | Üniversitenin [yerleşke adresi](https://selcuk.edu.tr/birim/sayfa/5348/kalite-politikamiz-5063) ve [kampüs alanı](https://www.openstreetmap.org/way/127157586). [Alan için yayımlanan yaklaşık merkez](https://mapcarta.com/W127157586) üç ondalığa yuvarlanır. Bina, giriş veya yaya rotası göstermez. |
| Teknoloji Fakültesi | [Üniversitenin fakülte sayfası](https://selcuk.edu.tr/birim/teknoloji/5348) adresi doğrular. [Üniversitenin arşivindeki teşkilat kanunu](https://arsivadmin.selcuk.edu.tr/BirimDosyalar/Dosyalar/saglik_bilimleri_fakultesi/Mevzuat-Y%C3%BCksek%C3%B6%C4%9Fretim%20Kurumlar%C4%B1%20Te%C5%9Fkilat%C4%B1%20Kanunu.pdf) Teknik Eğitim Fakültesinden Teknoloji Fakültesine geçişi açıklar. Bu tarihî arama adı aynı bina anlamına gelmez. Bina koordinatı doğrulanmadı. |
| Prof. Dr. Erol Güngör Kütüphanesi | [Üniversitenin merkez kütüphane sayfası](https://selcuk.edu.tr/anasayfa/detay/39880). Bina koordinatı dizine eklenmedi. |

Dizin araması yereldir. OpenStreetMap altlığı her harita açılışında açık kullanıcı
onayı ister. Altlık üzerindeki bina etiketleri eski olabilir. Bina noktası
doğrulanmadığında ilan sahibi konumu haritada elle seçer ve yayımlamayı ayrıca
onaylar. Tam tıklama yalnızca geçici tarayıcı işaretidir. API'ye üç ondalıklı
koordinat gider ve yaklaşık 80 metrelik seçim dairesi korunur.

Harita, ekranda üst üste binen veya aynı koordinattaki kayıtları gruplar.
Grup açılır penceresinde her kayıt kendi türüyle listelenir ve onaylı teslim
noktalarının mesajlaşma eylemleri korunur. Yakınlaştırma, pencere boyutu ve
filtreler grupları günceller. Altlık yüklenmezse konum listesi kullanılabilir.
