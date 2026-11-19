# Adım 34.8.7 — Teslim noktası güvenli mesajlaşma arayüzü

- Sunucu tarafından yetkilendirilen `/api/v1/pickup-conversations` API'sinin arayüzü.
- Portalın mevcut JWT oturumu kullanılır; token localStorage, sessionStorage, cookie veya URL'ye yazılmaz.
- Görüşmelerim: onaylı noktayla görüşme başlatma, gönderilen/alınan metinleri okuma, manuel yenileme, kapatma.
- Görevli gelen kutusu: yalnızca API'nin güncel Staff rolü ve aktif ataması olan kullanıcıya liste sunması beklenir; yetkisiz kullanıcıda erişim reddedilir.
- Sunucudan gelen hiçbir mesaj HTML olarak enjekte edilmez; `textContent` kullanılır. İstemci tarafı 2–500 karakter kontrolü, sunucu denetiminin yerine geçmez.
- Başka görevlilerin kimliği, mesaj gönderenlerin e-posta/ID bilgileri ve özel alanlar istemciye aktarılmaz.
- Kapalı görüşmede geçmiş okunabilir, yeni mesaj gönderilemez; kullanıcı kapatır, görevli kapatamaz.
- Arayüz gerçek zamanlı değildir. Yeni mesajları görmek için **Yenile** kullanılır. Uçtan uca şifreleme bulunmaz.
- Sunucu en fazla 100 mesajı saklayan API sözleşmesini korur; kota backend'in transaction mekanizması tarafından yönetilir.
- SQLite / PostgreSQL migration'ları bu adımda üretilmez/uygulanmaz. Mevcut 34.8.4 API ve 34.8.6 PG testleri korunur.
- Üretim öncesi veri saklama, silme ve hukuki bilgilendirme süreçleri ayrıca belirlenmelidir.
