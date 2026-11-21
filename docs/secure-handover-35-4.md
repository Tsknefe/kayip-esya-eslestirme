# Adım 35.4 — Güvenli QR / Tek Kullanımlık Teslim Koduyla Eşya Teslimi

**Durum (Adım 35.4.6, 21 Kasım 2026):** Backend 9/9 kod testinden, 278/278 .NET testinden, 260/260 geçici SQLite HTTP/DB kontrolünden, 58/58 izole PostgreSQL 4→11 migration kontrolünden ve 45/45 geçici PostgreSQL API güvenlik kontrolünden geçti. Eşzamanlı iki teslim denemesi HTTP 200 ve 409 döndürdü. **Web QR/kod arayüzü hazırlanmıştır ancak yerel tarayıcı/JS testleri henüz çalıştırılmamıştır.** Gerçek veritabanına migration uygulanmamış, altı EF migration/snapshot dosyası yerel çalışma ağacındadır. `main` değiştirilmemiştir.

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
- Doğrudan teslim rotası artık geçerli kod ve fiziksel teslim onayı gerektirir. Kullanıcı portalındaki eski tek tıkla teslim düğmesi yerine iki taraflı kod oluşturma/doğrulama formu eklendi; yayın öncesinde canlı tarayıcı testi zorunludur.
- Gerçek PostgreSQL veritabanına migration uygulanması veya internet dağıtımı **yapılmaz**.

## Adım 35.4.2 — İlk backend kapsamı (doğrudan bulan kişiyle teslim)

- `POST /api/v1/claims/{id}/handover-code`: yalnızca onaylı talebin sahibi; ham kod ilk yanıtta, Cache-Control: no-store; SHA-256 özeti kayıt edilir.
- `POST /api/v1/claims/{id}/deliver`: mevcut bulan kişi / onaylayan kişi yetkisi, `code` ve `physicalHandoverConfirmed: true` zorunlu. Kod atlama yok.
- Claim satırı transaction içerisinde kilitlenir; iki aktif ve görünür ilan koşullu güncellenir. Token tüketimi, teslim zamanı, teslim eden kimliği ve bildirim aynı transaction içinde kaydedilir. Yeniden kod üretimi eski özeti değiştirir; DB tabanlı 5 saniye bekleme ve ayrı API istek limitleri uygulanır.
- Kurumsal görevliye yetki verilmesi bu aşamada yoktur: eşyanın teslim noktasında kayıtlı fiziksel gözetimi/teslim sorumluluğu ayrıca modellenmeli; yalnızca görevli olmak yeterli değildir.
- SQLite HTTP testlerinde eski/yanlış/süresi dolmuş kod, yetkisiz kullanıcı, fiziksel onay ve eşzamanlı tüketim; PostgreSQL API testinde iki eşzamanlı istekten birinin başarılı ve diğerinin 409 döndürdüğü doğrulandı. Sonraki kapılar QR portalının JavaScript/tarayıcı testleri, ayrı güvenlik incelemesi ve migration dosyalarının GitHub'a kontrollü aktarılmasıdır.
- Gerçek PostgreSQL'e migration uygulanmaz. Kodlar ve özeti loglanmaz; yayın öncesinde tüm proxy/telemetri log politikaları da doğrulanmalıdır.

## Adım 35.4.6 — Portalda QR kod ve teslim doğrulama ekranı (hazır, henüz test edilmedi)

- **Başvuru sahibi (gönderdiği onaylı talep):** 'Teslim kodu / QR oluştur' düğmesi. Kod yalnızca açıkça tıklandığında API'den üretilir. 43 karakterlik rastgele kod, QR ve son geçerlilik zamanı görüntülenir; başka kod oluşturma eski kodu geçersiz kılar.
- **Bulan kişi (kendisine gelen onaylı talep):** 'QR / kod ile teslimi doğrula' düğmesi. Sahiplik ve fiziksel teslim için zorunlu onay işaretlenmeden kodla teslim kaydı gönderilemez. API yeni `{code, physicalHandoverConfirmed:true}` sözleşmesini kullanır; eski boş gövdeli çağrı kaldırılmıştır.
- **QR kod:** MIT lisanslı Kazuhiko Arase `qrcode-generator` kaynak dosyası (`apps/admin-panel/user-portal/vendor/qrcode-generator.js`, upstream Git blob `df13f829bf41f36b82f0ed85751ed3b4c39cfeb8`) ve lisansı repoya yerel olarak eklendi. QR, herhangi bir haricî QR API'sine gönderilmeden tarayıcıda **SVG DOM** ile çizilir; sadece tek kullanımlık opak kodu içerir (URL/JWT/PII yok).
- **Gizlilik:** Kodlar HTML enjeksiyonu, URL query, LocalStorage/SessionStorage, log, servis çalışanı veya bildirim içeriğine konulmaz; sekme/ekran değişiminde görsel DOM kaldırılır, oturum kapatılırken içerik silinir. QR kodunu bilerek görüntüleyen kullanıcı görseli paylaşabileceğinden fiziksel ve bağımsız sahiplik kontrolü yine gereklidir.
- **Sınır:** Kamera kullanarak doğrudan QR tarama henüz eklenmemiştir. QR görüntüsü ile aynı opak kodun karşı tarafta metin olarak girilmesi desteklenir. Kamera tarayıcısı ayrı izin, HTTPS ve yaşam döngüsü temizliği testlerinden sonra eklenebilir.
- **Doğrulama planı:** Node.js sözdizimi, tüm portal JS testleri (yeni 8 test), tarayıcıda iki ayrı hesapla gerçek API akışı ve geçici veritabanı koşusu. Bu sınamalar tamamlanmadan `main` ile birleştirme yapılmamalıdır.
