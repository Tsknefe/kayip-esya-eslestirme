# Adım 33.12: Kategori uyumluluğu ve önerisi (prototip v1)

## Amaç ve kapsam
Önceki eşleştirmede `Elektronik` ve `Kulaklık` gibi farklı ayrıntı seviyeleri birbiriyle eşleşmiyordu. Bu sürüm, mevcut veritabanı kayıtlarını değiştirmeden, yalnızca iki ilan arasında açıkça görülebilen eşya türü işaretleri olduğunda eşleştirme yapılmasını sağlar.

Bu kurallar **makine öğrenimi değil**, sınırlı sözcük listesine dayalı belirlenimci yardımcı denetimlerdir. Metin, fotoğraftaki nesnenin gerçekliğini veya eşyanın sahipliğini doğrulamaz.

## Eşleştirme kuralları
- `Elektronik`, `Elektronik Eşya`, `Elektronik Cihaz(lar)` geniş kategori olarak değerlendirilir. `Kulaklık`, `Telefon`, `Bilgisayar`, `Tablet` bilinen alt türlerdir.
- `Kişisel Eşya(lar)` geniş kategori olup `Cüzdan`, `Anahtar`, `Çanta` için benzer kurallar vardır.
- İki ilanın özgül kategorisi aynıysa uyumludur. Farklıysa veya kategori grupları farklıysa uyumsuzdur.
- Bir ilan geniş kategorideyse, **o ilanın kendi başlığında** alt türün tek ve açık bir sözcük olarak bulunması gerekir. İkinci kullanıcının beyanından veya fotoğrafından o ilan adına tür çıkarılmaz.
- İki ilan da geniş kategorideyse ikisinin başlığında **aynı özgül tür** açıkça bulunmalıdır. Belirsiz veya çelişkili başlıklar eşleşme kanıtı değildir.
- Kılıf, kutu, stand gibi aksesuar sözcükleri görüldüğünde başlıktan alt tür zorla çıkarılmaz.
- Üretici markasından, renkten, konumdan veya yapay zekâdan alt tür tahmini yapılmaz.
- Bilinmeyen eski kategori etiketleri yalnızca **tam normalize metin eşitliği** ile karşılaştırılır.
- Eşleştirme sınırlı sayıda görünür, aktif, karşı türden, **başka kullanıcıya ait** ilan üzerinde yapılır. Eşik, görünürlük, sahiplik ve görsel dosya erişimi kuralları korunur.
- Mevcut `MatchingService`, `hybrid-matches`, `matches` ve yalnızca ilan sahibinin çağırabildiği `hybrid-match-explanation` aynı kategori denetimini kullanır.
- Redis metin eşleştirme anahtarı v2 olarak ayrıldı; önceki 20 saniyelik önbellek sonuçları yeni kurallara karışmaz.

## Kategori önerisi
- Yeni `POST /api/v1/reports/category-suggestion` uç noktası JWT gerektirir, ayrı dakikalık kotayla sınırlıdır, 3–120 karakterlik başlık dışında ham veri istemez.
- Kişisel veri kalıbı saptanırsa talep reddedilir; bulunan kişisel veri yanıtta tekrarlanmaz.
- Sonuç `suggestion`, `ambiguous` veya `unknown` ile sınırlıdır; fotoğrafa bakılmaz ve veritabanına yazılmaz.
- Portalda kullanıcı **Başlıktan kategori öner** işlemini kendisi başlatır. Öneri açıkça **Öneriyi kategoriye uygula** denmeden forma yazılmaz. Mevcut kategori farklıysa ayrıca onay istenir.
- İlanı kaydetme için önceki gizlilik kontrolü ve açık yayın onayı hâlâ gereklidir.

## Testler
- .NET: sözlük eşleme, Türkçe büyük-küçük harf, geniş/alt kategori köprüsü, farklı türün reddi, aksesuar ve çelişkili/çoklu başlıklar, kullanıcı onayı ve veri değiştirmeme.
- İzole SQLite E2E: JWT zorunluluğu, başlıktan öneri, belirsizlik, kişisel veri engeli, iki ayrı kullanıcıyla `Kulaklık`/ `Elektronik` eşleştirmesi, telefon adayını reddetme, metin/hibrit/özet uyumu ve orijinal kategori kayıtlarının korunması.
- Node: bilinen kategori beyaz listesi, sunucu serbest metninin arayüze geçirilmemesi, ayrı uygulama butonu, değişen başlık için eski önerinin reddi ve ilan oluşturma gizlilik kontrolünün korunması.

## Sınırlar
- Sözlük kapsamı sınırlıdır; bilinmeyen cihaz ve eşya adlarında yanlış negatifler olabilir.
- Şarj kutusu, belirsiz bir aksesuar ve çoklu eşya gibi durumlarda kullanıcı elle kategori belirlemelidir.
- Bu bir eğitim/demonstrasyon modülüdür; sahiplik doğrulaması, yüksek hassasiyetli nesne tanıma veya otomatik veri düzeltme değildir.
- Veritabanı migration'ı veya gerçek kayıtlar üzerinde otomatik güncelleme yoktur.

## Phase 5.36 — Güncel davranış

Bu bölüm, yukarıdaki prototip kurallarının yerini alır. Yeni ilan formunda kategori
elle yazılabilir veya **Kategoriyi bilmiyorum** seçeneğiyle mevcut kategori alanına
`Belirtilmemiş` yazılır. Başlıktan öneri isteğe bağlıdır ve açıkça uygulanır.

Birleşik ifadeler ve yaygın Türkçe ekler değerlendirilir. Telefon kılıfı, fare altlığı,
laptop çantası veya şarj kablosu kendi türündeki başka bir aksesuarla eşleşebilir.
Ürün kategorisi üst tür olarak girilmiş olsa bile başlıktaki aksesuar cihazla
eşleşmez. Türü bilinmeyen ilanlar için ayırt edici ortak metin kanıtı gerekir.
Açıklamanın katkısı mevcut puan bütçesinden en fazla 0,05'tir. Alt eşik 0,45
olarak kalır. Sahiplik için bağımsız, manuel doğrulama gerekir.

| Uç nokta | Hesaplama öncesi aday taraması | İstekle seçilebilen sonuç sayısı |
| --- | --- | --- |
| `GET /api/v1/reports/{id}/matches` | En yeni 500 aday | 1–50, varsayılan 10 |
| `GET /api/v1/reports/{id}/hybrid-matches` | En yeni 200 aday | 1–20, varsayılan 10 |
| `GET /api/v1/reports/{id}/hybrid-match-explanation` | Aynı 200 aday, artı tarama sınırını saptamak için puanlanmayan 201. kayıt | Toplu açıklama |

Aday havuzu aktif, görünür, karşı ilan türündeki ve başka kullanıcılara ait
kayıtlarla sınırlıdır. Önce kayıt tarihi azalan sırada, sonra ilan kimliğiyle
sıralanır ve tarama sınırı uygulanır. Uygunluk ve puanlama bu örneklem içindedir.
Daha eski bir aday, yüksek puan alabilecek olsa bile taramanın dışında kalabilir.
Uç noktalar bu tarama için sayfalama sunmaz. Hibrit açıklamadaki `partialScan`
yalnızca hibrit taramanın eksik olduğunu belirtir.

Metin sonuçları `matches:v3:phase5.37` anahtar alanında 20 saniye saklanabilir. Önbellekteki
adaylar gösterilmeden yeniden denetlenir. Yeni adayların metin listesine girmesi
önbellek süresini bekleyebilir. Hibrit liste ve açıklama önbelleğe alınmaz.
