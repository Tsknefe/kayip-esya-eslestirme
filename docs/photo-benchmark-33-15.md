# Adım 33.15 — İzinli yerel görsel eşleşme değerlendirmesi

**Amaç:** Adım 33.14'teki sentetik pozitif/negatif testlerin ötesine geçmek için, aynı fiziksel eşyanın farklı fotoğrafları ve birbirinden farklı fiziksel eşyaların fotoğrafları üzerinde `PhotoSimilarity` görsel skorunu ayrı ayrı ölçebilmek.

Bu adım **metin/eşleşme ağırlıklarını ve çalışan API'yi değiştirmez**. Yeni araç yalnızca bir komut verildiğinde çalışır; rastgele `%TEMP%`, PostgreSQL, kullanıcının eski JBL ilanı, Ollama veya kullanıcı portalına bağlanmaz.

## 1. Etik ve ölçüm kuralları

- Kendi çektiğin veya ölçüm için açıkça izin aldığın fotoğrafları, canlı uygulama veritabanından **ayrı** bir çalışma klasörüne yerleştir. İzin yoksa fotoğrafı kullanma. Dosyaları bu sohbete yüklemek gerekmez.
- Her nesneye gerçek kimlik/isim veya seri numarası içermeyen kararlı bir `objectId` ver.
- Pozitif etiket yalnızca **aynı fiziksel eşyanın iki ayrı çekimi** için `samePhysicalObject=true`. Aynı resmin iki kopyasını pozitif çift olarak kullanma; CLI SHA-256 ile bunu reddeder.
- Negatif etiket iki farklı fiziksel nesneye verilir; aynı marka, model ve renk yine de negatif olabilir.
- `development` ve `holdout` kümelerinde **hiçbir fiziksel nesne ortak olmayacak**. CLI bu ayrımı `objectId` ile doğrular.
- Test fotoğraflarının çekim ortamı, ışığı, açısı ve cihazı değiştirilebilir; ancak bu farklılıkları deney günlüğüne kaydet. Yüz, kimlik, konum/metaveri ve başka kişisel bilgiler içeren dosyaları temizle.
- Bir çiftin iki görüntüsünden biri yeterli dokulu değilse araç o çifti dışlar ve **kaç çiftin dışlandığını** ayrıca raporlar. Skor yok diye sıfır puan atamaz.
- Görüntü özellikleri dHash ve ortalama RGB'dir. Bu nesne tanıma/segmentasyon modeli değildir.

## 2. Manifest biçimi

Örnek: `docs/examples/photo-benchmark-manifest.example.json`. Örneğin:

```json
{
  "pairs": [
    {
      "pairId": "dev-001",
      "split": "development",
      "leftObjectId": "dev-headphone-01",
      "rightObjectId": "dev-headphone-01",
      "samePhysicalObject": true,
      "leftImage": "dev/first-angle.jpg",
      "rightImage": "dev/second-angle.jpg"
    },
    {
      "pairId": "dev-002",
      "split": "development",
      "leftObjectId": "dev-headphone-01",
      "rightObjectId": "dev-headphone-02",
      "samePhysicalObject": false,
      "leftImage": "dev/first-angle.jpg",
      "rightImage": "dev/different-headphone.jpg"
    }
  ]
}
```

`leftImage` ve `rightImage` yolları `--root` klasörüne göre göreli olmalıdır. Klasör dışına çıkan yollar, dosya sistemindeki bağlantılar, izin verilmeyen uzantılar ve boyutu 10 MB'ı aşan dosyalar reddedilir. Desteklenen uzantılar: JPG, JPEG, PNG, WEBP.

Bu **iki çiftlik örnek**, ancak aracın kullanım biçimini gösterir; eşik önerisi üretmek için yeterli değildir.

## 3. Komut satırı — Windows PowerShell

```powershell
$repo = 'C:\Users\TR\Desktop\kayip-esya-step33'
$root = Join-Path $env:USERPROFILE 'Pictures\KayipEsya-Benchmark-Izinli'
$manifest = Join-Path $root 'manifest.json'
$output = Join-Path $root 'benchmark-aggregate.json'

dotnet run --project "$repo\tools\PhotoMatchBenchmark\PhotoMatchBenchmark.csproj" -- `
  --manifest "$manifest" --root "$root" --output "$output"

