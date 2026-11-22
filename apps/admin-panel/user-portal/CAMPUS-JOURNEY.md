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

## Phase 2.1

- Masaüstünde bölüm düğmeleri satıra sığmadığında alt satıra geçer. Dar
  ekranlarda tek açılır bölüm seçici aynı navigasyon öğelerini kullanır.
  Açıldığında etkin bölüm, Escape sonrasında açma düğmesi ve bölüm
  değiştiğinde yeni sayfanın başlığı odaklanır.
- İlan detayında metinsel ve hibrit eşleşme ile fotoğraf yükleme açık
  kalır. Harita, analiz, ilan bilgileri ve gizlilik işlemleri yerleşik
  HTML açılır bölümlerindedir. Escape önce iç bölümü kapatır.
- Bölüm değişiminde eski görünüm DOM'dan çıkar, okuma istekleri iptal
  edilir ve artık geçerli olmayan yanıtlar ekrana işlenmez. Gönderilmiş
  yazma isteği sunucuda tamamlanabilir. Arama ve eşleşmede yeni istek,
  önceki sonucu devralır. Çalışma ekranlarının başlığı kompakt tutulur.
- Sabit geliştirme etiketi kaldırıldı. Kayıt ve ilan düzeltme onayları
  işlemi tarif eder. Kurulum ortamına özel mesajlar gelecekte dağıtım
  yapılandırmasından sağlanabilir.

### Windows demo uyumluluğu

Mevcut Windows EXE, Kestrel'i loopback üzerinde işletim sisteminin ayırdığı
bir portta açar. Uygulama `/demo/portal/` ve API'yi aynı origin'den sunar.
Paketlenmiş portal bu yol ve `127.0.0.1` altında
`window.location.origin` kullanır. Sunucudaki CSP başlığı yalnızca aynı
origin'e bağlantı verir. Demo HTML'indeki CSP de aynı origin'e izin verir.

Phase 2.1 tarayıcı portalı geliştirme için mevcut `http://127.0.0.1:5080`
API konumunu ve mevcut CSP'yi korur. Yeni bir Windows paketi hazırlanırken
portal kaynakları ve yerel bağımlılıkları `demo-web/portal` altına alınmalı,
demo kopyasında API yolu origin'e göre çözümlenmeli ve demo HTML'indeki
`connect-src 'self'` korunmalı. İki CSP politikası birlikte uygulanır.
Demo başlığına kaynak eklemek, HTML politikasındaki kısıtı kaldırmaz.
Mevcut paketleme, Windows portalına özel yönetim bağlantısını ve
kapatılmış özelliklere ilişkin demo davranışını da korumalı. Host ve
Origin denetimleri sunucuda olduğu gibi kalmalı.

Bu yaklaşım mevcut ZIP ve paketleyici kaynağı okunarak doğrulandı.
Phase 2.1 içeren Windows EXE bu aşamada yeniden paketlenmedi veya
Windows'ta çalıştırılmadı.

### Phase 2.1 doğrulaması

- Mevcut 94 JavaScript testi, değişen JavaScript dosyalarının sözdizimi ve
  `git diff --check` geçti.
- Linux Chromium 156, yerel ASP.NET Core API, geçici SQLite ve sentetik
  hesaplarla 320, 390, 768, 1440 ve 1920 pikselde test edildi. Dokunmatik
  menü, klavye odağı ve Escape, ilan detay grupları, mobil yatay taşma,
  yetkili küçük fotoğraf ve gerçek metinsel/hibrit puan doğrulandı.
  390 piksel koşusunda azaltılmış hareket açıkken animasyon görülmedi.
- Sahiplik talebi oluşturma, ikinci hesapla onaylama ve teslim kısayolu
  doğrulandı. Geciktirilen ilan listesi yanıtı ve başarılı konum kaldırma
  yanıtı, gezinme sonrasında açık ekranı değiştirmedi. Tema kapatıldığında
  eski ilan ve eşleştirme görünümü gerçek API ile açıldı.
- CSP metni önceki sürümle aynı. Test sırasında tarayıcı JavaScript hatası,
  CSP ihlali veya harici istek gözlenmedi. Fotoğraf yükleme, yetkili
  görüntüleme, özel maskeli önizleme ve ilan başlığı değişikliği gerçek API
  ile tamamlandı. Yerel AI etkin olmadığı için fotoğraf analizi, gizlilik
  denetimi ve marka incelemesinde 503 akışı doğrulandı. Fotoğraf yayımlama,
  canlı harita altlığı, fiziksel mobil cihaz, ekran okuyucu ve Windows
  tarayıcı koşusu kapsam dışındaydı.

