# Devir notu: Teşkilat alanı haritası ve görev kartları

PR #71'den sonra Claude Code ile yapılan işin özeti. Bu iş PR #72 ile `main`'e girdi (`c2d178e`, 13 Aralık 2026 itibarıyla son durum). Genel proje kuralları için [ARCHITECTURE.md](ARCHITECTURE.md), görsel üretimi için [tools/map-pipeline/README.md](../tools/map-pipeline/README.md).

## Önce bunları bil

- **Three.js haritası kullanımdan kalktı.** Sayfadaki harita artık Blender'da önceden render edilmiş WebP katmanlarından oluşuyor. `wwwroot/js/teskilat-map.js` yalnızca geri dönüş için duruyor, hiçbir sayfa yüklemiyor.
- **`MANISA_3D_MAP_PLAN.md` geçerli değil.** Three.js/React tabanlı eski plan; yalnızca yerelde duruyor, repoda yok.
- **`district-map.js` başka bir bileşen** (ana sayfadaki "Ocağa uğra" haritası). Bu işle ilgisi yok, dokunulmadı.
- **Kod değişince imajı yeniden build et.** Yoksa site eski kodu gösterir: `cd docker`, sonra `docker compose up -d --build web`. Adres: `http://localhost:8080/teskilat-alani/`. Harita yalnızca parent hesabına (`Yunusemre`) açılır.

## Ne yapıldı

1. **Görsel üretim hattı** (`tools/map-pipeline/`): ilçe sınırları ve gerçek yükseklik verisinden 17 ilçenin 3D blokları, Blender sahnesi, katman render'ları ve `districts.json`.
2. **2.5D harita:** üzerine gelinen ilçe havalanır, altında toprak çukur kalır; sarsıntı ve toprak parçacıkları vardır. Fare, dokunma, klavye ve "hareketi azalt" ayarı desteklenir. JS kapalıyken statik harita görünür.
3. **İlçe adları:** harita üzerinde beyaz yazı. Harita 700 px'ten darsa yalnızca kendi alanına sığan ilçelerin adı yazılır.
4. **Aktif görev kartları:** haritanın dışındaki boşlukta, ilçeye çizgiyle bağlı özet kartlar.
5. **Akıcılık:** kalkış yavaşlatıldı. İmleç haritanın üzerinden geçerken her ilçe kalkmıyor.

## Dosyalar

| Dosya | Görevi |
|---|---|
| `src/UOM.Web/Views/TeskilatArea/AreaMap.cshtml` | Harita sayfası |
| `src/UOM.Web/wwwroot/js/teskilat-map-25d.js` | Haritanın ve kartların tamamı. Ayar sabitleri dosyanın başında |
| `src/UOM.Web/wwwroot/css/teskilat-map-25d.css` | Haritanın stilleri (`.tm25…`) |
| `src/UOM.Web/wwwroot/js/teskilat-dialog.js` | Görev penceresi. Görev değişince haritaya olay gönderir |
| `src/UOM.Web/wwwroot/img/map/` | `map_full`, `base_shadow`, `{slug}_full`, `{slug}_pit` (3200 ve 1600 px) ve `districts.json` |
| `src/UOM.Infrastructure/Identity/TeskilatTaskService.cs` | Pano verisine ilçe başkanını ekler |
| `src/UOM.Infrastructure/Identity/TeskilatMessageService.cs` | Görevlerin oluşturulma tarihini ekler |
| `src/UOM.Web/Controllers/TeskilatAreaController.cs` | `MapDialog` / `MapLive`: sayfaya giden JSON |
| `tests/UOM.Web.IntegrationTests/TeskilatMapIntegrationTests.cs` | Yeni haritaya göre güncellendi |

Veritabanı şeması değişmedi, migration yok.

## Nasıl çalışıyor

### Veri ve olaylar

Sayfa, ilçe ve görev verisini `#teskilat-dialog-data` içindeki JSON'dan okur. Bu işle eklenen alanlar: ilçede `president`, aktif görevde `given` (gg.aa.yyyy), `due` (gg.aa.yyyy, eski görevde boş) ve `late`.

- **`teskilat:tasks`** (`document` üzerinde, `detail: { slug, district }`): `teskilat-dialog.js`, görev bitince, silinince, askıya alınınca, sürdürülünce, arşivden dönünce ya da ileti gönderilince yollar. Harita ilgili kartı günceller. **Görev verisini değiştiren yeni bir eylem eklersen `announce(district)` çağır;** yoksa kart eski bilgiyle kalır.
- **`district:select`** (`detail: { slug }`): ilçeye ya da karta tıklanınca harita yollar.
- **Pencereyi açmak:** `window.TeskilatMerkez.openLive(slug)`, görev yoksa `openArchive(slug)`.

### Havalanan ilçe

Katmanlar birbirinden bağımsız değil; birini değiştirirsen "ilçe hem yerde hem havada" hatası geri gelebilir:

