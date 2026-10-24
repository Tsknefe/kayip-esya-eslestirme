# Sprint 01 — İlk çalışan uçtan uca demo

## Hedef

İki sahte kullanıcıyla birinin kayıp, diğerinin bulunan eşya kaydı açması ve ilk kullanıcının eşleşme önerisi görebilmesi.

## Kabul kriterleri

- [x] `/health` endpoint'i ve `/docs` arayüzü tanımlı.
- [x] 2 farklı kullanıcı kaydolabiliyor ve oturum açabiliyor.
- [x] `LOST` / `FOUND` kayıtları aynı API üzerinden oluşturulabiliyor.
- [x] Eşleşme sonucu başlık ve puanla dönüyor; gizli iletişim bilgisi dönmüyor.
- [x] Başka kullanıcı bir kaydı değiştiremiyor.
- [x] Testler çalışıyor.
- [ ] **Ekip** bilgisayarlarında kurulum tekrarlanıp doğrulanacak.
- [ ] **GitHub** üzerinde özel depo açılıp ekip erişimleri tanımlanacak.
- [ ] **Mustafa** API sözleşmesini onaylayacak ve ilk web ekranını API'ye bağlayacak.
- [ ] **Ali** kategori ve veritabanı alanlarını gerçek kullanım senaryolarına göre gözden geçirecek.
- [ ] **Yavuz** fakülte birimleriyle görüşme ve pilot için gerekli izinlerin durumunu netleştirecek.

## Örnek senaryo

İlk hesap: `Siyah Sony kulaklık`, kayıp, Teknoloji Fakültesi Kütüphane. İkinci hesap: `Sony siyah kulaklık`, bulundu, aynı çevre ve tarih. Eşleştirme puanı öneri olarak görünür, **otomatik teslim onayı gerçekleşmez**.
