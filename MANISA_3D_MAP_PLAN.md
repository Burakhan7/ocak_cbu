# Proje Planı: 2.5D/3D İnteraktif Manisa Teşkilat Diorama Haritası

## 1. Genel Vizyon ve Mimari Hedef
Bu proje, mevcut "Teşkilat alanı" ekranını tam ekran (`100vw x calc(100vh - navbar)`), fütüristik bir **2.5D/3D izometrik strateji/diorama haritasına** dönüştürür.
* **Harita Yapısı:** Manisa'nın 17 ilçesi gerçek coğrafi sınırlarıyla (`GeoJSON`) 3D yükseltilmiş arazi blokları (extruded mesh) olarak render edilir.
* **Mimari Mikro-Sahneler:** Her ilçenin üzerinde o ilçeyi temsil eden mimari diorama yapıları ve teşkilat iletişim kuleleri bulunur (ör. Yunusemre: Komuta Kulesi & Yunus Emre Heykeli, Şehzadeler: Sultan Camii & Spil Dağı, Salihli: Sardes Sütunları, Kula: Peri Bacaları & Tarihi Evler, Demirci: Halı Tezgahı, Kırkağaç: Saat Kulesi vb.).
* **Temel Fizik & Mikro-Etkileşimler:**
  1. **Hover Yükselmesi (Elevation):** İmleç bir ilçenin üzerine geldiğinde ilçe bloğu yay fiziğiyle (spring animation) hafifçe yukarı kalkar ve sınır çizgileri altın/turkuaz neon ışıkla parlar.
  2. **Sınır Çatlağı Toprak/Toz Partikülleri:** İlçe yukarı kalkarken ayrılan sınır kenarlarından aşağı doğru gerçekçi küçük toprak/kaya parçacıkları (particle system) dökülür.
  3. **Çevresel Mikro-Sarsıntı (Micro-Shake):** Yükselen ilçenin hemen komşusu olan bitişik ilçeler ve kamera açısı, kopma anında çok hafif, sönümlenen bir titreşim/sarsıntı (damped harmonic shake) yaşar.
  4. **Tıklama Aksiyonu:** İlçe bloğuna tıklandığında ilgili ilçenin aktif görev veya arşiv sohbet penceresi (`75vw x 75vh`, WhatsApp tarzı, içten scroll edilebilir) açılır.

---

## 2. Önerilen Teknoloji Yığını
Projenin mevcut yapısına (React / Next.js veya ASP.NET Razor + Vanilla/Three.js) göre en performanslı yapı:
* **3D Motoru:** `Three.js` (veya React kullanılıyorsa `@react-three/fiber` + `@react-three/drei`)
* **Harita Verisi:** Manisa 17 ilçe sınırlarını içeren `manisa-ilceler.geojson` dosyası + `d3-geo` (koordinatları 3D sahne düzlemine projekte etmek için)
* **Animasyon & Fizik:** `framer-motion-3d` veya `GSAP` / özel yay (spring) ve partikül döngüsü (`useFrame` / `requestAnimationFrame`)
* **HUD Arayüzü:** Glassmorphism (`backdrop-blur-md`) üst katman (sol üstte "Teşkilat alanı | Giriş yapan: Yunusemre | Rütbe: parent" bilgi kartı ve hover edilen ilçe için yüzen bilgi etiketi)

---

## 3. Adım Adım Uygulama Planı (Cursor İçin Görevler)

### Adım 1: Sahne Kurulumu ve GeoJSON'dan 3D Arazi Blokları Üretimi
* **Hedef:** Manisa'nın 17 ilçesini izometrik kamera açısıyla (45° açı, hafif perspektif) 3D ekstrüde bloklar halinde ekrana basmak.
* **Yapılacaklar:**
  * Tam ekran, scroll'u kilitli (`overflow-hidden`) ana sahne konteynerini oluştur.
  * Manisa'nın 17 ilçesinin (Yunusemre, Şehzadeler, Akhisar, Alaşehir, Salihli, Turgutlu, Soma, Kula, Demirci, Gördes, Kırkağaç, Sarıgöl, Saruhanlı, Ahmetli, Gölmarmara, Köprübaşı, Selendi) `GeoJSON` poligonlarını `THREE.ExtrudeGeometry` ile kalınlığı (depth) ve yan toprak katmanı dokusu (toprak/kaya kesiti) olan 3D bloklara dönüştür.
  * İlçeler arasına ince, parlayan sınır hatları (`LineSegments` / neon shader) yerleştir.
  * Sol üst köşeye mevcut kullanıcı bilgilerini ("Teşkilat alanı", "Giriş yapan: Yunusemre", "Rütbe: parent") gösteren şeffaf glassmorphism HUD kartını sabitle.