Ekran görüntüleri çalışma alanında
`shared/downloads/campus-journey-phase-2-1` dizinindedir.

## Phase 3A

- Genel bakış, aktif ilanları ve gönderilen/alınan talepleri mevcut kullanıcı
  uçlarından, okunmamış bildirim sayısını bildirim API'sinden alır. Son
  hareketlerde tarihli ilan ve talep kayıtları gösterilir. Bildirim sayısı
  alınamazsa kullanıcıya durum bildirilir.
- Yeni ilan üç adımda tamamlanır. Alanlar ve yaklaşık konum oturum belleğinde
  kalır. Taslak çıkışta ve başarılı kayıtta temizlenir. Gönderim öncesinde
  mevcut gizlilik ön kontrolü ve açık onay kullanılır. Bekleyen yazma tekrar
  başlatılmaz. Fotoğraf, kayıt oluşunca ayrı bir onaylı eylemle yüklenir.
- Arama, mevcut uçtan gelen sonuçları türüne göre gruplar. Detaylar API'nin
  görünür önizleme alanlarını kullanır. Fotoğrafı görmek açık bir eylemdir ve
  yalnızca mevcut yetkili `photo/shared` ucu çağrılır.
- Harita önce onaylı teslim noktalarını ve yaklaşık ilan konumlarını listeler.
  OpenStreetMap altlığı onaydan sonra açılır. Altlıkta hiç karo yüklenemezse
  konum listesine dönülür. Cihaz konumu istenmez.
- Phase 3B için sahiplik talepleri, bildirimler, özel mesajlaşma ve teslim
  ekranlarının görsel uyarlaması kaldı.

Windows taşınabilir paketine ileride aktarılırken `campus-core.js` ve
`campus-core.css` de `demo-web/portal` içine alınmalıdır. Phase 2.1'de
belgelenen aynı origin API ve CSP uyarlaması uygulanmalı. Paket
fotoğraf ve dış harita erişimini kapatıyorsa yeni ilan onayındaki
fotoğraf eylemi, arama önizlemesi ve harita açma eylemi de bu seçime
uymalıdır. Bu aşamada Windows paketi yeniden üretilmedi.

### Phase 3A doğrulaması

- Node testleri 94 mevcut + 7 yeni test, tamamı başarılı. İki mevcut statik kontrol, formun
  aynı POST çağrısına eklenen istek ömrü parametresini kabul eder. Gizlilik
  ön kontrolü ve POST sırasına ilişkin denetim korunur.
- 320, 390, 768, 1440 ve 1920 pikselde yerel ASP.NET Core API, geçici SQLite,
  üç sentetik hesap, sentetik ilanlar ve bir test fotoğrafıyla Chromium
  koşusu yapıldı. Menü, odak ve klavye, dar ekranda yatay taşma, azaltılmış
  hareket ve mevcut CSP denetlendi.
- Gönderilen ve alınan talepler ile okunmamış bildirim sayıları gerçek
  sahiplik talebi oluşturarak iki ayrı hesapla doğrulandı.
- İlan oluşturuldu, beklerken ikinci gönderim API'ye ulaşmadı, kategori
  önerisi açıkça uygulandı ve form başka bölüme gidip dönüldüğünde korundu.
  Fotoğraf yükleme ve sahibinin orijinale erişimi başarılıydı. Başka hesap
  özel orijinali ve yayımlanmamış önizlemeyi alamadı.
- Aramada normal, boş, hata ve geciken yanıt durumları kontrol edildi. Harita
  onayı reddedildiğinde dış istek denenmedi. Onaydan sonra karo istekleri
  testte tarayıcıdan kesildi ve metin listesi geri geldi.
- Canlı harita altlığı, fiziksel mobil cihaz, ekran okuyucu, mikrofon ve
  Windows Chrome çalıştırılmadı. Yerel görsel AI testte kapalıydı ve yeni
  maskeli fotoğraf yayımlama denenmedi.

Sekiz ekran görüntüsü çalışma alanında
`shared/downloads/campus-journey-phase-3a` dizinindedir.

