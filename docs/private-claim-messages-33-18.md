# Adım 33.18 — Başvuruya bağlı özel mesajlaşma (prototip)

Bu sürüm, kullanıcıların birbirlerine serbest mesaj gönderebildiği genel bir sohbet ağı değildir. **Yalnızca mevcut bir sahiplik talebinin kayıp ilan sahibi ile bulunan ilan sahibi** arasında, kısa ve yalnızca metinsel bir yazışma alanıdır.

## Kategori uyumluluğu düzeltmesi

Adım 33.12'de `Elektronik` üst kategorisi ile `Kulaklık` alt kategorisi başlıktaki açık eşya türüne dayanarak karşılaştırılabilir hâle gelmişti. Ancak `OwnershipClaimRules.CanCreate` aynı kategoriyi birebir isteyen eski denetimi kullanıyordu. Bu, eşleşme listesinde gösterilen uygun adayların talep oluşturulurken reddedilmesine yol açabiliyordu.

Adım 33.18 `CategoryCompatibility.AreCompatible` denetimini sahiplik talebinde de kullanır. Yine de iki ayrı kullanıcı, aktif/görünür ilanlar, kayıp/bulunan türleri ve asgari metinsel benzerlik puanı zorunludur. Kategori uyumluluğu sahiplik onayı vermez.

## API ve görünürlük

- `GET /api/v1/claims/{id}/messages/`: JWT zorunludur; yalnızca talep sahibi ya da bulunan ilanın sahibi okuyabilir. Başka kullanıcı 404 alır; talebin varlığı bile doğrulanmaz.
- `POST /api/v1/claims/{id}/messages/`: aynı iki katılımcı, yalnızca `Pending` ya da `Approved` talepte, her iki ilan aktif ve görünürken yazabilir.
- `Rejected`, `Cancelled`, `Delivered` durumlarında yeni yazışma yapılamaz (409). Önceki mesajlar sadece iki katılımcı tarafından okunabilir; ilan gizlendiğinde sohbet geçmişi de 404 döner.
- Gövde 2–500 karakterlik tek satır metindir. Gönderenin bir kontrol kutusuyla gizliliği gözden geçirdiğini onaylaması ve sunucunun `SensitiveContentGuard` denetiminden geçmesi gerekir. E-posta, cep telefonu, IBAN ve bazı TCKN kalıpları engellenir; reddedilen içerik hata mesajında tekrarlanmaz. Bu kalıp denetimi **tüm kişisel verileri tespit edemez**; gerçek kişi, adres, açık konum gibi bilgiler elle gözden geçirilmelidir.
- IP/kimlik başına ayrı yazma kotası: dakikada 12 istek. Bir sahiplik talebinde en fazla 100 mesaj saklanır. Mesaj ekleme işleminde sahiplik talebi satırı veritabanı işlemi içinde kilitlenir; yetki ve mesaj sayısı kilit sonrasında yeniden kontrol edilir. SQLite ve PostgreSQL izole testlerinde 99 mesaj varken iki paralel istekten biri HTTP 201, diğeri HTTP 409 almış ve toplam 100 mesaj olarak kalmıştır. Bu sonuçlar tüm üretim yükleri için kesin garanti sayılmaz.
- Yanıtta `senderRole` yalnızca `requester` veya `finder`; karşı tarafın e-postası, kullanıcı kimliği, telefon, parola özeti, fotoğraf dosyası ve iç denetim verisi yoktur.
- Ön yüz `textContent` ile güvenli metin düğümleri oluşturur. JWT yalnızca bellek içindedir, `localStorage` / çerezde saklanmaz; tarayıcıdan her mesajda yeniden kullanılabilir.

## Veritabanı

`ClaimMessages` tablosu eklenir: `Id`, `OwnershipClaimId`, `SenderId`, `Body`, `CreatedAtUtc`. Talep ile ilişki cascade, gönderen ile restrict; `OwnershipClaimId, CreatedAtUtc` indekslidir.

- SQLite migration: `20261117150000_AddClaimMessages`
- PostgreSQL migration: `20261117150000_PostgresClaimMessages`

SQLite Development `dotnet run` sırasında migration uygulanabilir. **Mevcut JBL demo veritabanına uygulamadan önce yedek gerekir.** İzole API E2E kendi geçici SQLite dosyasını oluşturur; gerçek Postgres veritabanına kesinlikle dokunmaz. PostgreSQL için migration yalnızca bilinçli, önceden SQL/backup doğrulanarak uygulanmalıdır; üretimde uygulama açılışında otomatik migration yoktur.

Mesajlar veritabanında kalıcıdır. Bu hâliyle erişim haklarını sınırlayan eğitim prototipidir; ticari kullanıma geçmeden önce yasal bilgilendirme, saklama/imha süreleri, silme ve moderasyon akışları ayrıca tasarlanmalıdır.

## Çalışma sınırları

