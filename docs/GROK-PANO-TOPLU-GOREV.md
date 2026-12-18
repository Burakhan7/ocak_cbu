# Görev: "Pano" ve "Toplu görev" sayfalarını yeniden tasarla

Sen bu repoda çalışan bir ön yüz geliştiricisi ve ürün tasarımcısısın. Teşkilat alanındaki iki sayfa, **Pano** (`/teskilat-alani/merkez`) ve **Toplu görev** (`/teskilat-alani/gorevler`), açılan pencereleriyle birlikte yeniden tasarlanacak. Amaç, aynı alandaki **harita** (`/teskilat-alani`) ve **Arşiv** (`/teskilat-alani/arsiv`) sayfalarının bıraktığı etkiyi bu iki sayfada da yakalamak. Şu an düz form ve liste gibi duruyorlar, görsel olarak da kullanım olarak da zayıflar.

Kod yazmadan önce bu belgenin tamamını oku. Ardından 1. bölümdeki dosyaları ve dört sayfanın şu anki halini incele.

---

## 0. Çalışma ortamı

- **Yığın:** ASP.NET Core MVC (Razor, `Layout = null` sayfalar), Bootstrap 5, sade CSS ve framework'süz JS. React, Tailwind, yeni bir npm paketi veya yeni bir CDN ekleme.
- **Dil:** Kullanıcıya görünen her metin Türkçe. Sınıf, değişken ve dosya adları İngilizce ya da mevcut adlandırmaya uygun.
- **Çalıştırma:**
  - `cd docker`, sonra `docker compose up -d --build web`. Site `http://localhost:8080` adresinde açılır.
  - Kod değişince `--build` şart, yoksa eski kod görünür.
  - Giriş: kullanıcı adı `Yunusemre`; şifre `docker/.env` içindeki `TESKILAT_PARENT_PASSWORD`. Şifreyi hiçbir dosyaya ya da çıktıya yazma.
- **Testler:** `dotnet test tests/UOM.Web.IntegrationTests --filter "FullyQualifiedName~Teskilat"`. İş bitince hepsi geçmeli.
- **Genel proje kuralları:** `docs/ARCHITECTURE.md`. Harita bileşeninin nasıl çalıştığı: `docs/DEVIR-HARITA.md`.

---

## 1. Kapsam

