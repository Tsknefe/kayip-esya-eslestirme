# Adım 35.4 — Güvenli QR / Tek Kullanımlık Teslim Koduyla Eşya Teslimi

**Durum (19 Kasım 2026):** Yalnızca kriptografik kod üreteci ve birim testleri hazırlandı. Bu aşamada teslim endpoint'i, veri tabanı tablosu, QR çizimi veya durum değişikliği henüz uygulanmadı.

## Neden yeni akış?

Mevcut `POST /api/v1/claims/{id}/deliver` rotası, onaylı sahiplik başvurusunda **bulunan eşyanın sahibinin** teslimi doğrudan işaretlemesine izin veriyor. Yeni tek kullanımlık kod eklenirken bu mevcut rota üzerinden kod kontrolünün atlanmaması sağlanmalıdır. Var olan onay/sahiplik doğrulaması kodla değiştirilmemelidir.

## Önerilen akış

1. Bulunan eşya sahibi başvurudaki ayırt edici bilgileri **bağımsız olarak** doğrular; mevcut `Approved` durumu gereklidir.
2. Başvuru sahibi, yetkili ve doğrulanmış oturumunda 32 bayt CSPRNG ile üretilen, 43 karakter URL-güvenli tek kullanımlık kodu talep eder. Sadece SHA-256 özeti saklanır. Açık kod bir kez gösterilir; kullanıcı onu QR veya metin olarak sunabilir.
3. Kod 10 dakikayla sınırlı olmalı; yeniden oluşturma önceki kodu geçersiz kılmalıdır. Deneme sayısı ve oluşturma hızı sınırlandırılmalı; kodlar loglara, URL query'sine veya tarayıcı depolamasına yazılmamalıdır.
4. Bulunan eşyanın sahibi veya ilgili noktada **güncel aktif yetkisi** doğrulanan görevli, kodu girer/okutur. Kod sahipliği tek başına kanıtlamaz; fiziksel ve bağımsız doğrulama zorunludur.
5. **Tek veritabanı transaction'ında** token tüketimi, başvuru `Delivered` durumu, ilanların `Resolved` durumuna geçmesi, teslim tarihi ve denetim izi yazılır. Eşzamanlı iki doğrulamadan yalnızca biri başarılı olabilir.
6. Teslim öncesi tarih/saat, görevli rolü ve konum ataması sunucudan yeniden okunur; stale JWT rolü veya eski atama kullanılmaz.
7. Hem SQLite hem PostgreSQL migration, E2E kötüye kullanım testleri, yarış testleri ve mevcut verilerin korunduğu geçici PostgreSQL provası tamamlanmadan `main` ile birleştirilmez.

## Sınırlar

- QR **sahiplik kanıtı değildir**; kimlik veya eşyanın özgün ayrıntılarının bağımsız doğrulaması gerekir.
- QR içerisine kişisel bilgi, JWT, e-posta, adres veya ilan açıklaması konulmaz.
- Bu commit `HandoverTokenCodec` saf yardımcı bileşeni ve deterministik testlerini içerir; teslimi henüz değiştirmez.
- Gerçek PostgreSQL veritabanına migration uygulanması veya internet dağıtımı **yapılmaz**.