## Phase 3B

Phase 3A tabanı `bf0e25094f953f9e79b203731c3602a6cd525bb3`.

- Sahiplik talepleri gelen ve gönderilen olarak ayrılır. Geçmiş; oluşturma,
  inceleme ve teslim tarihlerini API sağladığında gösterir. İptal tarihi
  mevcut API'de sunulmadığı için iptal durumu rozetle görünür. Karşı ilanın
  bilgisi yalnızca mevcut eşleşme API'sinin yetkili görünür önizlemesinden
  alınır. Önizleme dönmezse talep içindeki ilan numarası kalır.
- Bildirim merkezi okunmuş ve okunmamış kayıtları tür ikonlarıyla düzenler.
  Okundu işlemi ve sayaç mevcut API'yi kullanır. Özel mesajlar sunucudan
  doğrulanmış kayıtlarla çizilir. Teslim noktası görüşmeleri başvuran ve
  atanmış görevli görünümlerini ayırır.
- Tek kullanımlık teslim kodu açık eylemle alınır. QR yerel bileşenle
  oluşturulur. Kod ve QR bildirim amaçlı canlı bölgeye eklenmez. Escape
  kodu DOM'dan kaldırır. Fiziksel teslim onayı ve kodun sunucuda
  doğrulanması teslim adımının parçasıdır.
- Geçici istek kilidi aynı sekme ve oturumdaki bekleyen tekrarları önler.
  Geciken yanıtlar eski panel veya ekranı güncellemez. Başka sekmelerde
  sunucunun mevcut durum ve tekrar kullanım kuralları geçerlidir.
- Gizlilik ekranı taslak olduğunu belirtir. Orijinal fotoğraf, maskeli
  paylaşım, konum, dış harita, sesli giriş ve yerel AI açıklanır.
- `data-campus-journey` kaldırıldığında dekoratif Phase 3B stilleri ve
  animasyonları kapanır ve mevcut işlevler erişilebilir kalır.
  Sonraki Windows paketine `campus-trust.js` ve
  `campus-trust.css` yerel portal kaynaklarıyla birlikte eklenmelidir.

### Phase 3B doğrulaması

- 101 mevcut ve 6 yeni JavaScript testi geçti. Sözdizimi, diff ve aynı
  CSP metni denetlendi.
- Linux Chromium 156, gerçek ASP.NET Core API ve geçici SQLite ile
  320, 390, 768, 1440 ve 1920 px genişlikte çalıştırıldı. Üç sentetik hesap
  kullanıldı. Görevli rolü ve ataması geçici test verisine işlendi.
- Talep oluşturma, inceleme, onay, ret, iptal, üçüncü hesap erişim reddi,
  özel mesaj, gecikmiş gönderim ve çift gönderim koruması doğrulandı.
  Bildirimi okundu işaretleme ve sayaç, iki rolün teslim noktası yazışması,
  kod üretimi, geçersiz kod, teslim doğrulama ve tekrar kullanım reddi
  gerçek API üzerinden sınandı.
- Yükleme, boş ve hata durumları, hızlı gezinme, klavye odağı, Escape,
  dokunmatik gezinme, dar ekran taşması ve azaltılmış hareket denetlendi.
  Harici istek ve CSP ihlali gözlenmedi. 1440 ve 390 px ekran görüntüleri
  `shared/downloads/campus-journey-phase-3b` dizinindedir.
  Kod ve QR görüntü alınmadan önce ekranda bulunmuyordu.

### Phase 4 öncesi

Gerçek Windows paketi, fiziksel dokunmatik cihaz, ekran okuyucu ve fiziksel
QR okutma ayrı ayrı doğrulanmalıdır. Gerçek PostgreSQL üzerinde eşzamanlılık
bu arayüz koşusunun kapsamı dışındadır. İstek kilidi, ağdan yanıt alınamadığı
halde sunucuda tamamlanan yazmayı veya ayrı sekmelerden gönderimi
sunucu düzeyinde tekilleştirmez. Mevcut sistemde canlı push ve hukuken
geçerli onam kaydı akışa eklenmedi.
Mevcut sunucu denetimi, sonuna nokta eklenen sentetik e-posta örneğini
reddetmedi. İletişim bilgisi filtresinin bu sınır durumu Phase 4 için
ayrıca ele alınmalıdır.