| Sayfa / parça | Dosyalar |
|---|---|
| **Pano** | `src/UOM.Web/Views/TeskilatArea/ParentScreen.cshtml`, `wwwroot/css/teskilat-pano.css`, `wwwroot/js/teskilat-pool.js` (kablolar, sürükleme), `wwwroot/js/teskilat-pano.js` (son tarih şeridi) |
| **Görev penceresi** (popup) | Markup: `ParentScreen.cshtml` ve `AreaMap.cshtml` içindeki `#teskilat-dialog`. Stil: `site.css` → `.teskilat-dialog…`. Davranış: `wwwroot/js/teskilat-dialog.js` |
| **Toplu görev** | `Views/TeskilatArea/Tasks.cshtml`. Şu an kendi CSS'i yok; `wwwroot/css/teskilat-gorev.css` adıyla yeni bir dosya aç |
| **Görev detayı** (Toplu görev listesinden açılır) | `Views/TeskilatArea/TaskDetail.cshtml` |
| **İlçeye görev ekle / Düzenle** (Pano'daki ilçe kartından açılır) | `Views/TeskilatArea/AddDistrictTask.cshtml`, `EditDistrict.cshtml`. Yalnızca aynı görsel dile uyarla, akışı değiştirme |
| **Üst menü** (bütün sayfalarda ortak) | `Views/TeskilatArea/_Topbar.cshtml` ve `site.css` → `.teskilat-board__topbar`, `.teskilat-board__nav`. Yalnızca 4.4'teki mobil sorunu düzelt |

**Dokunma:** `teskilat-map-25d.js` / `.css` (harita), `teskilat-archive.css` / `.js` ve `Archive.cshtml` (Arşiv), `img/map/`, harita sayfasının yerleşimi.

**Dikkat, ortak parça:** Görev penceresi harita sayfasında da açılıyor. Penceredeki değişiklik iki sayfada birden görünür; bu istenen bir durum. Harita sayfasında pencereyi ayrıca aç ve bozulmadığını doğrula.

---

## 2. Referans: harita ve Arşiv neden iyi duruyor

İkisi de ekranı sıradan bir arayüz gibi değil, **elle tutulur bir nesne** gibi kuruyor. Bu iki sayfa da aynı dili konuşmalı. Kopyalamak yok, aynı aileden olmak var.

**Harita**
- **Diorama hissi:** sıcak krem zemin `#f3eee4`, üstünde ince izometrik ızgara (`site.css` → `body.teskilat-board--map .teskilat-board__shell > .teskilat-map`).
- **Kartlar:** krem `#fffaf2`, altın çerçeve `#e3cfa6`, vurgu `#b8893f` / `#e8c27a`, yumuşak gölge `0 6px 16px rgba(28,24,20,.12)`.
- **Bağlantı:** kartlar ilçeye ince altın bir çizgiyle bağlı. Üzerine gelince ilçe havalanıyor, kart vurgulanıyor.
- **Hareket:** ölçülü ve fiziksel (kalkış, hafif sarsıntı). "Hareketi azalt" ayarında kapanıyor.

**Arşiv**
- **Teknik çizim dili:** mürekkep `#1e2022`, 1.5 px düz ve kesik çizgiler, kâğıt `#f7f7f7` / `#fffefa`.
- **Fontlar:** başlıklarda **Lora**, tarih, sayı ve etiketlerde **IBM Plex Mono**. Google Fonts'tan yükleniyor, CSP buna izin veriyor (`Archive.cshtml` içindeki `<link>`'e bak).
- **Nesne metaforu:** raf, kutu, dosya, kâğıt. Kutunun üzerine gelince kâğıtlar sırayla yükseliyor, diğer kutular soluklaşıyor.
- **Pencere:** `<dialog>` ve kâğıt kartlar (köşesi kıvrık).

**Ortak noktaları:** sıcak kâğıt tonları, ince çizgi, az ama anlamlı renk, fiziksel mikro etkileşim, serif başlık. Sade, ama yavan değil.

---

## 3. Şu anki sorunlar

**Pano**
- Hub kartı ("YU Yunusemre · Merkez Üs · Aktif · 9 Görev") ile renk açıklaması ("● Sürüyor ● Verildi") üst üste biniyor; açıklama, başlığın üstüne taşıyor.
- Görev hapları beyaz düz kapsüller. Görev adı çok erken kesiliyor ("gölmar…", "Son tarih de…"). Son tarih ve "Gecikti" bilgisi hiç görünmüyor.
- Kablolar soluk kesik çizgiler; anlam taşımıyor.
- "İlçeler" ızgarası tablo gibi; başlık sıradan bir `h2`.
- Görev ekle / Düzenle menüsü fareyle üzerine gelince ilçe kartının üstünü kapatıyor, ilçe adına tıklanamıyor. Dokunmatik ekranda bu menüye ulaşmak belirsiz.
- Ekrandan hiçbir özet okunmuyor: kaç görev sürüyor, kaçı gecikti, kaçı askıda.

**Görev penceresi**
- "Görevi bitir ve kaydet", "Görevi askıya al" ve "Görevi sil" eşit ağırlıkta, düz ve yan yana. Geri alınamayan "sil" işlemi diğerlerinden ayrışmıyor.
- Onay için tarayıcının `window.confirm` kutusu kullanılıyor (`teskilat-dialog.js`, `postAction` öncesi).
- "Son tarih yok" satırı ve "Bu görevde ileti yok." başıboş duruyor.
- Yazma kutusunun kalın siyah bir çerçevesi var; ses ve dosya düğmeleri etiketsiz.
- Pencere 75vw × 75vh. İletisi olmayan bir görevde koca bir boş alan kalıyor.

