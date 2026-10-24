# Kayıp Eşya Eşleştirme Sistemi

Selçuk Üniversitesi Teknoloji Fakültesi **Topluma Hizmet Uygulamaları** dersi için hazırlanmış, web/mobil istemcilerin ortak kullanabileceği REST API başlangıç projesi.

> **Durum: MVP (ilk geliştirme sürümü).** Gerçek kullanıcılara açılmış, kurum tarafından onaylanmış ya da üretim için güvenlik denetiminden geçmiş değildir.

## İlk sürümde neler var?

- Üyelik, Argon2 ile parola özetleme, JWT tabanlı oturum açma.
- Kullanıcının kendi **kayıp** (`LOST`) ve **bulunan** (`FOUND`) eşya kayıtlarını oluşturması, listelemesi, durumunu değiştirmesi.
- Aktif, karşıt türdeki kayıtları kıyaslayan açıklanabilir **kural tabanlı** eşleştirme.
- İlk seviyede veri yalıtımı: başka bir kullanıcının kayıt ayrıntıları ve iletişim bilgileri döndürülmez.
- Alembic veritabanı geçişleri, testler ve GitHub Actions otomatik kontrolü.
- Otomatik Swagger arayüzü (`/docs`).

**Henüz yok:** web/mobil arayüz, fotoğraf yükleme, e-posta doğrulama, güvenli sahiplik iddiası/teslim iş akışı, bildirimler, yönetici paneli, gerçek kullanıcı pilotu, üretim seviyesinde rate limiting/loglama ve KVKK/kurum onay süreçleri. Eşleştirme algoritması *makine öğrenmesi değildir*; benzerlik puanı öneridir, mülkiyet kanıtı değildir.

## Windows / PowerShell'de çalıştırma

Python **3.11 veya üzeri** ve Git kurulu olmalı. Komutları proje klasöründe çalıştırın:

```powershell
py -3 -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install --upgrade pip
pip install -e ".[dev]"
Copy-Item .env.example .env
python -c "import secrets; print(secrets.token_urlsafe(48))"
```

Üretilen rastgele değeri `.env` dosyasındaki `JWT_SECRET=` satırının sonuna yazın. Anahtarı Git'e eklemeyin.

```powershell
alembic upgrade head
python -m uvicorn app.main:app --reload
```

Tarayıcıdan `http://127.0.0.1:8000/docs` adresini açın. Uygulama sadece yerel geliştirme için ayarlıdır.

### API'yi deneme

1. `POST /api/v1/auth/register` ile hesap oluşturun.
2. `POST /api/v1/auth/token` için Swagger'daki **Authorize** düğmesini kullanın. `username` alanına e-posta yazın.
3. `POST /api/v1/reports` ile kayıp eşya oluşturun.
4. Başka bir hesapla bulunan eşya kaydı oluşturun.
5. İlk hesaba dönüp `GET /api/v1/reports/{report_id}/matches` çağrısıyla önerileri görün.

Örnek istekler `docs/API_EXAMPLES.md` dosyasında.

## Testler

```powershell
python -m pytest -q
ruff check app tests
```

## GitHub'a ilk gönderim

Arşivde **yerel Git deposu ve başlangıç commit'i zaten bulunur**. GitHub hesabında boş, **private** bir `kayip-esya-eslestirme` deposu açın; README / .gitignore otomatik oluşturmayı **işaretlemeyin**. Ardından terminalde:

```powershell
git remote add origin https://github.com/KULLANICI_ADIN/kayip-esya-eslestirme.git
git branch -M main
git push -u origin main
```

`KULLANICI_ADIN` kısmını GitHub kullanıcı adınızla değiştirin. İşbirlikçiler için GitHub > Settings > Collaborators menüsünden ekip üyelerini ekleyebilirsiniz. GitHub CLI kullanıyorsanız, oturum açmış durumdayken `gh repo create kayip-esya-eslestirme --private --source=. --remote=origin --push` da kullanılabilir (önce remote eklemeyin).

## Yol haritası ve sorumluluklar

`docs/BACKLOG.md`, `docs/ARCHITECTURE.md` ve `docs/API_EXAMPLES.md` içinde.

## Önemli notlar

- Kurumdan gerekli uygun görüş/izin alınmadan gerçek kişi verileriyle pilot başlatmayın.
- Test için sahte e-posta, örnek veri ve fotoğrafsız kayıt kullanın.
- `.env`, gerçek kullanıcı veritabanı ve hassas bilgiler Git'e gönderilmemeli.
- SQLite geliştirme içindir; pilot/üretimde PostgreSQL, migration gözden geçirme ve erişim denetimi planlanmalıdır.
- Match puanı **sahiplik doğrulaması değildir**. Henüz teslim onay akışı olmadığından gerçek eşya teslimi bu yazılımla yönetilmemeli.
