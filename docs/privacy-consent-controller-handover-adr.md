# ADR — Bağımsız geliştirme ve kuruma devredilebilir KVKK mimarisi

Karar tarihi: 6 Aralık 2026. Kullanıcı tarafından onaylanan mimari yön. Durum: kabul edilmiş tasarım kararı; teknik uygulama ve hukuki onay henüz tamamlanmamıştır.

## Bağlam

Proje bugün Selçuk Üniversitesinden bağımsız olarak geliştirilmektedir. Üniversitenin resmi işletim, veri sorumluluğu, yetkilendirme veya devralma kararı mevcut kabul edilmez. Üniversite adı kampüs bağlamını ifade eder; kurumsal bağlılık veya onay iddiası değildir. Phase 5.45 sunum sürümü korunur.

## Karar

- Tek kurulumda tek etkin veri sorumlusu profiliyle başlanır; çok kiracılı sistem gereksiz yere eklenmez. Profil kimliği, hukuki ad/unvanı, iletişim ve ilgili kişi başvuru kanalı, geçerlilik zamanı ve sürümü yapılandırılabilir. Gerçek veri sorumlusu fiili hukuki role göre belirlenir; ayar tek başına hukuki statü oluşturmaz.
- Varsayılan çalışma modu sentetik demo; gerçek kayıt ve gerçek rıza kapalı. Mevcut Development taslak kapıları korunur. Gerçek mod ayrı sunucu tarafı açılış ve dağıtım kapılarına bağlı olur; yalnızca ortam değişkeni, arayüz kutusu veya yöneticinin sıradan bir tercihi yeterli değildir.
- Kurum tarafından onaylanmış aydınlatma, üyelik ve gerekli amaç bazlı rıza metinleri ayrı, değiştirilemez sürümler halinde arşivlenir. Her sürüm veri sorumlusu kimliği/profil sürümü, belge kimliği, tam metin, SHA-256 ve geçerlilik bilgileriyle ilişkilendirilir. Hukuki onay kanıtı yetkili kurumca bağımsız doğrulanır; hash yalnızca bütünlük kanıtıdır.
- Gerçek rıza olayları sentetik olaylardan ayrılır; geçmiş test kayıtları gerçek rızaya yükseltilmez. Mevcut PrivacyConsentEvents modeli bu ayrım ve veri sorumlusu bağını henüz sağlamaz; sonraki migration ve API tasarımında ele alınır. Her amaç için geçerli hukuki sebep kurumca belirlenir, gerekli olmayan rıza toplanmaz. Reddetme temel hizmeti engellemez. Rıza geri çekme ilgili rızaya dayanan işlem yollarını sunucuda durdurur; mevcut paylaşım, arama, önbellek ve devam eden iş etkileri de test edilir.
- Gerçek kayıt/işleme açılmadan önce doğrulanmış veri sorumlusu, onaylı belge paketi, amaç/hukuki sebep envanteri, alıcılar ve aktarım değerlendirmesi, saklama/imha, hak başvuruları, güvenlik, ihlal müdahalesi, gereken kurumsal ve idari onaylar ile uygulama testleri tamamlanır. Eksik durumda kapalı kalır. Rıza verme kapatıldığında daha önce gerçek rıza vermiş kişilerin geri çekme ve hak başvuru kanalları açık kalmalıdır.
- Devirde varsayılan yöntem kaynak kodu, dağıtım belgeleri ve sentetik örneklerle temiz kurulum; gerçek kişisel veri otomatik taşınmaz. Veri aktarımı gerekiyorsa ayrı hukuki değerlendirme, yetkilendirme, envanter, güvenli aktarım ve eski kopyaların saklama/imha planı gerekir. Yeni veri sorumlusu eski rızaları otomatik geçerli saymaz; yeni aydınlatma ve gereken yeni rızalar değerlendirilir. Kuruma özgü sırlar ve anahtarlar yeniden üretilir; eski erişimler kaldırılır.
- Üniversite kendi ortamında kendi onay ve sorumluluğuyla gerçek modu etkinleştirir. Bağımsız gerçek işletim istenirse aynı koşullar fiili bağımsız veri sorumlusu için geçerlidir.

## Uygulama sırası

1. Phase 6.04 tarayıcı doğrulaması, mevcut sentetik arayüz.
2. Phase 6.05 amaç bazlı işleme kapıları ve geri çekme, izole testler.
3. Phase 6.06–6.10 hak başvurusu, imha, aktarım ve ihlal yönetimi.
4. Phase 6.11 veri sorumlusu profili, değişmez belge paketi, sentetik/gerçek kanıt ayrımı, üretim açılış kapıları, kurumsal devir kılavuzu. Tasarım önceden dikkate alınır; gerçek mod bundan önce açılmaz.
5. Phase 6.12 güvenlik, erişilebilirlik, izolasyon, devir ve üretim kapısı regresyonları; ayrı hukuki ve kurumsal değerlendirme.

## Kabul kriterleri

- Eksik, taslak, bozulmuş, süresi uygun olmayan veya farklı veri sorumlusuna ait belge paketi gerçek kayıt açamaz.
- Sentetik kayıt gerçek izin olarak kullanılamaz; eski belge ve profil kanıtı korunur.
- Üretim kapısı ve geri çekme/başvuru erişimi gerçek HTTP ve iki veritabanında sınanır.
- Üniversite kimliği kodda varsayılan veri sorumlusu değildir; temiz kurulumda gerçek mod kapalıdır.
- main, sunum kısayolu ve mevcut demo veritabanı değişmez; canlı dağıtım veya gerçek veritabanı migration ayrı onay gerektirir.

## Resmi dayanak

- KVKK Aydınlatma Yükümlülüğü Tebliği: https://www.kvkk.gov.tr/Icerik/4132/aydinlatma-yukumlulugunun-yerine-getirilmesinde-uyulacak-usul-ve-esaslar-hakkinda-teblig
- Veri sorumlusu/veri işleyen tespiti, 2020/71: https://www.kvkk.gov.tr/Icerik/6874/2020-71
- Açık rıza: https://www.kvkk.gov.tr/Icerik/2037/Acik-Riza-Alirken-Dikkat-Edilecek-Hususlar

Bu belge teknik tasarım kararıdır; nihai KVKK metni veya uyum sertifikası değildir.
