# Adım 33.17 — Fotoğraf veri kalitesi, çekim çeşitliliği ve zor negatif denetimi

Bu araç yalnızca 33.16 ile elle etiketlenen ve açık izinli yerel fotoğraf veri kümesinin KALİTESİNİ denetler. Nesne tanıma modeli değildir; canlı API, fotoğraflar, eşik değerleri, mevcut JBL demo verileri ve PostgreSQL/SQLite kayıtları değişmez. FPR, FNR veya gerçek dünya doğruluk oranı üretmez.

## 1. Gerekli dosyalar

33.16 standardına uygun, kendi belirlediğin yerel veri kümesinde development/ ve holdout/ klasörleri ile manifest.json bulunmalı. Buna ek olarak veri kümesi köküne capture-conditions.json dosyasını elle hazırlamalısın. Şema örneği docs/examples/photo-capture-conditions.example.json dosyasında.

capture-conditions.json içindeki photos listesi, klasördeki HER fotoğrafı tam olarak bir kez tanımlamalı. Alanlar:

- image: root klasörüne göre göreli fotoğraf yolu; yalnızca manifestteki fotoğraflar değil, veri kümesindeki bütün fotoğraflar listelenir
- session: fotoğrafların çekildiği bir çekim koşulu/oturumu için kişisel bilgi içermeyen rastgele etiket (dev-session-01 gibi); kamera ID, saat, konum, isim veya EXIF koyma
- angle: front, rear, side, top, bottom, three_quarter veya other
- lighting: daylight, indoor, dim veya mixed
- background: plain, cluttered, outdoor veya other

objects listesindeki HER fiziksel nesne için yalnızca objectId ve appearanceGroup bulunur. appearanceGroup (ör. black-overear) kullanıcının elle belirlediği, kişisel bilgi içermeyen görsel görünüş grubudur. Aynı görünüş grubu içindeki farklı fiziksel nesneler zorlu negatif örnek sayılır. Etiket gerçek nesne kimliğinin bağımsız doğrulaması değildir.

## 2. Çalıştırma

Önce bir 33.17 feature worktree klasöründeki scripts/ değil, tools/PhotoMatchBenchmark/audit_conditions.py dosyasını kullan. PowerShell komut örneği (ROOT klasörü gerçek, izinli fotoğraflar ve manifest ile dolu olmalı):

    $repo = 'C:\Users\TR\Desktop\kayip-esya-step33'
    $root = Join-Path $env:USERPROFILE 'Pictures\KayipEsya-Benchmark-Izinli'
    py -3 "$repo\tools\PhotoMatchBenchmark\audit_conditions.py" --root "$root" --confirm-permissions --dry-run

Çıktıyı incele, çekim etiketlerini manuel doğrula. Ardından --dry-run yerine hiçbir seçenek vermezsen root/quality-audit.json raporu yalnızca bir kez oluşturulur; mevcut raporun üzerine yazılmaz. Dosya yolları, fotoğraf baytları, ham çekim oturumu, obje kimliği veya fotoğraf adları rapora girmez.

**Gerçek veri klasörü henüz hazır değilse bu komutları çalıştırma.** Geliştirmeyi sentetik fotoğraf testleriyle ayrıca doğrulayabiliriz; mevcut JBL test fotoğrafını otomatik değerlendirme verisi olarak kullanmayacağız.

## 3. Denetlenen riskler

- Aynı çekim oturumu etiketinin development ve holdout kümelerinde birlikte geçmesi: shared_capture_sessions_across_splits uyarısı
- Pozitif çiftlerin hepsinin aynı çekim oturumuna dayanması; yakından ilişkili kopya çekimlerinin performansı şişirme riski
- Pozitif çiftler arasında farklı kamera açısı, ışık ve arka plan bulunup bulunmadığı
- appearanceGroup alanlarına göre aynı görünüş sınıfındaki iki farklı fiziksel nesnenin negatif çiftte karşılaşıp karşılaşmadığı
- Görüntü dosyasının başlığında bildirilen çözünürlükte kısa kenarın 256 pikselin altında olması; dosya başlığından boyut okunamaması
- Mevcut 33.15 minimum çift sayıları (her split için 10 nesne, 20 pozitif ve 20 negatif çift)
- Manifestte etiketli fiziksel nesne kimliği ile dosya klasörünün uyuşmaması ve tüm fotoğrafların/nesnelerin metadata kapsamına alınmış olması

Uyarılar mevcut veri kümesini değiştirmez, fotoğrafları kopyalamaz veya silmez. Durum descriptive_checks_passed olsa bile bu kesin kalite onayı değildir. Fotoğraf parlaklığı, bulanıklığı, nesne segmentasyonu, gerçek fiziksel kimlik veya kişisel veri sızıntısı otomatik doğrulanmaz. Dosya boyutu kontrolü gerçek görsel kalitesi ölçümü değil, ön koşuldur.

## 4. Yorum ve sonraki test

Önce 33.16 manifest üretimi, ardından 33.17 çevrimdışı çekim denetimi; sonrasında 33.15 benchmark üzerinden TP/FP/TN/FN ve FPR/FNR ayrı raporlanabilir. Holdout veri kümesi eşik seçmek için kullanılmaz. Farklı model ve renklerden çok sayıda fiziksel eşya, farklı çekim koşulları ve bağımsız etiket doğrulaması olmadan bir doğruluk yüzdesi açıklanamaz.

## 5. CI

tests/e2e/Run-PhotoDatasetAuditTests.py yalnızca sentetik PNG ve sahte, kişisel bilgi içermeyen etiketler üretir. Pozitif/negatif kapsam, sınırlı ışık/açı, aynı oturumun split sızıntısı, yanlış nesne etiketleri, çıktı güvenliği, JPEG dosya başlığı ve isteğe bağlı Windows symlink testi kapsanır.
