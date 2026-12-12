# Manisa 2.5D harita pipeline'ı

Manisa'nın 17 ilçesini, 2.5D interaktif web haritası için katmanlı görseller olarak üretir:
gerçek DEM'den 3D ilçe blokları → Blender sahnesi → tüm harita, ilçe başına `full` / `pit`
katmanları, gölge katmanı ve piksel koordinatlı `districts.json`. Her görselin 3200 ve 1600 px
sürümü vardır.

Tüm komutlar **bu klasörden** (`tools/map-pipeline`) ve **Windows PowerShell**'den çalıştırılır.

```
prepare_data.py   (Python)   GeoJSON + DEM + Overpass → data/districts/*.ply, water.json, meta
build_scene.py    (Blender)  data/ → scene.blend (materyal, su, ağaç, kamera, ışık)
render_layers.py  (Blender)  scene.blend → WebP katmanları + districts.json
compose_check.py  (Python)   static katmanları birleştirir, boşluk, poligon ve etiket kontrolü yapar
migrate_outputs.py (Python)  eski çıktı düzenini yeniden render etmeden yeni düzene taşır
```

Çıktıların yeri:

| Klasör | İçerik | Repoya girer mi |
|---|---|---|
| `src/UOM.Web/wwwroot/img/map/` | `map_full`, `{slug}_full`, `{slug}_pit`, `base_shadow` (her biri `.webp` + `-1600.webp`), `districts.json` | evet |
| `tools/map-pipeline/data/check/` | `{slug}_static.webp`, `preview.png` (sadece kontrol ve siluet çıkarımı için) | hayır (gitignore) |

## 1. Kurulum

Gerekenler: **Python 3.11+**, **Blender 4.2+** (5.3 ile test edildi), internet (ilk çalıştırmada
~270 MB DEM ve Overpass sorgusu). NVIDIA/AMD GPU varsa render otomatik olarak GPU'da yapılır.

```powershell
cd tools\map-pipeline

# Python paketleri (sanal ortam önerilir)
python -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install -r requirements.txt

# Blender'ı bu oturum için kısa adla çağırmak (kurulum yolunuz farklıysa düzeltin)
Set-Alias blender "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"
blender --version
```

`Activate.ps1` "running scripts is disabled" hatası verirse bir kez şunu çalıştırın:
`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.

## 2. Çalıştırma sırası

```powershell
# 1) Veri hazırlığı (ilk sefer birkaç dakika; sonra indirilenler önbellekten okunur)
python prepare_data.py

# 2) Blender sahnesi
blender --background --python build_scene.py -- --out scene.blend

# 3a) Hızlı deneme: %25 çözünürlük, 16 sample (static'ler data\check_preview'a gider)
blender scene.blend --background --python render_layers.py -- --out test\preview --preview
python compose_check.py test\preview

# 3b) Tam render (3200×1800, 96 sample) → sitenin görsel klasörü (static'ler data\check'e)
blender scene.blend --background --python render_layers.py -- --out ..\..\src\UOM.Web\wwwroot\img\map
python compose_check.py ..\..\src\UOM.Web\wwwroot\img\map

# Yalnızca pit katmanlarını yeniden render etmek (17 render)
blender scene.blend --background --python render_layers.py -- --out ..\..\src\UOM.Web\wwwroot\img\map --kinds pit

# Tek ilçeyi yeniden render etmek
blender scene.blend --background --python render_layers.py -- --out ..\..\src\UOM.Web\wwwroot\img\map --only salihli

# Sadece gölge ya da referans katmanını yeniden almak
blender scene.blend --background --python render_layers.py -- --out ..\..\src\UOM.Web\wwwroot\img\map --only base_shadow

# Render almadan yalnızca districts.json'u yeniden üretmek (sahne + data\check'teki static'ler, birkaç saniye)
blender scene.blend --background --python render_layers.py -- --out ..\..\src\UOM.Web\wwwroot\img\map --json-only
python compose_check.py ..\..\src\UOM.Web\wwwroot\img\map

