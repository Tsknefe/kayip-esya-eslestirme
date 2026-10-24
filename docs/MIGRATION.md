# Python -> C# aynı Git deposunda güvenli geçiş

Bu değişiklik aynı GitHub reposuna **normal bir commit** olarak gönderilir; reponun silinmesi veya `git push --force` gerekmez.

## Windows CMD (repo kökünde)

```cmd
cd /d C:\Users\TR\Desktop\kayip-esya-eslestirme
git status
git remote -v
```

1. Önce mevcut klasörü dosya yöneticisinden başka yere yedekle. `git` klasörünü **koru**.
2. Eski `app`, `alembic`, `tests`, `docs` klasörleri ile `pyproject.toml`, `alembic.ini`, `.env.example`, eski `.github/workflows/backend.yml` dosyasını kaldır. Yerel `.env`, `data` gibi özel verileri arşive ekleme; gerekmiyorsa yedekleyip proje klasöründen ayır.
3. Bu arşivin içindeki tüm C# dosyalarını repo köküne çıkart (ZIP'nin üst klasörünü değil, **içeriğini**). `.github` klasörünü de kopyala.
4. Önce `dotnet restore .\KayipEsya.slnx`, `dotnet build .\KayipEsya.slnx`, ardından `dotnet test .\KayipEsya.slnx` çalıştır. Bu aşamada NuGet için internet gerekir.
5. Hata yoksa:

```cmd
git status
git add -A
git commit -m "refactor: migrate backend to ASP.NET Core 10"
git push origin main
```

`git status` çıktısında şifreler, gerçek kullanıcı verisi veya `*.db` görünüyorsa **commit yapma**. `.gitignore` bunları dışlar. C# API'nin SQLite dosyası, önceki Python veritabanıyla otomatik uyumlu değildir; örnek veriyle yeni başlangıç yapılır.
