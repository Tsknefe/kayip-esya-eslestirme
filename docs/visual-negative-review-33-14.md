# Adım 33.14 — Görsel negatif eşleştirme ve inceleme uyarısı

## Neden?
Adım 33.13'te aynı fotoğrafın iki ayrı test ilanına yüklenmesi sonucunda görsel puan %100 ve karma puan %96,1 çıktı. Bu sadece iki kopya görüntünün düşük seviyeli benzerlik metriğinde eşleştiğini gösterir. Nesnenin gerçekten aynı fiziksel eşya olduğunu, modelin nesne tanıdığını veya kişinin sahip olduğunu kanıtlamaz.

`PhotoSimilarity`: saniyede tahmin yapan bir ML nesne tanıma modeli değil, 9×8 gri görüntüden 64 bitlik fark özeti (dHash) ve 72 noktanın ortalama RGB değerlerine dayalı bir görüntü parmak izidir. Bu özellikler bazı görsel değişikliklere hassastır, bazı farklı nesneleri ise benzer puanlayabilir.

`HybridMatchingService`: iki kullanılabilir fotoğraf varsa `0.75 × metin + 0.25 × görsel`, yoksa metin puanını kullanır. Bu puan sıralama sezgisidir; sahiplik veya nesne kimliği olasılığı değildir.

## 33.14 değişikliği
- Hesaplanan puanı, eşleşme eşiğini, kullanıcı izinlerini veya fotoğraf saklamayı değiştirmez.
- Her hibrit adayda sadece **sabit bir inceleme kodu** verir:
  - `photo_unavailable`: kullanılabilir iki fotoğraf yok.
  - `visual_below_text`: görsel puan metin puanından en az 0,20 düşük.
  - `visual_unverified`: görsel kıyaslama yapıldı, ancak sahiplik ya da eşya kimliği onaylanmadı.
- `0.20` farkı **yalnızca deneysel, kalibre edilmemiş bir uyarı eşiğidir**. Düşük görsel skor her zaman farklı fiziksel nesne; yüksek skor da aynı fiziksel nesne demek değildir.
- Portal, yanıtın kodunu ve skor tutarlılığını doğrular; sunucudan gelen metin ve HTML'yi alıp ekrana işlemez. Hatalı veya eksik veri varsa güvenli hata uyarısı gösterir.
- Kullanıcı **Sahiplik talebi oluştur** butonunu kullanabilir fakat bağımsız manuel sahiplik doğrulaması olmadan otomatik onay veya teslim gerçekleştirilmez.

## Negatif otomatik test
- İki sentetik desen: dikey ve yatay siyah-beyaz şeritler. Görsel skorları farklı, yüksek metin benzerliği var ve karma puan hâlâ yüksek çıkabildiği için özellikle uyarı kontrol ediliyor.
- Birim testlerinde aynı, farklı, yetersiz görüntü ve bozuk skor durumları ayrı kontrol edilir.
- İzole SQLite HTTP/E2E testlerinde iki ayrı test hesabı, aynı fotoğraflı pozitif çift ve farklı sentetik desenli negatif üçüncü ilan kullanılır. Pozitif çiftte `visual_unverified`; negatifte `visual_below_text` beklenir.
- Sunucu, başka kullanıcının fotoğraf baytlarını, iletişim bilgilerini, kimlik bilgilerini veya eşik altı özel kayıtlarını sonuç koduna koymaz.

## Henüz iddia edilemeyecekler
- Gerçek farklı kulaklık çiftlerinde yanlış pozitif / yanlış negatif oranları.
- Farklı kamera açısı, ışık, arka plan, kesim veya sıkıştırmada doğruluk.
- `0.20` inceleme eşiğinin güvenilirliği, sahadaki duyarlılık veya özgüllüğü.
- Görsel veya metinsel skordan sahiplik doğrulama.

Bu sorular için etiketli, izinli bir test veri kümesi ve ayrı eşik kalibrasyon raporu gerekir. Normal kullanıcı fotoğrafları bundan bağımsız test veri kümesi olarak kopyalanmamalıdır.