- Sohbet **polling/WebSocket/SignalR ile gerçek zamanlı değildir**. Kullanıcı `Yenile` butonuna basarak son mesajları getirir.
- Mesajlaşma sahipliği kanıtlamaz, talebi onaylamaz ve fiziksel teslim gerçekleştirmez.
- Mesajlara görüntü, dosya, ses, bağlantı önizlemesi veya harici kişi iletişim bilgisi eklenemez.
- Her iki tarafın kimliğini birbirine açmayan bu çözüm, kişisel bilgi sızıntısını bütünüyle ortadan kaldırdığını iddia etmez. İnsan denetimi gerekir.

## Adım 33.18.2 yerel doğrulama sonuçları

- .NET birim testleri: 209/209 başarılı.
- JavaScript testleri: 66/66 başarılı.
- SQLite HTTP/veritabanı kontrolleri: 205/205 başarılı.
- PostgreSQL izole HTTP ve kota kontrolleri: 34/34 başarılı.
- PostgreSQL migration zinciri: 5 migration doğrulandı.
- İki kullanıcıyla gerçek tarayıcıda karşılıklı mesajlaşma doğrulandı.
- E-posta içeren mesajın reddedilmesi kontrol edildi.
- İptal edilen sahiplik talebinde mesaj geçmişinin okunması ve yeni mesaj gönderiminin kapatılması iki kullanıcı açısından doğrulandı.
- Mevcut geliştirme/üretim veritabanlarına migration uygulanmadı.
- GitHub Actions doğrulaması henüz tamamlanmadı.
## Test planı

- .NET: kategoriler farklı olsa da desteklenen türde sahiplik talebi; telefonun kulaklık talebi olarak engellenmesi; iki katılımcı dışındaki hesapların engellenmesi; talebin her durumunda yetki ve gizli/çözüldü rapor koşulları.
- SQLite E2E: JWT zorunluluğu, üçüncü kişi 404, iki yönlü mesaj, açık gizlilik onayı, e-posta/telefon engeli, metin boyutu, onaylandıktan sonra yazma, teslim/iptal/ret sonrası kapanma; kimlik bilgilerinin cevapta bulunmaması.
- JavaScript: karşı tarafın kişisel bilgilerini kullanmadan `Ben/Karşı taraf` rolü, XSS'e karşı metin düğümü, açma/yenileme ve onay kutusu.

**Yerel test tamamlanmadan ve GitHub CI yeşil olmadan `main`e birleştirmeyin.**


## Phase 5.3 — Mesaj yazımında idempotency (taslak, test bekliyor)

`POST /api/v1/claims/{id}/messages/` artık `{ "body": "...", "privacyReviewed": true, "messageId": "<UUID>" }` alanlarını bekler. `messageId` her yeni mantıksal gönderim için tarayıcıda `crypto.randomUUID()` ile oluşturulur. Yanıt kaybolursa **aynı içeriğin tekrarı aynı kimlikle** gönderilir; farklı içerikte yeni kimlik gerekir. Geçersiz/boş kimlik `400` ile reddedilir. Eski istemcilerin gönderimleri yeni alan olmadan reddedilir; entegrasyonlar güncellenmelidir.

Sunucu, var olan `ClaimMessages.Id` birincil anahtarını kullanır; **yeni sütun ve migration yoktur**. Mevcut talep satırı kilidi altında yetki tekrar denetlenir, aynı `messageId + claimId + senderId + body` için önceki kayıt `200 OK` ile olduğu gibi döndürülür. İlk başarılı gönderim `201 Created` döner. Aynı kimliğin başka bir kullanıcı, talep veya içerikle kullanılması `409 Conflict` üretir. Tekrarın dönmesi ikinci mesaj veya bildirim üretmez; mesaj ve bildirim aynı transaction'da saklanır. Talep artık kapalıysa yetkili tarafın önceki isteğinin aynısı yine cevaplanabilir; yeni mesaj gönderilemez.

Portal aynı oturumdaki **yanıtı belirsiz** gönderimin UUID'sini bellekte saklar ve aynı metin tekrar denenirse kullanır. Başarılı yanıt sonrası siler; çıkış yapınca tüm bekleyen UUID'ler temizlenir. Kimlikler/JWT tarayıcı depolamasına yazılmaz.

**Sınır:** Farklı sekmeler tamamen yeni kimliklerle *ayrı işlemler* başlatırsa aynı metin yine iki mesaj olabilir. Dolayısıyla bu çözüm keyfi metin benzerliğini değil, **aynı işlem kimliğinin tekrarını** tekilleştirir. Sunucu katmanı yeniden başlatılsa dahi PK veritabanında korunur. Aynı kimlikle eşzamanlı PostgreSQL, SQLite ve gerçek HTTP koşulları doğrulanmadan pilot için kapatıldı denilmemelidir. İletiler ile teslim noktası mesajlaşması (`pickup-conversations`) ayrı endpointlerdir; bu aşamada yalnızca **sahiplik talebine bağlı özel mesajlar** kapsam içindedir.

Test: `tests/e2e/Run-ApiE2E.ps1` izole SQLite'ta ilk `201`, eşit tekrar `200`, içerik değiştirilmiş tekrar `409`, başka gönderenin aynı kimliği `409`, eksik kimlik `400`, mesaj ve bildirim sayılarının değişmemesi senaryolarını kontrol eder. Gerçek eşzamanlı PostgreSQL testleri ayrıca gereklidir.
