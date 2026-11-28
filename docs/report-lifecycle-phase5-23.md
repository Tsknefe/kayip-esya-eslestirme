# Phase 5.23 — İlan yaşam döngüsü denetimi

Durum: Kod incelemesi ve önerilen kabul ölçütleri. Uygulama, migration veya yeni test koşusu yapılmış değildir. Taban: e5a57213bf2cbcd3ea605969c47fe7dc2752ff34.

## Mevcut durum

- `ReportEndpoints.ChangeStatusAsync` sahibi ve enum değerini doğrular; mevcut duruma, moderasyon görünürlüğüne veya bağlı sahiplik taleplerine ilişkin geçiş kuralı uygulamadan durum atar. Bu nedenle kapanmış ilanı yeniden aktif etmek veya devam eden talebi bulunan ilanı kapatmak mevcut kod açısından mümkündür.
- `OwnershipClaimEndpoints.CreateAsync` iki aktif/görünür ilanı doğrular, sonra başvuru ve bildirimi kaydeder. İlan kapatma ile ortak atomik koordinasyon yoktur.
- `ReviewAsync` ve `DeliverAsync` koşullu güncellemeler kullanır. Teslim, iki aktif ve görünür ilanı aynı işlemde Resolved yapar, başvuruyu Delivered yapar ve kodu tüketir. İlan sahibinin genel durum ucu bu işlemin tarihsel tutarlılığını korumalıdır.
- `PhotoEndpoints.GetSharedAsync` sadece aktif ve görünür ilan için yayımlanmış kopya verir. Durum değişikliği paylaşım dosyalarını silmez. Yeniden aktivasyon, eski paylaşımın yeniden görünmesine neden olabilir.
- `MatchesAsync` önbellekten gelen adayların aktif/görünür olmasını tekrar kontrol eder; hibrit eşleştirme aynı görünürlük koşulunu doğrudan sorgular. Bu kontroller korunmalı.
- Kullanıcı portalı `reportRow` içinde durum rozeti vardır; durum değiştirme eylemi bulunmaz. Moderasyon IsHidden alanı yaşam döngüsünden ayrıdır.

## Önerilen ürün kuralları (henüz uygulanmadı)

| Başlangıç | Hedef | Kural |
| --- | --- | --- |
| Active | Resolved | Kullanıcı sistem dışında eşyayı bulduğunu/teslim ettiğini açıkça onaylayabilir; bu işlem doğrulanmış sistem teslimi veya Delivered başvurusu oluşturmaz. |
| Active | Cancelled | İlan sahibi açık onayla ilanı geri çekebilir. |
| Active | Active | Aynı duruma yönelik isteğin davranışı sözleşme ve testlerle belirlenmeli; yan etki üretmemeli. |
| Resolved veya Cancelled | Active veya başka kapalı durum | İlk sürümde yeniden açma yok; yeni ilan oluşturma önerilir. |
 
Her iki kapatma eylemi de aktif/görünür ilan ve sahiplik yetkisi gerektirir; Pending veya Approved talep varken kapatma reddedilir. Delivered geçmişi değiştirilmez. Onaylı talebin istisnai iptali ayrı yetki ve iş akışı tasarımı gerektirir; bu aşamada otomatik iptal eklenmez. Kapatma silme değildir. Mevcut özel fotoğraf ve ilan geçmişi saklama/imha politikasına kadar korunur. Gizlilik veya erişim kontrolleri gevşetilmez.

## Uygulama sırası

1. Backend: Mevcut PATCH uç adresi ve başarılı yanıt şeması korunarak durum kuralları, 404/409 yanıtları ve atomik yazma tasarlanmalı. İlan kapatma, talep oluşturma, inceleme ve teslim arasında tutarlı kilit sırası veya eşdeğer veritabanı düzeyinde koordinasyon kurulmalı. Yalnızca AnyAsync ardından SaveChangesAsync yeterli değildir. SQLite ve PostgreSQL üzerinde ayrı doğrulama yapılmalı. Eşzamanlı moderasyon ve kimlik güncelleme davranışı da kontrol edilmeli.
2. Portal: Yalnızca izinli durumlarda açık onayla kapatma/iptal, eski görünümün geçersizleştirilmesi, çift istek engeli, gerçek sunucu yanıtına göre rozet ve hata mesajı. Klavye ve dar ekran desteği.
3. E2E: İki kullanıcı, sentetik veri ve izole depolama. Canlı demo veritabanı veya mevcut fotoğraf deposunda yarış testi yapılmaz.

## Kabul ölçütleri

- Sahip olmayan kullanıcı 404; geçersiz enum 400; yasak durum geçişi, görünürlük veya talep çatışması için 409.
- Aktif kayıp/bulunan ilanın izinli kapanması; yeniden açma reddi; aynı isteğin tekrarında tanımlı ve yan etkisiz davranış.
- Pending/Approved talep ile kapanma yarışı, talep oluşturma/kapatma, inceleme/kapatma, teslim/kapatma ve iki sekmeden kapanma. Başarılı sistem tesliminin iki Resolved ilanı ve tek Delivered talebi korunur.
- Kapalı ilan arama, harita, normal/hibrit eşleştirme ve paylaşılan fotoğraftan sunulmaz; eski önbellek bunu aşamaz.
- İlan sahibinin geçmişi korunur; başkalarının özel verisi sızmaz; yeni bildirim veya teslim kaydı uydurulmaz.
- Mevcut 300 .NET testi ve frontend regresyon paketi, izole SQLite HTTP ve PostgreSQL yarış testleri. Uzaktaki CI ayrıca doğrulanmalıdır.
- Main birleştirmesi açık onaydan sonra. Bu belge tek başına güvenlik açığını kapatmaz.

