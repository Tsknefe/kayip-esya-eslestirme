# Geliştirme yol haritası

## Faz 0 - Repo ve çalışan API (başlangıç teslimi)

- [x] Proje yapısı, Git, README ve CI dosyası
- [x] FastAPI, SQLAlchemy, Alembic
- [x] Kayıt / giriş / JWT
- [x] Kayıp-bulunan rapor kayıtları
- [x] Başlangıç benzerlik puanı
- [x] Birim + API testleri

## Faz 1 - Ortak model ve arayüz entegrasyonu

- [ ] Kategori ve konum sözlüğü, enum/ID standardizasyonu (Efe + Ali)
- [ ] OpenAPI istemci sözleşmesi ve hata kodları (Efe + Mustafa)
- [ ] Web/mobil kullanıcı akışları, ekranlar, entegrasyon (Mustafa)
- [ ] PostgreSQL yerel Docker Compose, veri taşıma provası (Ali + Efe)
- [ ] Geliştirme / staging ortamları, gizli anahtar yönetimi (Ali)

## Faz 2 - Gerçek sahibine teslim doğrulaması

- [ ] Sahiplik iddiası (claim), beklemede/onaylandı/reddedildi modeli (Efe)
- [ ] Yalnızca yetkili bulunan-eşya sorumlusunun karar verebildiği iş akışı (Efe)
- [ ] Gizli doğrulama soruları ve güvenli mesajlaşma / aracılık (Efe + Mustafa)
- [ ] Rate limit, brute-force koruması, e-posta doğrulama (Efe + Ali)
- [ ] Fotoğraf yükleme; içerik tarama, boyut sınırı, erişim denetimi (Ali + Mustafa)

## Faz 3 - Eşleştirme kalitesi ve değerlendirme

- [ ] Etiketli, kişisel veri içermeyen senaryolar; precision@k / recall@k (Efe + Ali)
- [ ] Eşleşme gerekçeleri; yanlış pozitif oranları; test kalibrasyonu (Efe)
- [ ] Anonimleştirilmiş ölçüm, 30 pilot kullanıcı hedefi (Yavuz + Ali)
- [ ] Anketler, %80 doğru test eşleşmesi ve %80 olumlu geri bildirim **hedeflerinin ölçümü** (Yavuz + Ali)

## Faz 4 - İzin, güvenlik ve son sunum

- [ ] Fakülte/idari birim uygun görüşleri, KVKK değerlendirmesi, aydınlatma/onam metinleri (Yavuz)
- [ ] Kullanıcı verisi saklama/silme politikası ve log hijyeni (Ali + Efe)
- [ ] Son kullanıcı testleri, performans ölçümü, hata düzeltmeleri (Tüm ekip)
- [ ] Teknik rapor, kullanım kılavuzu, demo videosu ve sonuç sunumu (Tüm ekip)
