# Ülkü Ocakları Manisa — Yerel Web Sitesi

ASP.NET Core MVC (.NET 10) ile Ülkü Ocakları Manisa İl Başkanlığı yerel sitesi.

Mimari ve faz planı: [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

## Gereksinimler

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- (İsteğe bağlı) Docker ve Docker Compose — SQL Server + web konteyneri

## Hızlı başlangıç (yerel)

```bash
dotnet restore UlkuOcaklariManisa.sln
dotnet build UlkuOcaklariManisa.sln
dotnet test UlkuOcaklariManisa.sln
dotnet run --project src/UOM.Web/UOM.Web.csproj
```

Tarayıcı: `https://localhost:5001` (geliştirme sertifikası gerekir) veya profilde tanımlı HTTP portu.

Connection string ve diğer gizli değerler repoda tutulmaz. Yerel SQL için User Secrets kullanın:

```bash
dotnet user-secrets init --project src/UOM.Web
dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost,1433;Database=UOM;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;Encrypt=False" --project src/UOM.Web
```

## Veritabanı: migrate ve seed (Faz 1)

### Migration

İlk migration (tüm domain tabloları + Identity):

- `20261118170325_AddIdentityAndOrganizationEntities`

Yerel SQL Server çalışıyorsa:

```bash
export DOTNET_ROOT="$HOME/.dotnet"   # gerekirse
dotnet ef database update \
  --project src/UOM.Infrastructure \
  --startup-project src/UOM.Web
```

Veya uygulamayı `Database:AutoMigrate=true` ile başlatın (Docker profili bunu kullanır).

### Seed

Seed, migration sonrası `DatabaseSeeder` ile çalışır (`DatabaseInitializer.MigrateAndSeedAsync`).

| Veri | Açıklama |
|------|----------|
| Roller | `SuperAdmin`, `ProvinceAdmin`, `Editor`, `CampusEditor` |
| 17 ilçe | `IsActive=false`, diğer alanlar boş |
| Statik sayfalar | `hakkimizda`, `kvkk-aydinlatma-metni`, `cerez-politikasi`, `kullanim-kosullari` — gövde `TODO(spec): İl başkanlığından alınacak aydınlatma ve yasal metin.`, `Draft` |
| Rehber | Her `GuideCategory` için bir boş taslak |
| SiteSettings | Tek boş satır |

**SuperAdmin** yalnızca ortam değişkenleri verildiğinde oluşturulur:

| Değişken | Açıklama |
|----------|----------|
| `SEED_ADMIN_EMAIL` | İlk SuperAdmin e-postası |
| `SEED_ADMIN_PASSWORD` | Geçici şifre (min 12 karakter, Identity kuralları) |

Kullanıcı `MustChangePassword=true` ile oluşturulur (Faz 2 admin girişinde zorunlu şifre değişimi).

**Teşkilat parent hesabı** admin hesabından ayrıdır. Sağ üstteki “Yönetici girişi” `/teskilat-alani/giris` ekranını açar; `/yonetim` değildir. Giriş adı yalnız ilçe adıdır. Parent `Yunusemre`, diğer hesaplar haritadaki kendi ilçe adıdır. `TESKILAT_PARENT_PASSWORD` süreç ortamında doluysa Yunusemre hesabı vardır ve şifresi bu değere uyar. Hesap daha önce oluşmuşsa şifre bu değerle güncellenir; eski uzun ad `Yunusemre` olur. Değişken yoksa mevcut şifre silinmez; hesap hiç yoksa açılmaz. Giriş sayfası durur. Şifre repoya, appsettings’e veya migration’a yazılmaz. Docker’da değişkeni `docker/.env` içine koyun; `docker-compose.yml` `environment` bloğuna boş `${TESKILAT_PARENT_PASSWORD:-}` eklemeyin.

Haritadaki ilçelerden Yunusemre dışındakiler child hesap olarak, kapalı ve şifresiz durur. Parent bu hesapları `/teskilat-alani/hesaplar` ekranından açar ve kapatır. Açarken yazdığı şifre yalnız hash olarak saklanır. Child oturumu bu ekranı görmez.

İlçe hesapları arasında her yön ayrı bir izin satırıdır ve ilk kurulumda açıktır. Parent bunları ve ilçeler arası anahtarı `/teskilat-alani/izinler` ekranından değiştirir. Anahtar child’tan child’a gönderimi topluca kapatır. Merkez teşkilatın gönderimi anahtardan ve satırlardan etkilenmez. Child bu ekranı görmez.

Yazışma `/teskilat-alani/yazismalar` altındadır. Child yalnız gönderebildiği teşkilata yazar ve yalnız kendi yazışmasını görür. Parent her teşkilata yazar ve bütün yazışmaları okur.

Görev `/teskilat-alani/gorevler` altındadır. Parent bir ilçe teşkilatına başlık ve metinle görev verir ve hepsini görür. Child yalnız kendisine verilen görevi görür.

Yunusemre `/teskilat-alani/merkez` ekranında kendi kartını, her bitmemiş görev için ilçe kartına inen kabloyu ve katalogdaki Manisa ilçe kartlarını görür. Kablo rengi ilerlemedir: gri Verildi, turuncu Sürüyor. Kablo yazısı görev adıdır. Bir ilçede birden fazla kablo olabilir. Parent ilerlemeyi `/teskilat-alani/gorevler` ekranından değiştirir. Görev Bitti olunca kablosu panodan iner; yazışması silinmez, ilçe adı ve görev adıyla `/teskilat-alani/arsiv` satırına kaydedilir. İletisi olmayan biten görev de satır olarak durur. Arşiv salt okunurdur. Verildi ve Sürüyor panoda ve ilçe sayfasında kalır. Logo yerinde teşkilat adının ilk iki harfi Türkçe büyük harfle durur. Katalog kartının herhangi bir yerine, üç seçenek dışında, tıklamak `/teskilat-alani/ilce/{slug}` sayfasını açar. Kartın üzerine gelince menü kartın içinde açılır. Kart ve menü arka planı yarı saydam olur. Seçeneğin üzerine gelince o seçenek opak olur. Karttan çıkınca menü kapanır. Sayfada bitmemiş görev varsa sabit kart ve sohbeti üstte durur. Bitmemiş görev yoksa boş görev bloğu durmaz, yalnız o ilçenin arşiv kartları durur. Arşiv kartı aynı sayfada salt okunur, kaydırılan yazışmayı açar; diğer kartlar altında kalır. Gönderim mevcut yazışma kapısını kullanır. Görev ekle ve Düzenle kartta işlem yapmaz; kendi sayfalarını açar. Görev ekle o ilçeye başlık ve metinle bir görev ekler, var olan görevleri değiştirmez. Düzenle yalnız şifre sorar; şifre kapalı hesabı da açar. Başkan, adres ve telefon yoktur. Sil sayfa açmaz. Onay penceresi hesabı kapatır, vazgeçmek bir şey yapmaz. İlçe ve kart durur. Yunusemre kartında hesap olmadığı için menü yoktur. Hesap, izin, yazışma ve görev kendi ekranlarında durur. Child bu ekranı, menüyü, ilçe sayfasını ve başka ilçenin arşivini açamaz.

Docker örneği (`docker/.env`):

```env
MSSQL_SA_PASSWORD=YourStrong!Passw0rd
SEED_ADMIN_EMAIL=admin@ulkuocaklari.local
SEED_ADMIN_PASSWORD=ChangeMe!SecurePass12
```

Yerel `dotnet run` için:

```bash
export SEED_ADMIN_EMAIL=admin@ulkuocaklari.local
export SEED_ADMIN_PASSWORD='ChangeMe!SecurePass12'
export Database__AutoMigrate=true
dotnet run --project src/UOM.Web/UOM.Web.csproj
```

## Docker Compose

`docker/docker-compose.yml` içindeki `env_file` ve `${...}` değişkenleri **`docker/` klasörüne** göre çözülür. `docker/.env` oluşturup varsayılan geliştirme SuperAdmin tohumunu kullanmak için (örnek parolalar yalnızca yerel geliştirme içindir):

```bash
cd docker
cp .env.example .env
docker compose up --build
```

Depo kökünden çalıştırmak isterseniz proje dizini ve env dosyasını açıkça verin; aksi halde `SEED_ADMIN_*` konteynere gelmez ve `/admin` girişi başarısız olur:

```bash
cp docker/.env.example docker/.env
docker compose --project-directory docker -f docker/docker-compose.yml --env-file docker/.env up --build
```

İlk çalıştırmada volume daha önce **SEED** olmadan migrate edildiyse SuperAdmin oluşmamış olabilir; bir kez `down -v` ile sıfırlayın veya kullanıcıyı elle ekleyin. Yönetim: `http://localhost:8081/yonetim` — `docker/.env.example` içindeki geliştirme e-posta/şifre (girişten sonra şifre değişimi zorunlu).

`web` konteyneri SQL Server **sağlıklı** olana kadar bekler (`depends_on: service_healthy`). İlk migrate, SQL henüz hazır değilken veya `UOM` veritabanı zaten varken oluşan kısa süreli **SQL 1801** yarışına karşı uygulama tarafında geri denemeli migrate yapar.

Eski bir volume yarım migrate / tutarsız durumda kaldıysa ve `web` yine de çöküyorsa, bir kez volume’u sıfırlayın (yerel veri silinir):

```bash
cd docker && docker compose down -v && docker compose up --build
# veya repo kökünden:
docker compose --project-directory docker -f docker/docker-compose.yml down -v
docker compose --project-directory docker -f docker/docker-compose.yml --env-file docker/.env up --build
```

**ImageSharp (görsel işleme):** NuGet denetimi açıkken Release derlemesi paket güvenlik uyarılarını hata sayar. Şu an `SixLabors.ImageSharp` **3.1.12** kullanılıyor; güvenlik yamaları **3.2.0+** ile gelir ve doğrudan referans için ücretsiz [Six Labors Community](https://licensing.sixlabors.com) build lisansı gerekir (`UOM.Infrastructure`, `UOM.Application.Tests` assembly adları). İleride `sixlabors.lic` köke eklenip sürüm 3.2.0’a çıkıldığında `Directory.Build.props` içindeki geçici `NuGetAuditSuppress` satırları kaldırılmalıdır.

- Web: http://localhost:8081 (konteynerin içinde uygulama 8080'de çalışır; compose `8081:8080` olarak yayınlar)
- Sağlık: konteyner içinden `http://127.0.0.1:8080/health` (loopback). Makineden yayınlanan porta (`localhost:8081`) erişirken `X-Health-Key` başlığı gerekir; değer `HEALTH_ACCESS_KEY` / `Health:AccessKey`. SQL bağlıysa `sqlserver` kontrolü sağlıklı; bağlantı yoksa *Degraded* (yine **200**)
- SQL Server: `localhost:1433` (geliştirme parolası `docker/.env.example` içinde)
- Yüklenen dosyalar `uom-uploads` volume’unda (`/app/wwwroot/uploads`)
- Yerel Docker profili `Database__AutoMigrate=true` ile açılışta migrate + seed yapar. Production’da bu kapalı kalır; migration için `--migrate` kullanın

### Docker sorun giderme

`failed to resolve source metadata for docker.io/docker/dockerfile:1: context deadline exceeded` gibi bir hata görürseniz: bu repodaki `docker/Dockerfile` dosyasında `# syntax=docker/dockerfile:1` satırı **kaldırılmıştır** (standart Dockerfile sözdizimi yeterli; Docker Hub’dan ek front-end çekilmez). Image’ler yine **MCR** üzerinden gelir (`mcr.microsoft.com/dotnet/...`). Hata sürerse VPN, kurumsal güvenlik duvarı veya proxy’nin Docker Hub / registry erişimini kontrol edin.

## Çözüm yapısı

```
src/
  UOM.Domain/           # Entity'ler, enum'lar (paket bağımlılığı yok)
  UOM.Application/      # Kurallar, arayüzler (IClock, yayın kuralları)
  UOM.Infrastructure/   # EF Core, Identity, seed, migrations
  UOM.Web/              # ASP.NET Core MVC
tests/
  UOM.Application.Tests/
  UOM.Web.IntegrationTests/
docker/
  docker-compose.yml
  Dockerfile
```

## Public site (Faz 3)

Yayında içerik: `Published` ve `PublishedAtUtc <= now`. Taslaklar public’te **404**.

| URL | Açıklama |
|-----|----------|
| `/` | Ana sayfa (ViewComponent bölümleri) |
| `/haberler`, `/haberler/{slug}` | Haber listesi ve detay |
| `/etkinlikler`, `/etkinlikler/{slug}` | Etkinlikler, 5 CTA tipi, `.ics` |
| `/etkinlikler/takvim.ics` | Yaklaşan etkinlik iCal feed |
| `/iletisim` | İletişim formu (KVKK, honeypot, opsiyonel Turnstile) |
| `/{slug}` | Yayınlanmış statik sayfalar (`ShowInFooter` footer’da) |
| `/cbu` | CBÜ Hub (rehber, duyuru, kaynak özetleri, kampüs haritası) |
| `/cbu/rehber` | Öğrenci rehberi |
| `/cbu/kaynaklar` | Kaynak arşivi (`/cbu/kaynaklar/{id}/indir` sayaç artırır) |
| `/duyurular` | Burs / staj / sınav duyuruları (süresi geçenler listede yok) |

## Yönetim paneli (Faz 2)

- URL: **`/yonetim`** (giriş: `/yonetim/hesap/giris`)
- Zorunlu **TOTP 2FA** (Authenticator), ilk girişte şifre değişimi (`MustChangePassword`)
- İsteğe bağlı test kullanıcıları (migrate/seed sonrası):

| Değişken | Rol |
|----------|-----|
| `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD` | SuperAdmin |
| `SEED_PROVINCE_ADMIN_EMAIL` / `SEED_PROVINCE_ADMIN_PASSWORD` | ProvinceAdmin |
| `SEED_EDITOR_EMAIL` / `SEED_EDITOR_PASSWORD` | Editor |

Örnek yerel akış:

```bash
export ConnectionStrings__Default="Server=localhost,1433;Database=UOM;..."
export Database__AutoMigrate=true
export SEED_ADMIN_EMAIL=admin@ulkuocaklari.local
export SEED_ADMIN_PASSWORD='ChangeMe!SecurePass12'
export SEED_EDITOR_EMAIL=editor@ulkuocaklari.local
export SEED_EDITOR_PASSWORD='ChangeMe!SecurePass12'
dotnet run --project src/UOM.Web/UOM.Web.csproj
```

1. `https://localhost:5001/yonetim/hesap/giris` — SuperAdmin veya Editor ile giriş  
2. Şifre değiştir → Authenticator ile 2FA kur  
3. `/yonetim/haberler` — Editor: kaydet → **Onaya gönder**; ProvinceAdmin/SuperAdmin: **Yayınla** (Editor’da Yayınla düğmesi yok / policy 403)

Migration (Faz 2): `AddContentApprovalRejectionNotes`

## Google Haritalar

İlçe, kampüs, mekan ve il merkezi konumu haritadan seçilir; enlem ve boylam yine kayıtlarda durur. Teşkilat, ilçe, kampüs, etkinlik, iletişim ve “Ocağa uğra” haritaları da Google Maps kullanır. Sayfa başına tek harita yüklenir. Konum tıklayarak pinlenir; Places veya Geocoder çağrısı yoktur.

Anahtar repoya yazılmaz. Boşsa sayfa çökmez, haritanın yerinde kısa bir Türkçe uyarı görünür.

Yerel `dotnet run`:

```bash
dotnet user-secrets set "GoogleMaps:ApiKey" "ANAHTAR" --project src/UOM.Web
```

veya aynı süreçte:

```bash
export GOOGLE_MAPS_API_KEY="ANAHTAR"
```

Docker: `docker/.env.example` dosyasını `docker/.env` olarak kopyalayıp anahtarı ekleyin. Değer tırnaksız yazılır. `env_file` bu satırı web konteynerine `GOOGLE_MAPS_API_KEY` olarak geçirir; uygulama boş `GoogleMaps:ApiKey` yerine bu ortam değişkenini okur. Anahtar imaja yazılmaz, süreç ortamından gelir. Satır yorumda veya boşsa harita açılmaz, Türkçe uyarı kalır.

```env
GOOGLE_MAPS_API_KEY=ANAHTAR
```

Google Cloud’da anahtarı sitenin HTTP referrer’ı ile kısıtlayın. Yalnızca Maps JavaScript API yeterlidir.

## Ana sayfa ve Genel Merkez

Haber (5 kart), yaklaşan etkinlik (3), kahraman alandaki etkinlik ve “Genel Merkez’den” şeridi (4) önce panelde yayınlanan kayıtları gösterir. Slot eksikse `https://ulkuocaklari.org.tr` ve `https://ulkuocaklari.gov.tr` yoklanır. Resmi RSS/Atom varsa o kullanılır; yoksa `/blog` liste sayfasından başlık, tarih, görsel ve kısa özet alınır. Tam metin kopyalanmaz. Bağlantı “Ana sitede oku” olur. Başarılı sonuç yaklaşık 30 dakika bellekte tutulur. Ana site kapalıysa yalnızca yerel kayıtlar görünür.

`/genel-merkez` yalnızca Genel Merkez bağlantıları, OCAK TV videoları ve bu listeden gelen kayıtları gösterir. Manisa haberleri, etkinlikleri ve il videoları o sayfaya karışmaz.

## Faz durumu

- [x] Faz 0 — İskelet, Serilog, `/health`, Docker
- [x] Faz 1 — Domain, EF Core, global soft-delete, audit alanları, seed, SQL health
- [x] Faz 2 — `/yonetim` Identity+2FA, policy’ler, haber/etkinlik/mekan/site/medya CRUD, onay akışı, önizleme, audit log
- [x] Faz 3 — Public çekirdek sayfalar (layout, ana sayfa, haber/etkinlik, iletişim, statik slug, 404/500)
- [x] Faz 4 — CBÜ katmanı: Hub, rehber/kaynak/duyuru public + admin (`CanWriteCampusContent`), kampüs haritası (Google Maps)
- [x] Faz 5 — Genel Merkez + teşkilat: alıntı bandı, `/genel-merkez`, `/teskilat`, Google Maps, lite YouTube, admin CRUD (`CanManageParentLayer`)
- [x] Faz 6 — SEO, arama, sitemap/RSS, output cache
- [x] Faz 7 — Güvenlik başlıkları, CSP, rate limit, KVKK saklama işi, veri talebi aracı, `--migrate`, Docker volume

## Yayına hazırlık (Faz 7)

### Güvenlik başlıkları

Her HTML yanıtında `Content-Security-Policy` (nonce’lu `script-src`; `style-src` içinde `unsafe-inline` yalnızca stil öznitelikleri ve Google Haritalar’ın eklediği stiller için), `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy` ve `X-Frame-Options` vardır. `Strict-Transport-Security` yalnızca production ve HTTPS’te eklenir. Harita, `maps.googleapis.com` üzerindeki Maps JavaScript API ile açılır (`v=weekly`, `loading=async`). Bu yükleyici `unsafe-eval` istemez; politika `unsafe-eval` eklemez. Karo istekleri `*.google.com` (mt0, khms0, maps) ve `*.googleusercontent.com` üzerinden gider; bunlar `img-src` ve `connect-src` içindedir. Anahtar yoksa harita kutusu yerine Türkçe uyarı gösterilir. Ayrıntı `src/UOM.Web/Security/CspPolicy.cs` içindedir. `/uploads` yalnızca bilinen uzantıları (`webp`, `jpg`, `png`, `gif`, `pdf`, `docx`, `pptx`, `xlsx`, `zip`) ve `nosniff` ile verir.

`/health` yalnızca loopback’ten veya `X-Health-Key` başlığı `Health:AccessKey` ile eşleşirse açılır.

### KVKK

- İletişim kaydının `DeleteAfterUtc` değeri `Kvkk:ContactRetentionDays` (varsayılan 180) ile hesaplanır.
- Etkinlik ilgi kaydı, etkinlik bitişinden `Kvkk:EventInterestRetentionDaysAfterEvent` gün sonra (bitiş yoksa başlangıç) silinir.
- `KvkkRetentionHostedService` her gece 03:00 `Europe/Istanbul` saatinde süresi dolan satırları **kalıcı** siler.
- Yönetim: `/yonetim/kvkk-talepleri` (ProvinceAdmin / SuperAdmin). E-posta ile arar, eşleşen iletişim ve etkinlik ilgi kayıtlarını siler. Denetim kaydına e-posta yazılmaz.
- Aydınlatma metni yer tutucudur. `// TODO(spec):` — veri sorumlusu unvanı ve metin hukuk biriminden gelene kadar gerçek metin yoktur.
- `// TODO(spec):` SMTP sağlayıcısı bilinmiyor. `Email:Enabled` false kalır; host uydurulmaz.

### Migration (`--migrate`)

Production’da açılışta migration çalışmaz (`Database:AutoMigrate` false). Ayrı komut migrate eder, mevcut seed’i çalıştırır ve süreçten çıkar:

```bash
dotnet publish src/UOM.Web/UOM.Web.csproj -c Release -o ./publish
cd publish
# ConnectionStrings__Default ortam değişkeni veya ortamın kendi ayarı
dotnet UOM.Web.dll --migrate
dotnet UOM.Web.dll
```

Docker imajında aynı argüman geçerlidir (`ENTRYPOINT` `dotnet UOM.Web.dll`):

```bash
docker compose --project-directory docker -f docker/docker-compose.yml run --rm -e Database__AutoMigrate=false web --migrate
```

### IIS

`dotnet publish -c Release` çıktısındaki `web.config` ve uygulama klasörü site kökü olarak yeterlidir. İstekler ASP.NET Core modülünden geçer; güvenlik başlıkları uygulama middleware’indedir.

## TODO(spec)

Kurumsal kimlik, logo, domain, KVKK aydınlatma metni, SMTP sağlayıcısı ve içerikler için bkz. [`docs/ISTENECEK-VERILER.md`](docs/ISTENECEK-VERILER.md). Gerçek yasal metin ve SMTP sunucusu yazılmamıştır.