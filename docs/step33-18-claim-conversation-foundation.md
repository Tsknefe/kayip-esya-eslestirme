# Adım 33.18.1 — Sahiplik talebi ve güvenli konuşma yetki temeli

Bu aşama, gelecekteki kullanıcılar arası mesajlaşmanın zorunlu önceki adımıdır. Mevcut kullanıcı portalında "Sahiplik talebi oluştur" butonunun görünmesi bir talebin API tarafından kabul edildiğini kanıtlamıyordu.

## Doğrulanan kritik uyumsuzluk

Adım 33.12'de `CategoryCompatibility.AreCompatible` ile `Elektronik / Siyah JBL Kulaklık` ve `Kulaklık / Siyah JBL Kulaklık Bulundu` ilanları karşılaştırılabilir hale getirildi. Ancak `OwnershipClaimRules.CanCreate` hâlâ `MatchingService.Normalize(lost.Category) == MatchingService.Normalize(found.Category)` koşuluna bağlıydı. Bu nedenle API, eşleşme ekranında %94.8 metin veya %96.1 hibrit puanı gösterilen bu çift için sahiplik talebini reddedebilirdi.

Yeni kural **aynı ihtiyatlı `CategoryCompatibility.AreCompatible` denetimini** kullanır. Diğer bütün korumalar değişmedi: kayıp ilanı yalnızca talebi gönderen kullanıcıya ait olabilir, bulunan ilan farklı hesapta olmalıdır, ilanlar aktif ve görünür olmalıdır, metinsel benzerlik asgari 0.45 puanı karşılamalıdır. Telefon ile kulaklık gibi açıkça farklı eşya türleri reddedilir.

## Gelecek mesajlaşma için yetki sözleşmesi

`ClaimConversationRules` (henüz hiçbir HTTP mesaj uç noktası veya mesaj veritabanı tablosu açmaz):

- Yalnızca sahiplik talebini gönderen kayıp eşya sahibi ve bulunan ilanının sahibi aday konuşma katılımcılarıdır.
- Kullanıcılar aynı kişi ise veya talebin yabancı bir kullanıcının kayıp ilanına ait olduğu görülürse erişim reddedilir.
- Yalnızca `Pending` ya da `Approved` statüsündeki, iki ilanı da aktif ve görünür olan talepler iletişime uygundur.
- `Cancelled`, `Rejected`, `Delivered`, gizlenmiş veya çözümlenmiş ilanlar iletişime uygun değildir.
- Mesaj taslağı en çok 500 karakter olabilir; kontrol karakterleri, tespit edilen telefon/e-posta/IBAN/TCKN benzeri hassas kişisel bilgiler reddedilir. Bu deterministik kontrol tüm kişisel bilgileri algılayamaz.
- Hiçbir mesajlaşma, AI aracılığıyla otomatik sahiplik onayı veya teslim işlemi oluşturmaz.

## Test stratejisi

- .NET: `OwnershipClaimRulesTests` içine gerçek JBL üst-alt kategori talebi, yetkisiz kullanıcı, belirsiz cihaz ve farklı eşya türü testleri eklendi.
- .NET: `ClaimConversationRulesTests` yalnızca iki katılımcı, kapalı talep durumları, gizli/çözülmüş ilan, sahte kullanıcı, yüklenmemiş ilişkiler ve hassas metin redlerini denetler.
- SQLite API E2E: iki farklı hesapla üst-alt kategorili talebin gerçekten HTTP 201 Pending döndürmesi; yabancı hesabın talebi okuyamaması, tekrarlı talebin 409 ve yanlış telefon adayının 400 dönmesi kontrol edilir.
- Testler geçici SQLite üzerinde çalışır. Gerçek JBL ilanları, fotoğrafları, PostgreSQL veya çalışır durumdaki yerel API değiştirilmez.

## Devamındaki 33.18.2 aşaması

Güvenli mesajlaşmanın gerçekten kullanılabilmesi için ayrı bir aşamada iki veritabanı sağlayıcısında (SQLite/PostgreSQL) **ayrı ayrı migration**, kimlik doğrulamalı katılımcı-güvenli listeleme/gönderme endpoint'leri, hız sınırı, moderasyon/şikayet, kısa saklama politikası, yetkisiz erişim ve eşzamanlı yazma testleri ve açık kullanıcı arayüzü gereklidir.

**Önemli:** Bu dal yalnızca erişim/validasyon temelini hazırlar ve gerçek sahiplik talebindeki bir API uyumsuzluğunu düzeltir. Kullanıcılar şu an bu geliştirme sayesinde mesaj gönderemez. Altyapı ve yerel testler doğrulanmadan `main` dalına alınmamalıdır. GitHub Actions kısa süre içinde log üretemeden kırılırsa bu bir başarılı test olarak gösterilmez; yerel kontrol zorunludur.
