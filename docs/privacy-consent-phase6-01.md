# Phase 6.01 — KVKK ve amaç bazlı izin yönetimi

Durum: teknik gereksinim ve ilk kaynak denetimi, 6 Aralık 2026. Hukuki onay değildir. Temel commit: 0c7f51bfa0c90208c2a832244a7f3398dfd9ec85. Phase 5.45 sunum sürümü değişmez. Gerçek veri ile kayıt veya canlı yayın etkinleştirilmez.

## Doğrulanan mevcut durum

- AuthEndpoints ve StudentRegistrationEndpoints: kayıt aydınlatma teyidi ve üyelik kabulü ayrı; sunucu metin sürümü ve SHA-256 doğrular. RegistrationLegalAcceptances ve StudentApplications zaman, sürüm ve özet saklar. Bunlar açık rıza kaydı değildir.
- Kayıt belgeleri review-draft-v2, isDraft=true; Development ve açık opt-in koşuluyla kayıt. Üretim koruması kaldırılmaz.
- gizlilik-taslagi.html: veri sorumlusu, amaç bazlı hukuki sebep, alıcı/aktarım, saklama ve başvuru kanalı belirlenmemiş. API üzerinden açık rıza kaydı yok.
- StudentApplicationRetention: yalnızca yapılandırılmış dry-run sayım; otomatik imha değildir.
- Mevcut özellik bazlı onay ve güvenlik kontrolleri korunacak. Bunların hukuki geçerliliği ayrıca değerlendirilecek.

## İşleme envanteri (hukuki sebep adayları, kesin karar değil)

| Faaliyet | Veriler | Teknik yaklaşım / inceleme |
|---|---|---|
| Hesap ve öğrenci onayı | Ad, e-posta, öğrenci numarası, parola özeti, karar | Gereklilik ve m.5 hukuki sebep kurumca belirlenir; aydınlatma ayrı, genel rıza dayatılmaz. |
| İlan, eşleşme, teslim, sohbet | Eşya bilgisi, olay zamanı, kullanıcı bağlantıları, mesajlar | Amaçla sınırlılık, erişim, saklama ve hukuki sebep analizi; temel hizmet isteğe bağlı rızaya bağlanmaz. |
| Yerel AI | Kullanıcının fotoğrafı ve analiz çıktısı | İsteğe bağlı, ayrı amaç; rıza hukuki sebep seçilirse sunucu kapısı, geri çekmede ileriye yönelik durdurma. Üçüncü kişi verisi ve hassas içerik ayrıca değerlendirilmeli. |
| Maskeli fotoğraf paylaşımı | Maskelenmiş kopya | Ayrı tercih ve ilan bazlı açık yayınlama, varsayılan kapalı; geri çekmede erişim kapatılır. |
| Yaklaşık konum | Kullanıcının seçtiği yuvarlanmış nokta | Ayrı amaç ve ilan bazlı tercih; geri çekmede görünür işaret ve yeni paylaşım engeli. |
| Harita ve ses | IP/harita bölgesi, tarayıcı ses işleme | Dış alıcı ve m.9 aktarım analizi; yasal mekanizma belirlenene kadar gerçek kullanıcıya etkinleştirilmez. Tarayıcı izni tek başına KVKK rızası değildir. |
| Log, önbellek, arama, yedek | Teknik kayıtlar ve kopyalar | Minimizasyon, erişim, saklama ve silme yayılımı; gerçek altyapı envanteri doğrulanır. |

## Sonraki küçük geliştirme dilimleri

