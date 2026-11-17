# Adım 33.16 — İzinli görsel veri kümesi hazırlama

Bu adım gerçek fotoğraflarda doğruluk ölçümü değildir: mevcut JBL demo kayıtları, SQLite/PostgreSQL, API, portal ve puan ağırlıkları değişmez. Araç yalnızca açıkça belirlenen yerel fotoğraf klasöründen etiketli değerlendirme çiftleri üretir.

## Etik ve veri güvenliği

- Yalnızca kişisel olarak sahip olduğun veya açık izinle değerlendirebildiğin fiziksel eşyaları kullan. İzin bayrağı bir kullanıcı beyanıdır; otomatik izin doğrulaması değildir.
- Fotoğraftan yüz, kimlik, kart, QR, kişisel yazı ve metaverileri dikkatle kaldır. Hazırlama aracı yalnızca bazı EXIF işaretlerini tarar: bu tam bir gizlilik taraması değildir.
- Aynı fiziksel eşyaya yalnızca bir takma kimlik ver. Farklı fiziksel eşyalara farklı kimlik ver. Kimliklerde kişi, seri numarası veya özel bilgi kullanma.
- Aynı eşyadan iki veya üç farklı açı/ışıkta bağımsız çekim kullan. Aynı fotoğrafın kopyası ikinci çekim sayılamaz.
- Fotoğrafları yalnızca yerel özel klasörde sakla; GitHub'a veya bu sohbete yüklemek zorunda değilsin.

## Örnek klasör düzeni

    Pictures/KayipEsya-Benchmark-Izinli/
      development/
        headphones/
          dev-item-01/
            view-01.jpg
            view-02.jpg
            view-03.jpg
          dev-item-02/
            view-01.jpg
            view-02.jpg
      holdout/
        headphones/
          hol-item-01/
            view-01.jpg
            view-02.jpg
            view-03.jpg
          hol-item-02/
            view-01.jpg
            view-02.jpg

development ve holdout iki ayrı fiziksel nesne kümesidir. Aynı gerçek eşya iki kümede olmamalı. Aynı kategori etiketindeki farklı eşyalardan özellikle zor negatif çiftler oluşturulur. Kategori ve nesne klasörlerinde küçük ASCII harfler, rakamlar, tire ve alt çizgi kullanılır. Her nesne klasöründe en az iki farklı fotoğraf gerekir.

## Kullanım

Windows PowerShell ile, fotoğrafları elle hazırladıktan SONRA:

1. repo değişkenini çalışan 33.16 özellik dalı veya ayrı test klasörüne ayarla (örneğin C:/Users/TR/Desktop/kayip-esya-step33).
2. root = kullanıcı tarafından hazırlanan Pictures/KayipEsya-Benchmark-Izinli klasörüdür.
3. Ön kontrol: py -3 tools/PhotoMatchBenchmark/prepare_dataset.py --root ROOT --confirm-permissions --dry-run
4. Yerel manifest oluştur: aynı komutu --dry-run olmadan çalıştır. Yalnızca ROOT/manifest.json yazılır, eski dosyanın üzerine yazılmaz.
5. Ardından 33.15 benchmark aracına --manifest ROOT/manifest.json --root ROOT --output ROOT/benchmark-aggregate.json parametreleriyle başvur.

Hazır izinli fotoğraflar yoksa komutları şimdi çalıştırma. Python aracı Python 3.9 ve sonrası standart kütüphane ile çalışır; ağ bağlantısı veya otomatik görüntü yükleme kullanmaz.

## Nasıl etiketlenir?

- Aynı takma kimlik klasöründeki farklı fotoğraflar pozitif (samePhysicalObject=true).
- Aynı eşya türündeki farklı takma kimlik klasörleri negatif (samePhysicalObject=false).
- Her nesnenin ilk en fazla üç çekiminden iki komşu pozitif çift, aynı türün farklı iki komşu nesnesiyle negatif çiftler üretilir.
- Aynı görüntünün SHA-256 kopyaları, tekrar edilen nesne kimlikleri, symlink, yanlış dosya imzası, uygunsuz boyut ve bazı EXIF işaretleri reddedilir.
- Düşük örnek sayısında sonuç insufficient_labelled_photos olur. Yeterli sayıda çift varsa bile yalnızca exploratory_only; sahada doğruluk kanıtı değildir.

Mevcut 33.15 pilot kapısı her bölmede en az 10 farklı nesne, 20 pozitif çift, 20 negatif çift ister. Örneğin tek bir kategoride her bölmede 10 eşya, her eşyadan üç ayrı fotoğraf; toplam en az 20 ayrı fiziksel eşya ve 60 çekim, sadece asgari sayı kontrolünü karşılayabilir. Bu istatistiksel güvenilirlik anlamına gelmez ve mevcut ağırlıklar değiştirilmez.

Başlangıç olarak her bölmede iki farklı nesne ve bunların ikişer/üçer fotoğrafıyla sistemi deneyebilirsin. Fotoğrafların doğru etiketli ve izinli olup olmadığı yine insan kontrolüne bağlıdır.

## Ölçüm sınırları

Eşyanın gerçekten aynı fiziksel nesne olup olmadığı klasör etiketlerinden anlaşılamaz; kullanıcının elle doğrulaması şarttır. Aynı nesneden çok sayıda çift gerçek bağımsız gözlem sayılmaz. EXIF başlığı kontrolü tam veri gizliliği veya biyometrik güvenlik kontrolü değildir. Aracı kullanmak üretim API'sini, veritabanını, fotoğraf kayıtlarını veya eşleşme eşiklerini değiştirmez.
