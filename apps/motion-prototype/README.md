# Kayıp Eşya motion prototipi

Üretim portalından bağımsız HTML, CSS ve JavaScript prototipi. Giriş, ilan
listesi ve eşleşme sahneleri üst menüden veya akış içindeki düğmelerden erişilir.
[Storyboard](Storyboard.md) görsel kararları ve hareket sırasını açıklar.

## Örnek sahneler

Bu klasörde `python3 preview.py` çalıştırın ve tarayıcıda
`http://127.0.0.1:4173` adresini açın. **Örnek akışı aç** üç sahneyi
oturumsuz gösterir. Örnek akışta sayısal puan ve sahiplik talebi yoktur.
Sıralama, satırdan detaya geçiş ve iki kartın bağlanması örnekle denenebilir.

## Yerel API ile

İzole bir geliştirme API'sini başlattıktan sonra portunu verin:

```bash
MOTION_API_PORT=5080 python3 preview.py
```

PowerShell karşılığı:

```powershell
$env:MOTION_API_PORT = '5080'
python preview.py
```

Kendi test hesabınızla giriş yapın. İlanlar mevcut API'den gelir. Skor
`hybrid-matches` yanıtından alınır ve yüzde biçiminde gösterilir. Geçerli
kayıp ve bulunan ilan çifti için onaylanan sahiplik talebi mevcut API'ye
gönderilir. Prototip API veya veritabanı davranışını değiştirmez.

Windows'ta Python 3 ile yerel önizleme başlatılabilir. GSAP Core 3.13.0
yerel dosyadır. Harici CDN veya WebGL yoktur. CSP yalnızca aynı origin
kaynaklarına izin verir. Sayfa hareket azaltma tercihine uyar.

## Phase 1.1

Örnek akışta şemsiye, defter ve matara için sentetik çizimler kullanılır.
API'nin gönderdiği ilanlarda fotoğraf bulunmadığında nötr eşya simgesi
gösterilir. Bu önizleme fotoğraf yüklemez. Giriş formu yalnızca bağlı
yerel API'den gerçek oturum alır. Örnek akışta hesap, puan veya sahiplik
yetkisi gösterilmez.

İlan detayından **Escape** ile seçilen satıra dönebilirsiniz.
Eşleşme sahnesindeki **Rotayı yeniden çiz** düğmesi mevcut eşleşmenin
hareketini yeni API isteği göndermeden tekrar oynatır.