# Eski düzenden (static'ler wwwroot'ta, 1600 sürümü yok) yeniden render etmeden geçiş
python migrate_outputs.py --dry-run
python migrate_outputs.py
```

`render_layers.py`, Blender'ın kendi Python'unda Pillow yoksa WebP dönüşümü için sistemdeki
`python`'u çağırır. venv kullanıyorsanız Blender'ı **venv aktifken** çalıştırın ya da yolu verin:
`$env:MAP_PIPELINE_PYTHON = "$PWD\.venv\Scripts\python.exe"`.

## 3. Script'ler

Her script'in ayarlanabilir parametreleri dosyanın en üstündeki `AYARLANABİLİR PARAMETRELER`
bloğundadır.

### `prepare_data.py`

1. `src/UOM.Web/wwwroot/maps/manisa-ilceler.geojson` dosyasını okur (17 Polygon; slug ve isimler
   buradan). 17 ilçe yoksa durur. Overpass ilçe sınırları için **kullanılmaz**.
2. Sınır topolojisini kontrol eder: çakışma, boşluk ve eşleşmeyen ortak kenar. 0.0001° toleransla
   snap eder, komşunun kenarı üzerinde kalan köşeleri karşı tarafa da ekler. Sonra halkaları ortak
   yaylara böler ve her yayı **tüm il için bir kez** 250 m aralıkla yeniden örnekler. Böylece komşu
   ilçeler ortak sınırda birebir aynı noktaları kullanır. Sonuç `data/topology_report.json`'a yazılır.
3. Gediz'i (`waterway=river`, `name~Gediz`), Demirköprü Baraj Gölü'nü ve Marmara Gölü'nü
   (`natural=water`) Overpass'tan çeker, il dışını kırpar. Yanıt `data/overpass_water.json`'da
   önbelleklenir. Yeniden çekmek için `--refresh-water` verin.
4. Her şeyi EPSG:32635'e (UTM 35N) projekte eder. Orijin il bbox'ının merkezi, birim km'dir.
5. Copernicus GLO-30 tile'larını il bbox'ından hesaplayıp `data/dem/`'e indirir (varsa atlar).
   Mozaikleyip UTM'e 250 m ortalama ile yeniden örnekler (`data/dem_utm_250m.tif`).
6. Her ilçe için kapalı, manifold bir blok yazar (`data/districts/{slug}.ply`):
   - **Üst yüz:** 250 m grid noktaları ve sınır noktaları üzerinde `triangle` ile constrained
     Delaunay; `z = DEM (km) × VERTICAL_EXAGGERATION`.
   - **Duvar:** Sınırdan `BASE_Z`'ye inen dikey dörtgenler.
   - **Alt yüz:** Düz.

   Her blok manifold (her kenar tam iki yüzde, ters yönde), yönelim ve pozitif hacim kontrolünden
   geçer.
7. `data/water.json`: Nehir çizgileri ve ilçe sınırlarında kesilmiş, üçgenlenmiş göl parçaları.
8. `data/districts_meta.json` (`slug, name, centroid_xy, area_km2`), `data/district_rings.json`
   (üst sınır halkaları, x/y/z) ve `data/projection.json`.

### `build_scene.py`

Temiz sahne açar ve her `.ply`'yi `Districts` koleksiyonuna ilçe adıyla aktarır. Tek arazi
materyali kullanır; üst yüz ile yan duvar, yüz normalinin Z'siyle (`Geometry > True Normal`) ayrılır:

- **Üst yüz:** Normalize yükseklik ve eğime göre renk (ova yeşili → zeytin/kahve → gri kaya,
  en yüksek %3 açık gri), noise ile renk varyasyonu ve bump. Ovalarda Voronoi tarla deseni.
- **Duvar:** World Z'ye göre dalga bantlı toprak katmanları. Üst kenarda çim şeridi
  (`wall_depth` vertex attribute'u ile).

Sahnenin geri kalanı:

- **Su:** Gediz 0.35 km genişliğinde bir şerittir; araziye ışın izlemeyle oturur, 0.02 yukarıda
  durur. Göller düz poligondur. Her parça bulunduğu ilçeye parent edilir.
- **Ağaçlar:** Her ilçenin kendi Geometry Nodes modifier'ı (`TreeScatter`) üretir. 3 low-poly
  varyant vardır. Yoğunluk orta rakım ve orta eğimde yüksektir.
- **Zemin:** Shadow catcher düzlem.
- **Kamera:** Ortografik, X=55°, ölçek %8 kenar payıyla otomatik.
- **Işık ve render:** Güneş 315°/40°. Cycles, 96 sample, OIDN, saydam film, 3200×1800, AgX.

### `render_layers.py`

İlçe başına 3 katman, ortak bir gölge katmanı, bir referans katmanı ve `districts.json` üretir.
Toplam 17×3+2 = 53 render; RTX 3060 (OptiX) üzerinde yaklaşık 33 dakika sürer.

`--out` web klasörüdür. Static katmanlar web'e gitmez, `--check-dir` klasörüne yazılır
(varsayılan `data\check`, `--preview` ile `data\check_preview`). Web'e giden her WebP için
ayrıca `{ad}-1600.webp` üretilir (Pillow, LANCZOS, quality 85, alpha korunur). Görsel zaten
1600 px veya daha darsa (ör. `--preview`) küçük sürüm üretilmez.

| Dosya | Nereye | Ne gösterir |
|---|---|---|
| `{slug}_static.webp` | `data\check` | Tüm ilçeler sahnede; hedef normal, diğerleri **holdout**. Zemin gölgesi yok. Siluet `polygon` ve `compose_check` için. |
| `{slug}_full.webp` | web | Yalnızca hedef ilçe (yan duvarları komşular tarafından kesilmez). |
| `{slug}_pit.webp` | web | Hedef ilçe yok; yeri boş delik: komşuların duvarları görünür, altı saydamdır (masa + `base_shadow`). `PIT_FLOOR = True` yapılırsa eski davranış: `BASE_Z+0.05`'te koyu zemin plakası. Plaka il sınırındaki ilçelerde yerde duran bir levha gibi göründüğü için kapalı. |
| `base_shadow.webp` | web | İlçeler kameraya görünmez ama gölge düşürür; sadece zemindeki gölge. |
| `map_full.webp` | web | Tüm ilçeler tek render'da, holdout yok. Dinlenme halindeki harita ve `compose_check` referansı. |
| `districts.json` | web | `width`, `height`, `sizes` ve her ilçe için aşağıdaki alanlar. |

`sizes` mevcut genişlikleri listeler (`[3200, 1600]`). Bütün koordinatlar `width` (3200 px)
içindir; 1600 sürümü kullanılıyorsa frontend koordinatları `kullanılan genişlik / width` ile ölçekler.
Koordinatlarda y aşağıdır, (0,0) sol üst köşedir.

`districts.json` alanları:

| Alan | Anlamı |
|---|---|
| `polygon` | Static katmanda **gerçekten görünen** bölgenin silueti (en büyük parça). Douglas-Peucker 1.5 px. Hover ve tıklama için bunu kullanın. |
| `parts`, `holes` | Siluetin tüm parçaları ve delikleri (`polygon` = `parts[0]`). Komşunun dağı bir ilçeyi ikiye bölebilir. |
| `outline` | Üst sınır halkasının `world_to_camera_view` ile izdüşümü, yani coğrafi ilçe sınırı. |
| `label` | Siluetin en büyük parçasında (kendi delikleriyle) kenarlara en uzak nokta: pole of inaccessibility (polylabel, 1 px hassasiyet). Ad yazısı ve kart buraya oturur. |
| `label_radius` | `label` noktasından siluet kenarına (tüm parça ve delikler) uzaklık, px. Frontend yazının sığıp sığmadığına buna bakar. |
| `centroid` | Coğrafi merkezin arazi üzerindeki izdüşümü. |
| `lift_px` | Görsel yüksekliğinin %7,2'si (3200×1800'de 130 px). Öndeki komşuların arkasında kalan duvarlar 100 px'e kadar derin; daha az kalkışta blok çukurdan çıkmaz, ilçe hem yerde hem havada görünür. |

> **Neden `polygon` ≠ halka izdüşümü?** Rakım ×6 abartıldığı için dağlar görselde komşu ilçenin
> üstüne 100+ px taşar. İl dış sınırındaki duvarlar da halkanın altına sarkar. Halka izdüşümü
> static alpha'yla 2 px içinde örtüşemez (önizlemede Alaşehir'de 3450 px fark). Bu yüzden
> `polygon` siluetten çıkarılır, halka izdüşümü `outline`'da durur.

Her render önce PNG olarak alınır, sonra WebP'ye çevrilir (quality 88, alpha korunur) ve PNG
silinir. Holdout, gizleme ve kamera görünürlüğü bayrakları her render'dan sonra eski haline döner.
`full` ve `pit` katmanlarında zemin gölgesi yoktur; gölge yalnızca `base_shadow`'dadır.
`--only` bir ilçe slug'ı ya da tek bir genel katman (`base_shadow`, `map_full`) alır. Her çalışmada
`districts.json`, diğer ilçeler için `--check-dir`'deki mevcut `_static.webp` dosyalarından yeniden
üretilir. `--json-only` hiç render almaz; yalnızca `districts.json`'u yazar (`--only` ile birlikte
kullanılamaz).

Render cihazı otomatik seçilir: OptiX → CUDA → HIP → oneAPI → Metal → CPU. Zorlamak için
`$env:MAP_PIPELINE_DEVICE = "CPU"` kullanın. Sahne `BOX` piksel filtresiyle render edilir.
Cycles'ın varsayılan Blackman-Harris filtresi bazı sample'ları alpha'ya yazmıyor ve haritanın
içinde alpha 15/16 olan delikler bırakıyordu. Adaptive sampling de kapalıdır. Böylece holdout
katmanlarının kenar alpha'ları birebir tamamlanır.

### `compose_check.py`

`python compose_check.py <web klasörü> [--check-dir <klasör>]`. `districts.json` ve
`map_full.webp`'yi web klasöründen, static katmanları `data\check`'ten okur (boyutu tutmazsa
`data\check_preview` denenir). `preview.png` de static'lerin yanına yazılır.

17 static katmanı birleştirip `preview.png` üretir ve sonucu `map_full.webp` referansıyla
karşılaştırır. İç bölgede `alpha < 250` olan pikselleri koordinatlarıyla raporlar. Referansta da
saydam olanlar ayrıca listelenir ama hata sayılmaz. Bunlar, bir sırtın üstünden il dış sınırındaki
bir girintiye (il dışına) bakan birkaç piksellik görüş pencereleridir. Referansta opak olup
birleşimde olmayan her piksel ise gerçek boşluktur ve hata sayılır. `districts.json` poligonlarını (`parts` eksi `holes`) static
alpha'sıyla karşılaştırır: uyuşmayan her pikselin merkezinin poligon kenarına gerçek uzaklığı
2 px'i geçerse hata sayılır. Her `label`'ın kendi ilçesinin siluetinin içinde olduğunu ve iki
`label` arasında en az `LABEL_MIN_DISTANCE_PX` (60 px) olduğunu da kontrol eder; `label_radius`
ölçülenden 1 px'ten fazla saparsa uyarı basar. Sonunda ilçe ilçe GEÇTİ/KALDI tablosu basar. Bir kontrol kalırsa
çıkış kodu 1'dir.

### `migrate_outputs.py`

Static katmanların wwwroot'ta olduğu ve 1600 sürümlerinin olmadığı eski düzeni, yeniden render
etmeden yeni düzene taşır. Yaptıkları:

1. `{slug}_static.webp` ve `preview.png`'yi `data\check`'e taşır.
2. Eksik ya da eskimiş `-1600.webp` sürümlerini üretir. Burada 3200 px WebP'den üretilir; yeni
   render'larda ise doğrudan PNG'den.
3. `districts.json`'a `sizes` ekler.
4. Web klasöründe beklenmeyen bir dosya kalırsa listeler (silmez) ve klasör boyutunu raporlar.

Tekrar çalıştırmak güvenlidir. `--dry-run` sadece ne yapılacağını gösterir.

## 4. Web'de katmanları kullanmak

Bütün katmanlar aynı kamera ve aynı kadrajla render edilmiştir. Hepsi aynı boyutta, `inset: 0`
ile üst üste konur. Normal birleştirme (`mix-blend-mode: normal`) yeterlidir.

- **Dinlenme hali:** `base_shadow` + `map_full`.
- **Bir ilçe kalktığında:** `map_full` yerine `{slug}_pit` gösterilir (aynı harita, ilçenin yeri
  boş). Üstüne `{slug}_full` konur ve `lift_px` kadar yukarı kaydırılır. Frontend `full`'u ikiye
  böler: üst yüzey + 40 px duvar havaya kalkar, derin duvarlar zeminde kalıp kalkış başında söner.
  İlçe aktifken yeri `map_full`'dan (silüet + 2 px) ve `base_shadow`'dan (silüetin 1.5 px içi)
  CSS maskesiyle oyulur. Böylece tabansız `pit`'in boş kaldığı yerden alttaki `map_full`'daki ilçe
  görünmez; delikten masa zemini ve kalkış gölgesi görünür. Oyma, iniş sonundaki sönmede kalkar.
- **Hover ve tıklama:** `districts.json`'daki `polygon` (ya da `parts` eksi `holes`) ile yapılır.

Static katmanlar web'de kullanılmaz. Onları üst üste koymak gerekirse premultiplied
**toplama** gerekir (CSS `mix-blend-mode: plus-lighter`). Holdout kenar pikselleri birbirini
tamamlar (0.4 + 0.6 = 1); normal birleştirme bu pikselleri yarı saydam bırakır (0.76).
`compose_check.py` bu toplama yöntemini kullanır.

## 5. Sık hatalar

| Belirti | Çözüm |
|---|---|
| `'blender' is not recognized` | `Set-Alias blender "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"` ya da tam yolu `& "...\blender.exe"` ile çağırın. |
| `HATA: 17 ilçe bekleniyordu` | GeoJSON değişmiş; `manisa-ilceler.geojson`'daki feature sayısını kontrol edin. |
| `Overpass ... HTTP 502/504` | Ortak sunucu yoğun. Script yedek sunucularla üstel beklemeli yeniden dener. Yine olmazsa birkaç dakika sonra tekrar çalıştırın; başarılı yanıt önbelleğe alınır. |
| DEM indirmesi yarıda kesildi | Yarım dosyalar `.part` uzantılıdır ve yeniden indirilir. `data\dem` içinde bozuk bir `.tif` varsa silin. |
| `pip install rasterio` derleme hatası | Python 3.11–3.13 kullanın (hazır wheel var) ve `python -m pip install --upgrade pip` yapın. |
| `WebP dönüşümü başarısız` | Sistem Python'unda Pillow yok ya da `python` yanlış yorumlayıcıyı gösteriyor. `$env:MAP_PIPELINE_PYTHON` ile doğru `python.exe`'yi verin. |
| Render çok yavaş / `Render cihazı: CPU` | GPU sürücüsünü güncelleyin. Önce `--preview` ile deneyin (~4 dk). Tam set GPU'da (RTX 3060) yaklaşık 33 dk sürer. |
| `compose_check` gerçek boşluk buluyor | `scene.blend` eski bir `build_scene.py` ile üretilmiş olabilir (piksel filtresi `BOX` olmalı). Sahneyi yeniden kurup render alın. |
| `Activate.ps1 cannot be loaded` | `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` |
| Görseller güncellenmiyor | Önce `prepare_data.py`, sonra `build_scene.py` çalışmalı. `scene.blend` eski veriyle kalmış olabilir. |

`data/` (`data/check/` dahil), `test/`, `.venv/` ve `*.blend` dosyaları gitignore'dadır. Repoya
yalnızca script'ler ve `src/UOM.Web/wwwroot/img/map/` altındaki son çıktılar girer (73 dosya,
yaklaşık 10 MB: 36 adet 3200 px WebP, 36 adet 1600 px WebP ve `districts.json`).