### Adım 2: Diorama Dokusu ve Mimari Figürlerin Yerleştirilmesi
* **Hedef:** Düz poligonları gerçekçi arazi dokusu ve her ilçeye özel mimari mikro-sahnelerle zenginleştirmek.
* **Yapılacaklar:**
  * Üst yüzeylere topografik arazi dokusu (yeşil vadiler, dağ yükseltileri, Gediz Nehri ve baraj gölleri) uygula.
  * Her ilçe merkez koordinatına (centroid) o ilçeyi temsil eden stilize 3D low-poly mimari modelleri (veya katmanlı 2.5D izometrik sprite/mesh gruplarını) yerleştir.
  * Merkez ilçe (**Yunusemre**) üzerine daha belirgin bir komuta kulesi ve aktif bağlantı noktası ekle.

### Adım 3: Hover Yükselmesi, Sınır Toprak Dökülmesi ve Çevresel Sarsıntı Fiziği
* **Hedef:** İmleç etkileşimini sinematik ve fiziksel hissettiren 3 temel efekti kodlamak.
* **Yapılacaklar:**
  * **Raycasting & Yükselme:** İmleç bir ilçenin üzerine geldiğinde (`onPointerOver`), ilçe bloğu ve üzerindeki mimari figürler hedef Y yüksekliğine (`+0.35 birim`) yumuşak bir yay fiziğiyle kalksın ve altına yumuşak altın/turkuaz bir parlama gölgesi eklensin.
  * **Toprak/Toz Partikül Sistemi (`InstancedMesh` / `Points`):** İlçe yukarı kalkmaya başladığı ilk `400ms` boyunca, o ilçenin sınır poligonu kenarlarından (perimeter vertices) rastgele seçilen noktalardan 40–60 adet küçük toprak/kaya parçacığı yerçekimi ivmesiyle (`-9.8 m/s²` ölçekli) aşağı dökülsün ve zemine değdiğinde sönümlenerek kaybolsun.
  * **Komşu İlçe ve Kamera Mikro-Sarsıntısı:** İlçe bloğu yerinden koptuğu anda, komşu ilçelerin (veya tüm harita tabanının) X/Z eksenlerinde çok düşük genlikli (`0.015 birim`), hızlı sönümlenen (`250ms` süren) bir sarsıntı (damped shake) tetiklensin.
  * **Yüzen Etiket:** Yükselen ilçenin üzerinde ilçe adını ve aktif görev özetini gösteren modern glassmorphism bir bilgi kartı belirsin.

### Adım 4: Tıklama Etkileşimi ve 3/4 Ekran WhatsApp Tarzı Sohbet Modalı
* **Hedef:** Haritadaki ilçeleri işlevsel görev/sohbet ekranlarına bağlamak.
* **Yapılacaklar:**
  * Herhangi bir ilçe bloğuna tıklandığında (`onClick`), harita arka planda hafifçe bulanıklaşsın (`backdrop-blur-sm`) ve ekranın ortasında toplam alanın **tam 3/4'ünü (`w-[75vw] h-[75vh]`)** kaplayan sabit sohbet penceresi açılsın.
  * Pencere çerçevesi sabit (`overflow-hidden`), yalnızca ortadaki mesaj listesi alanı kendi içinde kaydırılabilir (`overflow-y-auto`) olsun.
  * Aktif görevi olan ilçelerde doğrudan canlı sohbet, diğerlerinde önce görev arşivi kartları ve tıklanınca arşiv sohbet görünümü açılsın.

---

## 4. Cursor İçin İlk Uygulama Komutu (Prompt)
> "@MANISA_3D_MAP_PLAN.md dosyasındaki mimari planı incele. Önce projedeki mevcut teknoloji yığınını kontrol et ve **Adım 1** ile **Adım 3**'teki çekirdek 3D harita, hover yükselmesi, sınır kenarlarından toprak dökülmesi partikül sistemi ve komşu ilçe mikro-sarsıntı fiziğini kuran temel bileşeni oluştur."