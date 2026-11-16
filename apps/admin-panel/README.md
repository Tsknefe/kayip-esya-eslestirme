# Kayıp Eşya — Çalışan Yönetim Paneli (Adım 28.6)

Bu klasör gerçek API'ye bağlanan **bağımsız admin web arayüzü** içerir.
Frontend ekip üyesinin React/Flutter dosyalarına müdahale etmez. Sadece HTML,
CSS ve JavaScript kullanır; Node.js ve npm kurulumu gerektirmez.

## Yerel güvenli demo

Windows PowerShell, Python 3 ve .NET 10 SDK gerekir.
API için `127.0.0.1:5080`, panel için `127.0.0.1:5173` portları boş olmalı.
Açık geliştirme API'si varsa önceden `Ctrl+C` ile durdur.

~~~powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
git pull origin feature/ownership-verification
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\apps\admin-panel\Run-LocalDemo.ps1 -RepoRoot (Get-Location).Path
~~~

Başlatıcı önce derleme yapar. Daha sonra yalnızca rastgele geçici SQLite
veritabanında yönetici, kaybeden ve bulan test kullanıcılarını oluşturur.
Kayıp/bulunan eşya ilanları, örnek sahiplik talebi ve şikâyet kaydı ekler.
Sunucular yerel 127.0.0.1 adresinde çalışır; gerçek PostgreSQL ve fotoğraflara
dokunulmaz.

Başlatıcı tarayıcıda `http://127.0.0.1:5173` adresini açar ve PowerShell'de
**sadece bu test oturumu için** e-posta/şifre gösterir. Bu bilgileri giriş
ekranına yaz. PowerShell penceresini açık tut; demo bittikten sonra aynı
pencerede ENTER'a basınca sunucular kapatılıp geçici test verileri silinir.

**Demo şifresini içeren ekran görüntüsü paylaşma.**

## Yönetici ekranları

| Ekran | İşlev |
| --- | --- |
| Genel bakış | Sekiz canlı istatistik kartı |
| Eşya ilanları | Durum/tür/görünürlük filtreleri, gizleme ve geri açma |
| Sahiplik talepleri | Durum filtreli talep listesi |
| Moderasyon | Şikâyet kuyruğu, inceleme, karar, Escalated dosyadan gizleme |
| Kullanıcılar | Rol listesi ve başlangıç yöneticisi için rol atama |
| Denetim kayıtları | Rol ve ilan görünürlüğü işlem geçmişi |

Moderatörün bir ilanı gizlemesi için önce o ilana bağlı bir şikâyetin
`Escalated` durumuna getirilmesi ve gizlemede gerekçenin verilmesi gerekir.
Geri açma için Administrator yetkisi ve gerekçe gerekir. Paneldeki görünürlük
ve rol kontrolleri UX amaçlıdır; her API çağrısında sunucu erişim iznini
yeniden kontrol eder.

## Güvenlik ve teknik notlar

- JWT yalnızca sekmenin JavaScript belleğinde tutulur. `localStorage`,
  `sessionStorage`, URL parametreleri veya kod içine yazılmaz.
  Sayfa yenilendiğinde tekrar giriş gerekir.
- Sunucudan gelen metinler HTML olarak değil DOM `textContent` ile gösterilir.
- Browser CORS yalnızca demo origin'i için açıkça yapılandırılır.
- `401`, `403`, `409` ve `429` yanıtları kullanıcıya ayrı açıklanır.
- Bu panelin görsel kodu tamamlandı; gerçek browser üzerinde otomatik E2E
  testleri henüz yapılmadı. Kullanıma alma öncesi HTTPS, 2FA, kurumsal yetki
  alanları, oturum yenileme ve gizlilik kontrolleri gerekecek.
- Kullanıcıya ait özel fotoğraf panel üzerinden görüntülenmez; yönetici
  paneli bir sahiplik doğrulaması veya teslim yetkilendirmesi değildir.

## Önerilen manuel test

1. Demo e-posta/şifresiyle giriş yap, sekiz istatistiğin göründüğünü doğrula.
2. İlan listesinde kayıp ve bulunan kayıtlarını, filtreleri kontrol et.
3. Moderasyon kuyruğundaki bekleyen şikâyeti açıp `Escalated` kararı ver.
4. Escalated dosya üzerinden ilanı gizle ve liste filtresinde doğrula.
5. Admin yetkisiyle gizli ilanı geri aç; denetim geçmişinde iki geçişi gör.
6. Kullanıcılar sayfasında demo hesaplarından birinin rolünü değiştir.
7. Çıkış yap ve PowerShell'e dönüp ENTER ile demoyu kapat.

## Adım 28.7: Otomatik gerçek tarayıcı testleri

Manuel tarayıcı doğrulamalarının yanında gerçek Google Chrome'u headless
olarak açan **10 senaryolu** Python Playwright + unittest paketi vardır.
Testler hafızada çalışan sahte bir API ve rastgele yerel port kullanır.
Gerçek demo oturumu ve **PostgreSQL** veritabanı kullanılmaz.

Bir kere, kullandığın Python ortamına yükle (tercihen ayrı sanal ortam):

~~~powershell
python -m pip install playwright
~~~

Chrome bilgisayarda kurulu olduğu için test kodu `channel="chrome"` ile
mevcut Chrome'u kullanır; ayrıca Chromium indirme adımı gerekmez.

~~~powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\browser\Run-AdminBrowserE2E.ps1 -RepoRoot (Get-Location).Path
~~~

Senaryolar: yönetici girişi; oturumun kalıcı saklanmaması; Staff/Moderator/User
yetkileri; rol değişikliği ve denetimi; moderasyon ve gizleme/geri açma;
anlık yetki iptali; 409 çakışma; hızlı sayfa geçişi; HTML enjeksiyonuna
karşı metin görüntüleme; klavye/mobil menü; 429 ve 500 hata mesajları.

**Önemli:** Test kodları eklendi ancak kullanıcının bilgisayarında henüz
çalıştırılmadı. Geçerli bir çalıştırma sonucu olmadan başarılı sayılmamalıdır.
Bu paket tam bir WCAG/axe erişilebilirlik veya gerçek PostgreSQL
migration testinin yerini almaz.

## Sorun giderme

Portlar doluysa başlatıcıya `-ApiPort 5099 -UiPort 5180` ekleyebilirsin;
giriş ekranında API adresini `http://127.0.0.1:5099` olarak güncelle.
Python bulunamazsa `python --version` kontrol et.

Frontend ekibine ayrıca `docs/admin-panel/admin-api.ts` ve
`docs/admin-panel/README.md` verilebilir. Bunlar kalıcı frontend için
tipli API istemcisi ve yetki sözleşmesidir.
