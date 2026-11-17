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
- IP/kimlik başına ayrı yazma kotası: dakikada 12 istek. Bir talep için en fazla 100 mesaj hedefi vardır; bu mevcut uygulamada eşzamanlı istekler için katı atomik sayaç garantisi değildir.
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

## Test planı

- .NET: kategoriler farklı olsa da desteklenen türde sahiplik talebi; telefonun kulaklık talebi olarak engellenmesi; iki katılımcı dışındaki hesapların engellenmesi; talebin her durumunda yetki ve gizli/çözüldü rapor koşulları.
- SQLite E2E: JWT zorunluluğu, üçüncü kişi 404, iki yönlü mesaj, açık gizlilik onayı, e-posta/telefon engeli, metin boyutu, onaylandıktan sonra yazma, teslim/iptal/ret sonrası kapanma; kimlik bilgilerinin cevapta bulunmaması.
- JavaScript: karşı tarafın kişisel bilgilerini kullanmadan `Ben/Karşı taraf` rolü, XSS'e karşı metin düğümü, açma/yenileme ve onay kutusu.

**Yerel test tamamlanmadan ve GitHub CI yeşil olmadan `main`e birleştirmeyin.**
