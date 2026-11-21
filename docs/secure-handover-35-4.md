# Adım 35.4 — Güvenli QR / Tek Kullanımlık Teslim Koduyla Eşya Teslimi

**Durum (Adım 35.4.2):** Kod üreteci 9/9 ve önceki tam .NET koşusu 278/278 geçti. ClaimHandoverTokens modeli ve doğrudan teslim için kod zorunlu API akışı eklendi. Yeni migration, yeni HTTP test koşusu, PostgreSQL doğrulaması ve arayüz henüz tamamlanmadı.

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
- Bu dalda doğrudan teslim rotası artık geçerli kod ve fiziksel teslim onayı gerektirir. Eski web arayüzü ve diğer teslim istemcileri güncellenmeden dal birleştirilmemelidir.
- Gerçek PostgreSQL veritabanına migration uygulanması veya internet dağıtımı **yapılmaz**.

## Adım 35.4.2 — İlk backend kapsamı (doğrudan bulan kişiyle teslim)

- `POST /api/v1/claims/{id}/handover-code`: yalnızca onaylı talebin sahibi; ham kod ilk yanıtta, Cache-Control: no-store; SHA-256 özeti kayıt edilir.
- `POST /api/v1/claims/{id}/deliver`: mevcut bulan kişi / onaylayan kişi yetkisi, `code` ve `physicalHandoverConfirmed: true` zorunlu. Kod atlama yok.
- Claim satırı transaction içerisinde kilitlenir; iki aktif ve görünür ilan koşullu güncellenir. Token tüketimi, teslim zamanı, teslim eden kimliği ve bildirim aynı transaction içinde kaydedilir. Yeniden kod üretimi eski özeti değiştirir; DB tabanlı 5 saniye bekleme ve ayrı API istek limitleri uygulanır.
- Kurumsal görevliye yetki verilmesi bu aşamada yoktur: eşyanın teslim noktasında kayıtlı fiziksel gözetimi/teslim sorumluluğu ayrıca modellenmeli; yalnızca görevli olmak yeterli değildir.
- Yeni testler eski kodun reddi, yetkisiz kullanıcı, fiziksel onay, tekrar kullanım ve normal teslim akışını kapsar. Eşzamanlı tüketim, PostgreSQL işlevsel HTTP, migration ve tarayıcı kontrolleri sonraki güvenlik kapılarıdır. Mevcut test betiklerinde eski teslim sözleşmesini kullanan tüm çağrılar ayrıca denetlenmeli.
- Gerçek PostgreSQL'e migration uygulanmaz. Kodlar ve özeti loglanmaz; yayın öncesinde tüm proxy/telemetri log politikaları da doğrulanmalıdır.
