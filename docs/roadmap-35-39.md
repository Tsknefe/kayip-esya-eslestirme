# Akıllı Kayıp Eşya Eşleştirme Sistemi — Adım 35–39 Yol Haritası

> Durum: Planlandı. Bu belge yeni özelliklerin uygulanmış veya doğrulanmış olduğu anlamına gelmez.
> Başlangıç: 19 Kasım 2026; referans `main`: `02dcc95dcdc5087dd5ebe3ff4d83a8d3765b7626`.
> İlke: Her özellik ayrı dal/PR, yerel testler, kritik veritabanı işlemleri için izole prova. Yayınlama en sona bırakılmıştır.

## Korunacak mevcut altyapı

- .NET 10 Minimal API, JWT ve rol/yetki kontrolleri.
- SQLite geliştirme ve PostgreSQL dağıtım modelleri; ayrı EF Core migration zincirleri.
- İlanlar, kategorilendirme/eşleştirme, sahiplik başvuruları ve özel mesajlaşma.
- Kampüs haritası, teslim noktaları, görevli atamaları ve görevli mesajlaşması.
- `main` üzerinde tamamlanan Adım 34 bütünleşik testleri: önceki yerel koşularda 265 .NET, 80 JavaScript ve 219 SQLite HTTP kontrolü başarılı; bunlar gelecekteki her değişiklik için tekrar koşturulmalıdır.
- GitHub Actions'ın geçmişte ödeme/harcama limiti engeli nedeniyle çalışmamış olması, CI'ın yeşil olduğu anlamına gelmez.

## Adım 35 — Güvenlik, veritabanı ve temel ürün özellikleri

### 35.1 Mevcut veriyi koruyan PostgreSQL yükseltme provası (ilk iş)

- Gerçek Compose PostgreSQL'i, `pgdata` volume'ünü ve mevcut yedekleri **değiştirme**.
- Önceden doğrulanan `pg_dump` yedeğini yalnızca yeni, geçici, ağ portu yayınlamayan PostgreSQL 17 konteynerinde geri yükle.
- Veritabanı `__EFMigrationsHistory` kayıtlarını ve eski kullanıcı/ilan/başvuru sayıları ile kimliksiz içerik parmak izlerini al; asıl kullanıcı verilerini terminale/loglara yazma.
- Güncel `main` için idempotent SQL'i çevrimdışı oluştur, incele ve **yalnızca geçici yedek kopyasına** uygula.
- Beklenen migration kimliklerini, `ClaimMessages`, `PickupConversations`, `PickupConversationMessages` ve teslim noktası tablolarını denetle.
- SQL'i yeniden çalıştırıp idempotency doğrula; başlangıç verileri korunmuş olmalı.
- Tarih sırası geriye düşen migration'ları ve yeni migration geçmişini özellikle denetle.
- Gerçek PostgreSQL'e herhangi bir migration uygulamak ayrı açık kullanıcı onayı, güncel yedek, geri dönüş planı ve bakım penceresi gerektirir.

**Kabul ölçütü:** Tamamı geçici ortamda, eski veriler korunarak güncel şemaya yükseltme başarıyla tamamlanır; gerçek veritabanına yazılmaz.

### 35.2 Mesaj ve hesap verisi yaşam döngüsü

- Mesaj, görsel, ilan, hesap ve denetim kayıtları için saklama/imha politikası belirle.
- Hesap kapatma, ilan silme, mesaj erişim iptali ve yetkilerin anlık etkisini uygula.
- Yetkisiz kullanıcılara kişisel bilgiyi veya kaydın varlığını sızdırma; KVKK bilgilendirme ve kullanıcı haklarını yayın öncesinde değerlendir.

### 35.3 Bildirim merkezi (ilk yeni kullanıcı özelliği)

- Sahiplik talebi, eşleşme, yeni mesaj, onay/red ve teslim durumları için uygulama içi bildirimler.
- Sunucuda kullanıcıya özel kayıt, okundu/okunmadı, sayfalama, tekrar/çift olay önleme.
- Bildirim metinlerinde karşı tarafın kimliği veya hassas eşya ayrıntıları sızdırılmasın.
- Başlangıçta e-posta/SMS/FCM zorunlu değil; mobil push daha sonraki Flutter aşamasına bırakılır.

### 35.4 Teslimat takibi ve güvenli QR / tek kullanımlık kod

