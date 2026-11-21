# Motion storyboard

MakeMePulse'ın [Nomadic Tribe vaka çalışması](https://www.makemepulse.com/case-study/nomadic-tribe) sahneleri birbirinden farklı hareketlerle canlandırıyor ve etkileşimi anlatının parçası olarak kullanıyor. Kampüs prototipi bu yaklaşımı kendi çizgisel yerleşkesi, gündüz paleti ve kayıp–bulunan akışıyla yorumluyor. Referansın ana sayfasına çalışma ağından doğrudan erişilemedi. İnceleme, stüdyonun indekslenmiş vaka çalışması üzerinden yapıldı.

| Sahne | Tetikleyici | Hareket / bilgi |
| --- | --- | --- |
| Giriş | İlk açılış, işaretçi ve form odağı | Başlık satırları kontrollü açılır. Yerleşkenin zemin ve işaret katmanları farklı hızlarda hareket eder. Kampüs rotası kısa bir çizimle görünür. |
| Portal | Giriş veya önizlemeye geçiş, sıralama ve detay | 180–360 ms ekran geçişi. FLIP tekniği gerçek DOM satır sırasını Web Animations API ile izler. View Transition destekleniyorsa satır başlığı detay başlığına bağlanır. |
| Eşleştirme | İlan eşleştirmesini açma | Kartlar karşı yönlerden girer. SVG rota bağlantıyı kurar. API skoru ve detaylar görünür, ardından geçerli çift için sahiplik eylemi vurgulanır. |

GSAP Core 3.13.0 yerel dağıtım dosyasıyla kullanılır. Flip ve standart CSSPlugin, katı CSP altında geçici inline stil oluşturduğu için etkinleştirilmedi. Ekran geçişlerinde Web Animations API, başlık paylaşımında View Transitions API kullanılır. Kaydırma kontrolü veya 3B render akışa katkı sağlamadığı için prototipe eklenmedi. Hareket azaltmada bütün içerik anında kullanılabilir.
