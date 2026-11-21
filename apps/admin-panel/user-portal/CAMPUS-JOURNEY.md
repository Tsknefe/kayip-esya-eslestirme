# Campus Journey Phase 2

## Başlangıç envanteri

| Ekran | İşlev ve bağımlılıklar |
| --- | --- |
| Giriş ve kayıt | `app.js` ile token, profil ve kayıt çağrıları. Token sekme belleğinde saklanır. Gizlilik taslağı ayrı HTML sayfasıdır. |
| Genel bakış | İlan ve gelen/gönderilen talep sayıları, gerçek API yanıtlarından. |
| İlanlarım | Kendi ilanları, harita konumu, metinsel ve hibrit eşleşme, fotoğraf yükleme/analiz/gizlilik/maskeleme ve başlık/marka düzenleme. `campus-map.js`, `vision-check.js`, `photo-privacy.js`, `photo-evidence.js`, `share-editor.js`, `brand-focus.js`, `report-identity.js`, `match-explanation.js`. |
| Yeni ilan | `guard.js`, `category-suggestion.js`, Leaflet harita seçici, tarayıcı ses tanıma/okuma ve API asistan taslağı. Bağımsız chatbot ekranı bu portal sürümünde yoktur. |
| İlan ara | Kimlik doğrulamalı arama; görünür ilan ve yayımlanmış fotoğraf erişimi. |
| Sahiplik talepleri | Gönderilen/gelen talepler, manuel inceleme, özel mesaj ve teslim kodu. `handover.js` ve yerel `qrcode-generator.js`. |
| Bildirimler | `notifications.js` ile liste, okunmamış sayı ve okundu işlemi. |
| Kampüs haritası | Yerel Leaflet ve `campus-map.js`, kullanıcının seçimiyle OpenStreetMap. |
| Teslim noktası mesajları | `pickup-chat.js` ile görüşme, gönderme, konum ve kullanıcı rollerine bağlı işlemler. |
| Gizlilik ve izinler | Bilgilendirme taslağı ve mevcut izin açıklamaları. |

`app.js`, portalın API ve gezinme merkezidir. `styles.css` ve mevcut
özellik stilleri (`pickup-chat.css`, `notifications.css`, `handover.css`)
bağımsız stil katmanları olarak korunur.

## Bu aşamanın sınırı ve geri alma

Onaylı Phase 1.1 çizimi ve kampüs rota işaretleri giriş, ilan dizini,
ilan detayı ve eşleşme sonuçlarına taşınır. Örnek kayıtlar ve prototip
menüsü bu portalda kullanılmaz. Yeni tema ve yardımcı JavaScript
`data-campus-journey` niteliğiyle açılır. Bu niteliği `index.html` içindeki
`html` etiketinden kaldırmak eski görünümü ve liste/sonuç yapısını geri getirir.
API uçları ve mevcut eylemler iki görünümde de aynıdır.

## Test raporu

- `node --test apps/admin-panel/tests/*.test.js` — mevcut 94 test geçti.
  `app.js` ve `campus-journey.js` sözdizimi denetiminden geçti.
- Linux Chromium 156'da 1920, 1440, 768 ve 390 piksel genişlikte giriş,
  ilan listesi, klavyeyle açılan detay, yetkili küçük fotoğraf ve iki
  eşleştirme türü denendi. Tarayıcıdaki puan, API yanıtıyla karşılaştırıldı.
  Kayıt formuna geçiş, odak sırası, Escape, sonuç kapatıldığında odağın
  geri dönmesi ve mobil yatay taşma denetlendi. Hareketi azaltma tercihiyle
  eşleşmelerin animasyonsuz gösterildiği doğrulandı.
- Asıl ASP.NET Core API'si geçici SQLite, iki sentetik hesap ve sentetik
  fotoğrafla çalıştırıldı. Sahiplik talebi oluşturma ve onaylama, teslim
  doğrulama eyleminin görünmesi, talep mesaj dizisinin açılması, bildirim,
  harita, teslim noktası mesajları ve gizlilik ekranlarına erişim doğrulandı.
  Temel akışta tarayıcıdan harici istek çıkmadı, JavaScript veya CSP hatası
  gözlenmedi. CSP metni başlangıç sürümüyle aynı.
- `data-campus-journey` kaldırıldığında eski giriş, ilan listesi ve
  eşleşme sonucu gerçek API ile doğrulandı.
- Windows 10 Chrome, fiziksel mobil cihaz ve ekran okuyucu çalıştırılmadı.
  Canlı OpenStreetMap katmanı, mikrofon, yerel AI, fotoğraf maskeleme ve
  mesaj gönderme bu tarayıcı koşusunun kapsamı dışındaydı.

Giriş, ilan dizini, ilan detayı ve eşleştirme için 1440 ve 390 pikselde
sekiz PNG, çalışma alanının `shared/downloads/campus-journey-phase-2`
dizininde bulunur. Ekran görüntülerindeki ilanlar test verisidir.

## Sonraki ekranlar

1. Genel bakış ile aramada mevcut API durumları için editoryal başlık,
   liste ve boş durum bileşenlerini uygulayın.
2. Yeni ilan ve fotoğraf/gizlilik araçlarında aynı form token'larını
   uygulayın. İzin onayları ve maskeleme tuvali akışlarını ayrıca test edin.
3. Talep, mesaj, teslim ve bildirim ekranlarında zaman çizgisi ve okundu
   durumlarının hiyerarşisini iyileştirin. İki hesapla yetki ve odak testlerini
   tekrarlayın.
4. Harita ve gizlilik sayfalarında kontrast, dokunmatik hedefler ve klavye
   erişimini kontrol edin. Dış harita ve mikrofon onaylarını koruyun.
