# Katkı rehberi

Bu depo dört kişilik bir ders projesi için hazırlanmıştır. Ana dalı (`main`) doğrudan değiştirmek yerine, yapılacak iş için dal açın ve GitHub'da Pull Request (PR) gönderin.

```bash
git checkout main
git pull
git checkout -b feat/efe/claim-workflow
# Değişiklikleri yapın, testleri çalıştırın.
git add .
git commit -m "feat: add claim workflow"
git push -u origin feat/efe/claim-workflow
```

Önerilen commit önekleri: `feat:`, `fix:`, `test:`, `docs:`, `chore:`. Her PR, neyin değiştiğini ve nasıl test edildiğini açıklamalıdır. API değişiklikleri için örnek istek/yanıt ve test ekleyin. Veritabanı modelinde kalıcı değişiklik varsa Alembic migration ekleyin.

## Önerilen görev sınırları

- **Efe:** Backend REST API, yetkilendirme, eşleştirme ve claim doğrulama akışı.
- **Mustafa:** Web/mobil istemciler, kullanıcı deneyimi, API entegrasyonu.
- **Ali:** DB şeması incelemesi, test, performans, güvenlik ve verilerin güvenli işlenmesi.
- **Yavuz:** Koordinasyon, kurum iletişimi, izinler, kabul kriterleri ve dokümantasyon.

Gerçek öğrenci/çalışan bilgilerini, API anahtarlarını, JWT sırlarını, parola/oturum belirteçlerini veya gerçek eşya fotoğraflarını Git'e göndermeyin. Pilot kullanım için resmi onay ve onam süreçlerini tamamlayın.