if ($LASTEXITCODE -ne 0) { throw 'Benchmark gecersiz veri nedeniyle durduruldu.' }
Get-Content $output -Raw
```

Gerçek dosyalar hazır değilse bu komutu çalıştırmana gerek yok. Projeye otomatik resim eklenmez.

## 4. Ölçümler ve değerlendirme metodolojisi

Araç `baselineThreshold=0.80` için, her iki bölmede ayrı olarak aşağıdaki sayımları üretir:

- `TruePositive` (TP): farklı fotoğraf ama aynı nesne olarak doğru eşleşen.
- `FalsePositive` (FP): farklı nesneyi yanlışlıkla aynı diye eşleyen.
- `TrueNegative` (TN): farklı nesne olduğunu doğru şekilde ayıran.
- `FalseNegative` (FN): aynı nesnenin farklı fotoğrafını kaçıran.
- `Precision = TP/(TP+FP)`; `Recall = TP/(TP+FN)`.
- `FalsePositiveRate = FP/(FP+TN)`; `FalseNegativeRate = FN/(FN+TP)`.
- `BalancedAccuracy = (Recall+Specificity)/2`. Payda sıfırsa metrik `null` olur, sahte %0 veya %100 yazılmaz.

`baselineThreshold=0.80` sadece keşif amaçlıdır; mevcut API'nin kullanılacağı veya doğru eşik olduğu anlamına **gelmez**.

**Güvenlik kapısı:** Development ve holdout bölmelerinin **her birinde** en az 20 pozitif, 20 negatif çift ve 10 farklı nesne bulunmadıkça sistem geçici eşik + holdout sonucu üretmez. Development yetersizse `insufficient_development_data`, holdout yetersizse `insufficient_holdout_data` sonucu döner.

Kapı geçilirse yalnızca *development* örneklerinin balanced accuracy sonucuyla 0.00–1.00 arasında %1'lik adımlarla `exploratoryThreshold` seçilir; eşitlikte yüksek eşik seçilir. Ardından bu eşik *holdout* üzerinde bir kez değerlendirilir. Holdout ile eşik ayarlanmaz.

**Önemli:** 20/20 asgari örnek sayısı istatistiksel kesinlik kanıtı değildir. Aynı nesneden üretilen çiftler bağımsız örnekler sayılmaz; güven aralıkları ve gerçek hayat hata oranı raporlanmaz. Her iki bölme yeterliyse sonuç yine `exploratory_only` statüsündedir. Gerçek sistemde eşik/ağırlık değiştirmek için daha geniş, bağımsız dış doğrulama ve ayrı onay gerekir.

## 5. Çıktı ve korumalar

Çıktı `benchmark-aggregate.json` dosyasında yalnızca toplu sayımlar, oranlar, statü, kullanılabilir/dışlanan çift sayısı ve sınırlamalar bulunur. **Resim baytları, yollar, kimlikler, nesne kimlikleri ve tekil çift skorları rapora alınmaz.**

Aynı görüntü baytlarının bir pozitif çiftte yeniden kullanımı reddedilir. Farklı nesne etiketi altında aynı görüntü tekrarının görülmesi, çelişen etiket olarak reddedilir. Nesnelerin gelişim/holdout kümeleri arasında sızması reddedilir. Deney verisi dosyaları özel klasörlerinde kalır; araç silmez, taşımaz veya yüklemez.

## 6. CI kapsamı

- .NET xUnit testleri: confusion matrix, sıfır payda, yetersiz veri, geliştirme dışında eşik öğrenmeme, veri sızıntısı, etiket çelişkisi, bozuk skorlar.
- Python yalnızca CI testi: standart kütüphaneyle sentetik PNG üretir, çevrimdışı CLI'yi çalıştırır, toplu JSON'u doğrular, kopya görüntü, nesne sızıntısı ve göreli yol kaçışını reddettiğini kontrol eder.
- Gerçek kullanıcı fotoğrafı, PostgreSQL, portal ve üretim sınıflandırma eşikleri değiştirilmez.

## 7. Tamamlanma / sıradaki karar

Aracın yazılması ve testlerden geçmesi, **değerlendirme altyapısını** hazırlar; gerçek farklı JBL kulaklıkların yanlış pozitif oranı henüz bilinmez. Gerçek değerlendirme ancak açık izinli ve doğru etiketli bağımsız fotoğraf verileri mevcut olduğunda yapılabilir.