- Havaya yalnızca üst yüzey ve 40 px'lik duvar kalkar (`SLAB_PX`). Derin duvarlar yerde kalır.
- İlçe havadayken yeri `map_full` ve `base_shadow`'dan CSS maskesiyle oyulur (`cutGround`). Oyulmazsa alttaki haritada ilçenin kopyası görünür.
- Çukurdaki toprak dokusu tarayıcıda üretilir (`makeSoil`).
- `CUT_DILATE` (2), `PIT_DILATE`'ten (4) küçük kalmalı; yoksa kenarda ince bir çizgi belirir.
- Maskeler `blob:` adresleriyle uygulanır. CSP'deki `img-src` iznini (`CspPolicy.cs`) kaldırma.

### Görev kartları

- Kartta ilçe adı, durum, başkan, biten görev sayısı, görev adı, veriliş tarihi, son tarih ve ileti sayısı yazar. Son günü geçen aktif görevde ayrıca "Gecikti" yazar. İlçeden gelip henüz açılmamış ileti varsa "yeni" yazar. Birden fazla aktif görev varsa en yenisi ve "+N" gösterilir; gecikme işareti en yeni göreve, "yeni" ise açık görevlerden herhangi birine göredir.
- **Askıdaki görev aktif sayılmaz**, kartı çıkmaz. İlçenin üzerine gelince "Görev askıda" yazar.
- Yeterli yer varsa 17 ilçenin hepsine sabit yer ayrılır (`layoutTasks`, `assignSlots`). Böylece görev açılıp kapansa da diğer kartlar kıpırdamaz. Yerleşimde rastgelelik yoktur.
- Yer yetmezse yalnızca aktif ilçelere yer ayrılır, sonra kart küçülür. Bu durumda yeni görev gelince kartların yeri değişebilir.

### Sık ayarlanacak sabitler

`teskilat-map-25d.js` içinde:

| Sabit | Değer | Etkisi |
|---|---|---|
| `RISE_MS` / `LAND_MS` | 600 / 320 | Kalkış ve iniş süresi (ms) |
| `HOVER_IN_MS` | 0 | Kalkış, imleç ilçeye veya karta değince başlar |
| `HOVER_OUT_MS` | 150 | İmleç ayrıldıktan sonra inişin başlama süresi |
| `SHAKE_AMP` / `TREMOR_AMP` | 1.5 / 0.75 | Kalkış ve iniş sarsıntısı |
| `TASK_W_MIN` / `TASK_W_MAX` | 168 / 224 | Kart genişliği (px) |
| `NAME_COMPACT_BELOW` | 700 | Küçük ekran ad kuralının eşiği (px) |

## Korunması gereken kararlar

Bunları kullanıcı açıkça istedi ya da onayladı:

- Kartlar haritanın üzerine gelmez, yerleri sabittir ve yalnızca aktif görevi olan ilçede görünür.
- İlçe tıklandıktan sonra seçili kalmaz; imleç ayrılınca iner.
- Havadaki ilçenin yerde kopyası görünmez, altında doğal duran toprak çukur olur.
- Sarsıntı hafiftir; kalkış hızlı değildir.
- Havadaki ilçenin etiketinde yalnızca ad ve görev durumu yazar.
- Sol üstteki bilgi kutusu ve üst menü olduğu gibi kalır.

## Test durumu

- `dotnet test tests/UOM.Web.IntegrationTests --filter "FullyQualifiedName~Teskilat"`: 20/20 geçti. Bundan sonra yalnızca haritanın JS dosyası değişti. Test paketinin tamamı bu iş sırasında çalıştırılmadı.
- Harita ve kartlar Chrome'da Playwright ile denendi: 17 ilçenin hepsi, tıklama, dokunma, klavye ve sekiz ekran boyutu. Hata çıkmadı. Bu script'ler geçiciydi, **repoda tarayıcı testi yok**.
- Gerçek telefonda test yapıldığına dair bir kayıt yok.

## Bilinen eksikler

- 360×640 ve 844×390 gibi ekranlarda en fazla 8 kart sığıyor. Fazlası gösterilmiyor; görev, ilçeye dokununca görünüyor.
- Temiz bir tarayıcı profilinde ilk kalkışta bir kez yaklaşık 0,4 saniyelik duraksama olabiliyor. Nedeni kesinleşmedi; sayfa yenilenince aynı uzunlukta tekrarlamadı.
- Başka bir kullanıcının verdiği görev, sayfa yenilenmeden haritaya yansımaz.
- Yerel veritabanındaki bazı ilçe başkanı adları ("deneme2" gibi) deneme verisi.
- `tools/map-pipeline/README.md` 4. bölüm iki noktada eski: derin duvarlar artık sönmüyor, yerde kalıyor; delikten masa zemini değil, toprak dokusu görünüyor.

## Repoda olmayan dosyalar

Yalnızca kullanıcının bilgisayarında bulunur; bulutta çalışan bir ajan bunları göremez:

- `tools/map-pipeline/data/` ve `scene.blend`: render için gerekli, script'lerle yeniden üretilebilir. Tam render RTX 3060'ta yaklaşık 33 dakika sürer.
- `tools/manisa/`: ilçeleri temsil eden 17 çizim (203 MB). Boyutu yüzünden commit edilmedi. Haritada kullanılmayacak.
- `docker/.env`: şifreler ve anahtarlar. Commit edilmez.

## Yapılmayacak

**Görevi olan ilçede hareketli çizim** (bacası tüten fabrika vb.) iptal. `tools/manisa/` çizimleri haritaya katman olarak konmayacak. Bu işe başlama.