1. Amaç kayıtları ve sürümlü taslak belgeler; olay bazlı grant/withdraw kayıtları, UTC sunucu zamanı, belge sürümü ve SHA-256, kullanıcı ve amaç kimliği. Varsayılan kapalı; geçmiş kullanıcılar için otomatik onay yok. Hukuki sebep açık rıza olmayan işlemler için gereksiz rıza toplanmaz.
2. Kimlik doğrulamalı kendi tercihlerini gör/değiştir API'si. Kullanıcı kimliği JWT'den; başka kullanıcıya erişim yok. Güncel belge doğrulaması, yarış/idempotency ve denetim, sır/kişisel veri loglama yok. Geri çekme en az verme kadar erişilebilir. SQLite ve PostgreSQL migration yalnız izole testte.
3. Gizlilik/İzinler ekranında her amaç için ayrı, önceden seçilmemiş tercih; ayrı aydınlatma ve üyelik teyitleri korunur. Reddetmek temel hizmete engel olmaz. Taslak ibaresi korunur; gerçek rıza alındığı iddia edilmez. Demo kayıtları yalnız sentetik kullanıcılar.
4. AI, fotoğraf yayınlama ve konum gibi işlemlerde amaç bazlı sunucu denetimi; geri çekmenin erişim ve devam eden işlem etkisi, yarış koşulları, mevcut ilanların korunması; dış servisler için ayrı inceleme. Tercih ekranı tek başına yeterli değildir.
5. Veri sahibi hak başvuruları (m.11/13), saklama-imha politikası ve uygulaması, log/arama/cache/yedek silme prosedürü, ihlal müdahalesi ve güvenlik denetimi. İmha süreleri kurum onayı olmadan varsayılmaz, gerçek veri silinmez.
6. Kurumsal/hukuki onay, doğrulanmış veri sorumlusu ve iletişim, amaç/işleme sebepleri, alıcılar ve aktarım mekanizması, VERBİS yükümlülüğü değerlendirmesi, gerekli idari tedbirler, HTTPS ve üretim hazırlığı. Bu adımlar olmadan tam KVKK uyumu veya canlı kayıt ilan edilmez.

## Kabul kriterleri
- Rıza olmadan temel ilan, eşleştirme ve teslim akışı çalışır.
- Rıza gerektiren isteğe bağlı işlem geçerli tercih olmadan API tarafından reddedilir; geri çekme sonrası yeni işlem engellenir. Amaçlar bağımsızdır.
- Eski veya değiştirilmiş belge özeti reddedilir; kayıt ve geri çekme geçmişi doğrulanabilir.
- Kullanıcılar arası veri izolasyonu ve eşzamanlı istek testleri geçer; mevcut 255 JS ve backend CI regresyonu çalıştırılır.
- Demo DB ve sunum kısayolu değiştirilmez; main merge ve mevcut DB migration için ayrıca açık onay.

## Resmi kaynaklar
- KVKK Açık Rıza Alırken Dikkat Edilecek Hususlar: https://www.kvkk.gov.tr/Icerik/2037/Acik-Riza-Alirken-Dikkat-Edilecek-Hususlar
- Aydınlatma Tebliği: https://www.kvkk.gov.tr/Icerik/4132/aydinlatma-yukumlulugunun-yerine-getirilmesinde-uyulacak-usul-ve-esaslar-hakkinda-teblig
- Hizmetin Açık Rıza Şartına Bağlanması: https://www.kvkk.gov.tr/Icerik/5412/Acik-Rizanin-Hizmet-Sartina-Baglanmasi
- İmha Yönetmeliği: https://www.kvkk.gov.tr/Icerik/5441/KISISEL-VERILERIN-SILINMESI-YOK-EDILMESI-VEYA-ANONIM-HALE-GETIRILMESI-HAKKINDA-YONETMELIK
- Hak başvuruları: https://www.kvkk.gov.tr/Icerik/2046/Ilgili-Kisiler-Tarafindan-Yapilan-Basvurularin-Cevaplanmasi-Yukumlulugu
- Yurt dışı aktarım standart sözleşme bildirimi: https://www.kvkk.gov.tr/Icerik/8043/Standart-Sozlesme-Bildirim-Modulu-Hakkinda-Kamuoyu-Duyurusu