- Başvuru -> inceleme -> onay -> teslim planı -> teslim edildi/iptal edildi olay akışını açık durum kurallarıyla yönet.
- Tek kullanımlık, kısa ömürlü, yüksek entropili teslim kodu/QR; sunucu tarafında doğrulama, yeniden kullanım engeli ve denetim kaydı.
- Kodu kullanabilen görevli güncel aktif atamayla yetkili olmalı; kod tahminine karşı kota ve tekrar oynatma koruması.
- **QR tek başına sahiplik kanıtı değildir.** Mevcut sahiplik doğrulaması ve insan kontrolü zorunlu.
- Hiçbir zaman kullanıcının iletişim bilgilerini veya gizli token'larını QR içine koyma.

### 35.5 Gelişmiş arama ve filtreleme

- Eşya türü, kategori, marka, renk, tarih aralığı, kampüs bölgesi ve durum filtreleri.
- Yetkilendirilmiş görünürlük, sayfalama, geçerli sıralama ve sorgu limitleri.
- Gizli/pasif ilanlar ve sahiplik başvuruları arama sonuçları veya sayımlar üzerinden sızmamalı.

### 35.6 Yönetim istatistikleri

- Toplam kayıp/bulunan/teslim edilen ilanlar, çözüm süresi, aktif teslim noktaları.
- Yetkili yöneticiyle sınırlı, mümkün olduğunca toplulaştırılmış/anonim sonuçlar; küçük gruplarda kimlik çıkarımına karşı dikkat.
- Önce sayımlar ve performans doğruluğu; grafik gösterimi Adım 36'da.

### 35.7 Erişilebilirlik, görsel tutarlılığı ve kötüye kullanım

- Klavye/ekran okuyucu/yüksek kontrast/büyük yazı ile erişilebilir akış; WCAG 2.2 AA hedefi.
- Fotoğraf–ilan adı uyumsuzluğu ve AI kategori tahminini yalnızca destekleyici uyarı olarak göster; otomatik kesin sahiplik kararı üretme.
- Yanlış/sahte ilan ve mesaj şikâyeti, moderasyon, sınırlandırma ve güvenli denetim izi.

## Adım 36 — Web frontend

- Kullanıcı portalında mobil uyumlu ilan oluşturma, arama, harita ve iki ayrı mesajlaşma deneyimi.
- Bildirim merkezi, teslim durumu, görevli doğrulama ve yönetici istatistik arayüzleri.
- Sunucu tarafındaki erişim kuralları istemcide tekrar edilse bile asıl güvenlik API'de kalmalı.
- Erişilebilirlik, yüklenme/boş/hata durumları ve gerçek kullanıcı senaryoları testleri.

## Adım 37 — Flutter mobil

- Ayrı Flutter/Dart istemcisi mevcut .NET API'ye HTTPS ile bağlanır; ikinci backend yazılmaz.
- Android öncelikli; güvenli oturum saklama, kamera/fotoğraf, arama/harita, bildirim, mesaj ve teslim durumu.
- Android Studio, Flutter, Android SDK/JDK ve önbellekler mümkün olduğunca D: diskinde; önce Java/Gradle uyumluluk testi.
- iOS ve mağaza yayın adımları uygun donanım/hesaplar sağlandığında değerlendirilir.

## Adım 38 — Uçtan uca kalite kapıları

- İki ayrı kullanıcı + görevli + yönetici ile web ve Android senaryoları.
- Yetkisiz erişim, eşzamanlı kota/durum değişimi, migration/geri yükleme, görsel gizliliği, performans ve erişilebilirlik testleri.
- CI engelleri giderilip gerçek GitHub Actions doğrulamaları çalıştırılmadan üretim hazır ilan edilmez.

## Adım 39 — Yayınlama (en son)

- Öncelikle iki test kullanıcısı için birkaç günlük **özel kapalı beta**, bilgisayar kapalıyken erişilebilir bulut barındırma.
- HTTPS, sır yönetimi, kalıcı görsel depolama, yedekleme, izleme ve veri silme süreçleri.
- Test için özel erişim/kayıt kısıtı; kişisel veri yerine sentetik test verisi.
- Sonrasında uygun görülürse Android mağaza sürümü; bu aşamada henüz sunucu satın alınmaz veya deploy yapılmaz.

## Çalışma yöntemi

1. `main` sürümü korunur; görevler ayrı feature branch ve PR üzerinden ilerler.
2. Her görev için tehdit/sınır analizi, birim + HTTP + gerekiyorsa SQLite/PostgreSQL testleri yazılır.
3. Canlı veritabanına migration/SQL sadece ayrıca açık onayla uygulanabilir.
4. Belgede test edilmemiş işler "tamamlandı" olarak işaretlenmez.
