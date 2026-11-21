# Motion storyboard

MakeMePulse'ın [Nomadic Tribe vaka çalışması](https://www.makemepulse.com/case-study/nomadic-tribe) sahneleri birbirinden farklı hareketlerle canlandırıyor ve etkileşimi anlatının parçası olarak kullanıyor. Kampüs prototipi bu yaklaşımı kendi çizgisel yerleşkesi, gündüz paleti ve kayıp–bulunan akışıyla yorumluyor. Referansın ana sayfasına çalışma ağından doğrudan erişilemedi. İnceleme, stüdyonun indekslenmiş vaka çalışması üzerinden yapıldı.

| Sahne | Tetikleyici | Hareket / bilgi |
| --- | --- | --- |
| Giriş | İlk açılış, işaretçi ve form odağı | Başlık satırları kontrollü açılır. Yerleşkenin zemin ve işaret katmanları farklı hızlarda hareket eder. Kampüs rotası kısa bir çizimle görünür. |
| Portal | Giriş veya önizlemeye geçiş, sıralama ve detay | 180–360 ms ekran geçişi. FLIP tekniği gerçek DOM satır sırasını Web Animations API ile izler. View Transition destekleniyorsa satır başlığı detay başlığına bağlanır. |
| Eşleştirme | İlan eşleştirmesini açma | Kartlar karşı yönlerden girer. SVG rota bağlantıyı kurar. API skoru ve detaylar görünür, ardından geçerli çift için sahiplik eylemi vurgulanır. |

GSAP Core 3.13.0 yerel dağıtım dosyasıyla kullanılır. Flip ve standart CSSPlugin, katı CSP altında geçici inline stil oluşturduğu için etkinleştirilmedi. Ekran geçişlerinde Web Animations API, başlık paylaşımında View Transitions API kullanılır. Kaydırma kontrolü veya 3B render akışa katkı sağlamadığı için prototipe eklenmedi. Hareket azaltmada bütün içerik anında kullanılabilir.

## Phase 1.1 — Campus Journey

Rota, kesik bir kılavuz üzerinde ilerleyen mercan renkli bir çizgiyle
başlar. Varışta küçük bir halka açılıp yerine oturur. Aynı çizgi ve halka
yerleşke çiziminde, portal yönlendirmesinde ve eşleşmede kullanılır.

| Sahne | Hareketin temposu ve işlevi |
| --- | --- |
| Giriş | Başlık satırları ve kampüs çizimi yaklaşık ilk saniyede birlikte açılır. Rota 480 ms sonra çizilmeye başlar ve yaklaşık 1,5 saniyede hedefine varır. Form giriş hareketinin dışında kalır. İnce işaretçide üç mimari katman farklı yön ve uzaklıklarda kayar. |
| Portal | Solda görsel işaret, başlık, kategori, konum ve durum içeren bir ilan dizini bulunur. Sağdaki rota, ilan detayına geçişi izler. Sıralama satırları FLIP ile taşır, başlık uygun tarayıcıda View Transition ile detaya bağlanır. Escape detaydan seçilen ilana döner. |
| Eşleştirme | Kayıp ilan yatay kayar, bulunan ilan gecikmeli ve daha kısa bir derinlik hissiyle girer. Rota yaklaşık 620 ms'de başlar, 1,46 saniyede bağlantıyı tamamlar. Puan varsa ardından görünür. Karşılaştırma açıklaması açılabilir ve rota tekrar oynatılabilir. Uygun gerçek API çifti için talep eylemi bağlantı kurulduktan sonra erişilebilir olur. |

390 px'de form tek sütundur. Eşleşme kartları ve rota yukarıdan aşağıya
ilerler. Reduced motion etkinse rota, detay ve geçerli eylemler hemen
görünür. Sahne terk edildiğinde rota, WAAPI hareketleri, bekleyen işlem ve
eylem zamanlayıcısı iptal edilir.