**Toplu görev**
- 16 ilçe alt alta onay kutusu, sayfa çok uzun (1600×900'de ~2750 px).
- Yazım formu ile görev listesi aynı sıkıcı kartlarda.
- Liste satırları mavi altı çizili bağlantı + "İlerleme [select] [Kaydet]". Durum renk ve hiyerarşi olarak görünmüyor; biten görevler aktiflerle karışık. Son tarih ve gecikme yok, filtre ve arama yok.
- Görev detayı (`/gorevler/{id}`) çıplak metin.

**Mobil (390 px)**
- Üst menüde yalnızca "Teşkilat alanı", "Hesaplar ve izinler" ve "Çıkış yap" görünüyor. **Pano, Toplu görev ve Arşiv bağlantıları kayboluyor.** `.teskilat-board__nav` sıkışıp genişliği sıfıra iniyor.

---

## 4. Hedef tasarım

**Ortak dil: "Teşkilat masası".** Harita diorama, Arşiv arşiv odası. Pano bunlara göre **harekât panosu**, Toplu görev de **görev emri masası** olsun: kâğıt, mühür, etiket ve bağlantı metaforları.

**Tasarım belirteçleri.** İki sayfada da kullanılacak; CSS değişkeni olarak tanımla:

| Ad | Değer | Kullanım |
|---|---|---|
| zemin | `#f3eee4` + haritadaki ızgara deseni, çok silik | Sayfa arka planı |
| kâğıt | `#fffaf2` | Kartlar |
| mürekkep | `#1e2022` | Ana metin, ince çizgiler |
| ikincil metin | `#625a50` | Açıklama |
| altın | `#e8c27a`; koyu `#b8893f`; çerçeve `#e3cfa6` | Vurgu, odak |
| toprak | Mevcut birincil düğme rengi (`site.css` → `body.teskilat-board .btn-primary`) | Birincil eylem |
| Verildi | `#5b6270` | Durum |
| Sürüyor | `#a84e00`; çizgi `#d97706` | Durum |
| Bitti | `#1f7a3f` | Durum |
| Gecikti | `#b42318` | Uyarı |
| Askıda | Gri + kesik çerçeve | Durum |

- **Fontlar:** başlıklarda Lora, sayı, tarih ve etiketlerde IBM Plex Mono, uzun metinde mevcut sans-serif.
- **Çizgi ve köşe:** 1–1.5 px; kart köşeleri haritadaki kartlar gibi ~0.7rem.
- **Durum rozeti:** "mühür" görünümü. Küçük büyük harf, Plex Mono, ince çerçeve, hafif eğim ya da iç çizgi. Durum yalnızca renkle değil, metinle de anlatılmalı.

### 4.1 Pano (`/teskilat-alani/merkez`)

1. **Üst şerit:**
   - Lora ile "Pano" başlığı.
   - Yanında mühür görünümlü sayaçlar: **Aktif**, **Sürüyor**, **Verildi**, **Gecikti**, **Askıda**. Gecikti sıfırdan büyükse kırmızı vurgu.
   - Renk açıklaması bu şeride taşınsın, hub kartıyla çakışmasın.
2. **Merkez kartı:** "Yunusemre · Merkez Üs" bir amblem ya da mühür gibi dursun. Kabloların çıktığı yer olduğu belli olsun.
3. **Görev kartları** (şu anki haplar):
   - İçerik: ilçe monogramı ve adı; görev adı en fazla iki satır, tamamı `title`'da; durum mührü; son tarih (Plex Mono); gecikmişse "Gecikti" etiketi.
   - Kart tipi: kâğıt etiket ya da fiş. Askıdaki görev kesik çerçeveli ve soluk.
   - Davranış korunacak: tıklayınca pencere açılır; sürükleme `teskilat-pool.js` ile çalışmaya devam eder.
   - Üzerine gelince ya da odaklanınca kart hafifçe kalkar, bağlı kablosu kalınlaşıp öne çıkar, diğer kartlar hafifçe soluklaşır (Arşiv'deki kutular gibi).
4. **Kablolar:**
   - Renk duruma göre: Sürüyor turuncu, Verildi gri, Gecikti kırmızı.
   - "Sürüyor" kablolarında yavaş akan bir kesik çizgi animasyonu olsun; "hareketi azalt" açıkken dursun.
   - Kabloları `teskilat-pool.js` çiziyor. Renk ya da sınıf eklemek için orayı değiştirebilirsin, fizik ve sürükleme davranışını bozma.
5. **İlçeler bölümü:**
   - 17 ilçe kartı, Arşiv kutularıyla akraba ama daha sade: monogram, ad, aktif görev sayısı.
   - Görevi olan ilçe canlı (altın kenar); görevi olmayan sakin.
   - **Kartın kendisine tıklayınca** pencere açılsın: aktif görev varsa `window.TeskilatMerkez.openLive(slug)`, yoksa `openArchive(slug)`.
   - "+ Görev ekle" ve "Düzenle" adı kapatan bir hover menüsü olmaktan çıksın. Kartın içinde küçük, her zaman erişilebilir düğmeler olsun; fareyle de, klavyeyle de, dokunarak da kullanılsın.
   - Hesabı olmayan ilçede (`AccountId == null`) bu düğmeler yok, kart "hesap kapalı" görünümünde.
6. **Boş durum:** Aktif görev yoksa merkez kartının altında küçük bir çizim ve "Aktif görev yok." metni, yanında "Toplu görev ver" bağlantısı (`/teskilat-alani/gorevler`). "Aktif görev yok." metni aynen kalmalı, testler arıyor.
7. **Hata mesajı** (`.teskilat-board__alert`): sayfanın üstünde, kapatılabilir ve dikkat çekici, ama tasarıma uygun.

### 4.2 Görev penceresi (Pano ve harita)

1. **Açılış:** yumuşak fade + hafif büyüme (~180 ms); "hareketi azalt" açıkken anında. Esc ve arka plan tıklaması kapatır, odak pencerede kalır, kapanınca açan öğeye döner. Bunların bir kısmı `teskilat-dialog.js`'te zaten var; koru.
2. **Boyut:** içeriğe göre. Masaüstünde en fazla ~52rem genişlik ve ~85vh yükseklik; mobilde tam ekrana yakın alttan açılan bir sayfa.
3. **Başlık bölgesi:**
   - Monogram rozeti, Lora ile ilçe adı, görev adı ve durum mührü, son tarih çipi (gecikmişse kırmızı).
   - "Son tarih yok" başıboş bir satır olarak durmasın, çip olarak görünsün.
   - Birden fazla görev varsa sekmeler (`#teskilat-dialog-tasks`) belirgin olsun.
4. **Eylemler:**
   - Hiyerarşi: **"Görevi bitir ve kaydet"** birincil; "Askıya al" / "Göreve devam et" ikincil; **"Görevi sil" / "Sil"** ayrık ve tehlike renginde (kırmızı metin, hayalet düğme).
   - `window.confirm` yerine pencerenin içinde bir onay şeridi kullan: "Bu görev silinsin mi? [Vazgeç] [Sil]". Klavye ve ekran okuyucuyla kullanılabilsin.
5. **İletiler:**
   - Balonlar kâğıt tonlarında; kendi iletin sağda, karşı tarafınki solda.
   - Gün değişince tarih ayıracı; saatler Plex Mono.
   - Boş durumda küçük bir çizim ve "Bu görevde ileti yok." metni.
6. **Yazma alanı:**
   - Yumuşak çerçeveli giriş kutusu.
   - Ses ve dosya düğmelerine görünür ipucu ve `aria-label`.
   - Ses kaydederken belirgin bir "kayıt" durumu: kırmızı nokta ve "Kaydediliyor…".
   - "Gönder" birincil düğme. Hata, giriş kutusunun hemen üstünde.
7. **Arşiv görünümü** (`openArchive`): biten görevler, Arşiv sayfasındaki kâğıt kartlara benzesin.

### 4.3 Toplu görev (`/teskilat-alani/gorevler`)

**Yerleşim:** masaüstünde iki sütun. Solda **Görev emri**, sağda **Görev defteri**. Mobilde alt alta, önce form.

**Görev emri** (yalnızca `CanAssign` ise):
- Kâğıt bir belge gibi: Lora ile "Görev emri" başlığı, ince çizgili alanlar.
- **İlçe seçimi:**
  - 16 ilçe, monogramlı çipler halinde ızgara.
  - "Tümünü seç" ve "Temizle" düğmeleri, canlı sayaç ("3 ilçe seçildi").
  - Çipler gerçek `input type="checkbox" name="assigneeId"` olarak kalmalı; JS kapalıyken de çalışmalı.
- **Son tarih:**
  - Tarih seçicinin yanında hızlı seçim çipleri: "Yarın", "3 gün", "1 hafta".
  - `type="date"`, `name="due"` ve `required` kalmalı.
- **Gönder düğmesi:** seçim sayısını göstersin ("Görevi ver · 3 ilçe"). "Görevi ver" metni düğmede geçmeli, testler arıyor.
- **Hata:** `#gorev-hata` formun üstünde, odak alır. İlgili alan da işaretlensin (`aria-invalid`).

**Görev defteri:**
- **Üst bölüm:**
  - Durum filtreleri: Tümü / Verildi / Sürüyor / Gecikti / Bitti (sayılarla).
  - İlçeye göre süzme ve başlıkta arama. İstemci tarafında olabilir; JS yoksa tüm liste görünür.
- **Satır:**
  - Görev başlığı (detaya bağlantı, düz bağlantı görünümünde değil); ilçe monogramı ve adı; durum mührü; son tarih; gecikmişse "Gecikti".
  - Metnin ilk satırı silik özet olarak.
- **İlerleme değiştirme** (yalnızca `CanAssign`):
  - "select + Kaydet" yerine üç parçalı bir segment kontrol (Verildi / Sürüyor / Bitti).
  - Seçim aynı formu gönderir: POST `/teskilat-alani/gorevler/{id}/ilerleme`, alan adı `progress`, değerler `Verildi`, `Sürüyor`, `Bitti`.
  - JS kapalıyken de bir gönder düğmesiyle çalışmalı.
  - Gönderimden sonra kullanıcı aynı satıra döner ve kısa bir "Kaydedildi" geri bildirimi görür.
- **Tamamlananlar:** "Bitti" görevler ayrı, katlanır bir "Tamamlananlar" bölümünde; yanında Arşiv'e bağlantı.
- **Child hesap** (`CanAssign == false`): yalnızca kendi görevleri, salt okunur. `name="progress"` alanı sayfada hiç olmamalı, testler bunu doğruluyor. Bu görünüm de aynı özende olmalı.
- **Boş durum:** "Görev yok." metni korunacak, tasarımlı bir boş durumla.

**Gerekecek küçük sunucu değişikliği:** `TeskilatTaskListItemModel`'de son tarih ve gecikme yok. Görev detay modelindeki gibi `Due` (gg.aa.yyyy) ve `Late` ekle, controller'da doldur. Mantık hazır, kopyala: `TeskilatAreaController.cs` içinde `Due = task.DueOn is DateOnly ...` ve `Late = ... TeskilatDialogTime.Past(task.DueOn)`. Veritabanı şeması değişmeyecek.

**Görev detayı** (`/gorevler/{id}`): aynı kâğıt dili; başlık, ilçe, durum mührü, son tarih, metin, iletiler balon olarak, yanıt formu. `for="gorev-ileti"` etiketi ve form alanları korunacak.

### 4.4 Mobil ve üst menü

- 390×844'te üst menüde **Pano, Toplu görev ve Arşiv bağlantıları görünür ve tıklanabilir** olmalı. Yatay kaydırma, menü düğmesi ya da iki satırlı düzen kabul.
- Tüm dokunma hedefleri en az 44×44 px; yatay taşma yok.
- Pano'da kartlar tek sütun, kablolar dikey; Toplu görevde form üstte, defter altta.

---

## 5. Bozulmaması gerekenler (sert kısıtlar)

1. **JS kancaları korunacak.** Görünümü istediğin kadar değiştir, ama bu id ve sınıfları silme ya da yeniden adlandırma; gerekirse yanlarına yeni sınıf ekle:
   - **Pano:** `#teskilat-stage`, `#teskilat-wires`, `#teskilat-hub`, `#teskilat-pool`, `.teskilat-board__nodes`, `.teskilat-board__node`, `.teskilat-board__node-card` (`--askida`, `--verildi`, `--suruyor`), `.teskilat-board__cable` (`--verildi`, `--suruyor`, `--bitti`), `data-slug`, `data-task-id`, `data-card`, `.teskilat-board__node-task`, `.teskilat-board__live`, `.teskilat-board__logo`, `#pano-switch`, `#pano-due`, `#teskilat-dialog-data`.
   - **İlçe kartları:** `id="ilce-{slug}"`, `.teskilat-board__district`, `.teskilat-board__menu`, `.teskilat-board__option`, `.teskilat-board__archive-count` (varsa).
   - **Pencere:** `#teskilat-dialog` ve içindeki bütün `#teskilat-dialog-*` id'leri, `data-act` değerleri (`bitir`, `askiya`, `sil`, `devam`, `arsiv-devam`, `arsiv-sil`), `.teskilat-dialog__task`, `.teskilat-dialog__card…`.
2. **Uç noktalar, form alan adları, anti-forgery token'ları, `window.TeskilatMerkez` API'si ve `teskilat:tasks` olayı değişmeyecek.** Harita kartları bu olayla yenileniyor (`docs/DEVIR-HARITA.md`).
3. **CSP:**
   - Satır içi `<script>` yok; script'ler dosyada.
   - Satır içi `style` niteliği kullanma. `Tasks.cshtml` ve `TaskDetail.cshtml`'deki `style="max-width:760px;"` da CSS'e taşınsın.
   - Dış kaynak olarak yalnızca Google Fonts (Arşiv'deki gibi).
4. **Erişilebilirlik:**
   - Her etkileşim klavyeyle yapılabilir ve görünür odak halkası olur.
   - Durumlar yalnızca renkle anlatılmaz.
   - Kontrast en az WCAG AA.
   - `prefers-reduced-motion: reduce` iken animasyonlar kapanır.
5. **JS kapalıyken:** form gönderme ve ilerleme değiştirme çalışmaya devam eder.
6. **Testler:**
   - Testler bazı metinleri ve sınıfları arıyor: "Aktif görev yok.", "Görev yok.", "Görevi ver", "Görev ekle", "Düzenle", "Gecikti", "Son tarih", hata metinleri, `name="assigneeId"`, `id="bagli-ahmetli"`, `href` değerleri ve birkaç CSS satırı.
   - Davranışı doğrulayan bir assertion'ı silme ya da gevşetme.
   - Yalnızca bilerek değiştirdiğin bir CSS değerini kontrol eden test bozulursa, o assertion'ı yeni değere güncelle ve bunu teslim notunda açıkça yaz.
7. **Performans:**
   - Yeni görsel dosyası gerekiyorsa küçük SVG kullan.
   - Animasyonlarda yalnızca `transform` ve `opacity`.
   - Büyük `backdrop-filter` alanlarından kaçın.

---

## 6. Kabul kriterleri ve teslim

1. **Ekran görüntüleri:** 1600×900 ve 390×844'te şunların önce/sonra görüntülerini al:
   - Pano: görevli, görevsiz ve hata durumu
   - Görev penceresi: canlı görev, çok görevli, boş iletili, arşiv görünümü ve onay şeridi
   - Toplu görev: parent ve child görünümü, hata durumu
   - Görev detayı
   - Harita sayfasında açılan görev penceresi
2. **Karşılaştırma:** iki sayfa harita ve Arşiv'in yanına konduğunda aynı aileden görünmeli.
3. **Testler:** `dotnet test tests/UOM.Web.IntegrationTests --filter "FullyQualifiedName~Teskilat"` tamamen geçmeli.
4. **Hata:** tarayıcı konsolunda hata yok; mobilde yatay taşma yok.
5. **Teslim notu:**
   - Değişen dosyalar
   - Verdiğin tasarım kararları ve nedenleri
   - Güncellediğin testler ve nedenleri
   - Yapamadığın ya da bu belgeden saptığın her şey, açıkça
6. **Kapsam:** commit'i küçük ve anlamlı parçalara böl. Kapsam dışındaki dosyalara dokunma.
