// Teşkilat alanı: 2.5D Manisa ilçe haritası (vanilla JS, framework yok).
// Katmanlar (alttan üste): base_shadow, map_full, [ilçe grubu: pit, kalkış gölgesi, full, occluder],
// parçacık canvas'ı, ilçe adları (zeminle sallanır), SVG vurgu + etiket kartı. Görseller tools/map-pipeline çıktısıdır (img/map/).
//
// Occluder: pit + full, map_full ile piksel piksel aynı değil; full, ilçenin önündeki (güneydeki)
// komşuların arkasında kalan duvarları da içerir. Bu yüzden map_full'un "önde kalan" bölgesi,
// full'un hemen üstüne maskeli olarak tekrar çizilir. Pit de siluetin 4 px genişletilmiş haliyle
// maskelenir. Maskeler tarayıcıda, districts.json siluetinden ve full'un alfa izinden üretilir.
//
// Seçim: window.TeskilatMerkez.openLive / openArchive (teskilat-dialog.js) + CustomEvent("district:select").
(() => {
    "use strict";

    const RISE_MS = 600;
    const LAND_MS = 320;
    const HOVER_IN_MS = 120;        // kalkış, imleç ilçe üzerinde bu süre kalınca başlar (hızlı geçişte zıplamaz)
    const HOVER_OUT_MS = 150;       // karta giderken ilçe hemen inmesin; inişin kendisi LAND_MS sürer
    const TREMOR_MS = 150;
    const FADE_MS = 80;
    const SHAKE_MS = 350;
    const SHAKE_AMP = 1.5;
    const SHAKE_OSC = 7;
    const TREMOR_AMP = 0.75;
    const TREMOR_OSC = 4;
    const FLOAT_AMP = 2;
    const FLOAT_PERIOD = 3000;
    const SPILL_EVERY = 1200;
    const GRAVITY = 900;
    const SOIL = ["#6b4a2b", "#8a6238", "#4e3620", "#a07a4f"];
    const DUST = ["#b8976d", "#c8ab84", "#a8875f", "#d2b893"];
    const MAX_PARTICLES = 400;
    const MAX_REQUESTS = 4;
    const PIT_DILATE = 4;
    const CUT_DILATE = 2;           // map_full'dan oyulan bölge pit'ten dar: kenarda arka plan sızmasın
    const BASE_CUT_ERODE = 1.5;      // base_shadow'dan oyulan bölge siluetin bu kadar içinde: kenar pikselleri gölgede kalsın
    const SLAB_PX = 40;             // havaya kalkan dilimin, üst yüzeyin alt kenarından aşağı duvar kalınlığı (3200 px)
    const PIT_SOIL_TOP = "#24180f";  // çukur toprağı: arka (gölgeli) kenar
    const PIT_SOIL_MID = "#3d2b1d";
    const PIT_SOIL_FRONT = "#56402c"; // ön kenar
    const OCC_DILATE = 2;
    const OCC_EXTRA = 8;
    const BIG_VARIANT_OVER = 1700;
    const CLICK_SLOP = 6;
    const NAME_FONT_RATIO = 0.0095; // ad yazısı = kutu genişliği × oran, 11–15 px
    const NAME_FONT_MIN = 11;
    const NAME_FONT_MAX = 15;
    const NAME_SMALL = 0.85;        // siluete sığmayan adlar için küçültme
    const NAME_SMALL_MIN = 10;
    const NAME_GAP = 3;             // adlar arası en az boşluk (px)
    const NAME_COMPACT_BELOW = 700; // kutu bundan darsa (mobil) yalnızca siluetine sığan büyük ilçelerin adı yazılır
    // Görev kartları: haritanın dışındaki boşlukta, ilçeye çizgiyle bağlı.
    const TASK_W_RATIO = 0.13;      // kart genişliği = kutu genişliği × oran
    const TASK_W_MIN = 168;
    const TASK_W_MAX = 224;
    const TASK_MINI_MIN = 112;      // yer çok darsa küçük kart
    const TASK_MARGIN = 16;         // sayfa kenarı
    const TASK_GAP = 10;            // kartlar arası
    const TASK_CLEAR = 10;          // kart ile harita / bilgi kutusu arası
    const TASK_MASK_W = 400;        // harita izinin tarandığı küçük raster

    const root = document.getElementById("teskilat-map-25d");
    if (!root) return;
    const frame = root.querySelector(".tm25__frame");
    const ground = root.querySelector(".tm25__ground");
    const mapImg = root.querySelector(".tm25__map");
    const baseImg = root.querySelector(".tm25__base");
    if (!frame || !ground || !mapImg) return;
    const base = root.getAttribute("data-base") || "/img/map/";

    const motionQuery = window.matchMedia("(prefers-reduced-motion: reduce)");
    let reduced = motionQuery.matches;
    const onMotion = (event) => { reduced = event.matches; };
    if (motionQuery.addEventListener) motionQuery.addEventListener("change", onMotion);
    else if (motionQuery.addListener) motionQuery.addListener(onMotion);
    const lowPower = (navigator.hardwareConcurrency || 4) < 4;

    const riseEase = bezier(0.35, 0.1, 0.25, 1.1);
    const riseEaseReduced = bezier(0.35, 0.1, 0.25, 1);
    const landEase = bezier(0.4, 0, 1, 1);

    document.documentElement.classList.add("teskilat-map-page");
    syncNavHeight();
    window.addEventListener("resize", syncNavHeight);

    const dialogs = readDialogs();

    let W = 3200;
    let H = 1800;
    let sizes = [W];
    let variant = 0;
    let districts = [];
    const bySlug = Object.create(null);
    let frameW = 0;
    let frameH = 0;
    let scale = 1;
    let dpr = 1;

    let hoverSlug = null;
    let fx = null;
    let fxCtx = null;
    let fxDirty = false;
    let names = null;
    let leaders = null;
    let tasks = null;
    let links = null;
    let mapMask = null;
    let taskPlan = null;
    const particles = [];
    const shakes = [];
    let shakeX = 0;
    let shakeY = 0;
    let rafId = 0;
    let lastNow = 0;

    fetch(base + "districts.json", { credentials: "same-origin" })
        .then((response) => {
            if (!response.ok) throw new Error("districts.json " + response.status);
            return response.json();
        })
        .then(init)
        .catch((error) => {
            // Harita statik görüntü olarak kalır.
            if (window.console) console.warn("teskilat-map-25d:", error);
        });

    // ---------------------------------------------------------------- kurulum

    function init(data) {
        W = data.width || W;
        H = data.height || H;
        sizes = Array.isArray(data.sizes) && data.sizes.length ? data.sizes.slice() : [W];
        const list = Array.isArray(data.districts) ? data.districts : [];

        const layers = el("div", "tm25__layers");
        fx = el("canvas", "tm25__fx");
        fx.setAttribute("aria-hidden", "true");
        fxCtx = fx.getContext("2d");
        const overlay = el("div", "tm25__overlay");
        overlay.setAttribute("aria-hidden", "true");
        const keys = el("div", "tm25__keys");
        keys.setAttribute("role", "group");
        keys.setAttribute("aria-label", "İlçeler");
        names = el("div", "tm25__names");
        names.setAttribute("aria-hidden", "true");
        leaders = svg("svg", { class: "tm25__leaders" });
        names.append(leaders);
        tasks = el("div", "tm25__tasks");
        tasks.setAttribute("role", "group");
        tasks.setAttribute("aria-label", "Aktif görevler");
        links = svg("svg", { class: "tm25__links", "aria-hidden": "true", focusable: "false" });
        tasks.append(links);
        frame.append(layers, fx, names, overlay);
        root.append(tasks, keys);

        districts = list.map(makeDistrict).filter(Boolean);
        // Derinlik: ekranda daha aşağıdaki (öndeki) ilçe üstte çizilir.
        districts
            .slice()
            .sort((a, b) => a.centroid[1] - b.centroid[1])
            .forEach((d, i) => { d.group.style.zIndex = String(i + 1); });

        districts.forEach((d) => {
            bySlug[d.slug] = d;
            layers.append(d.group);
            overlay.append(d.hl, d.label);
            names.append(d.nameEl);
            leaders.append(d.leader);
        });
        districts
            .slice()
            .sort((a, b) => a.name.localeCompare(b.name, "tr"))
            .forEach((d) => keys.append(d.key));

        measure();
        layoutNames();
        if (document.fonts && document.fonts.ready) document.fonts.ready.then(relayout);
        if (window.ResizeObserver) {
            const sizes = new ResizeObserver(onResize);
            sizes.observe(frame);
            sizes.observe(root);
        } else {
            window.addEventListener("resize", onResize);
        }
        Promise.all([whenLoaded(mapImg), whenLoaded(baseImg)]).then(() => {
            mapMask = readMapMask();
            layoutTasks();
        });
        // Pencerede görev biter / silinir / askıya alınır / geri dönerse kart anında güncellenir.
        document.addEventListener("teskilat:tasks", (event) => {
            const detail = event.detail || {};
            const d = bySlug[detail.slug];
            if (!d) return;
            if (detail.district) dialogs[d.slug] = detail.district;
            d.stateEl.textContent = gorevOzet(dialogs[d.slug]);
            refreshTasks();
        });

        bindPointer();
        document.addEventListener("visibilitychange", () => {
            if (document.hidden) stopLoop();
            else kick();
        });

        if (document.readyState === "complete") startPreload();
        else window.addEventListener("load", startPreload, { once: true });
    }

    function makeDistrict(raw) {
        if (!raw || !raw.slug) return null;
        const parts = (raw.parts && raw.parts.length ? raw.parts : [raw.polygon]).filter((r) => r && r.length >= 3);
        if (!parts.length) return null;
        const holes = (raw.holes || []).filter((r) => r && r.length >= 3);
        const rings = parts.concat(holes);
        const bbox = [Infinity, Infinity, -Infinity, -Infinity];
        parts.forEach((ring) => ring.forEach((p) => {
            if (p[0] < bbox[0]) bbox[0] = p[0];
            if (p[1] < bbox[1]) bbox[1] = p[1];
            if (p[0] > bbox[2]) bbox[2] = p[0];
            if (p[1] > bbox[3]) bbox[3] = p[1];
        }));
        let area = 0;
        parts.forEach((ring) => { area += Math.abs(ringArea(ring)); });
        holes.forEach((ring) => { area -= Math.abs(ringArea(ring)); });

        const dialog = dialogs[raw.slug];
        const name = (dialog && dialog.name) || raw.name || raw.slug;
        const centroid = raw.centroid || [(bbox[0] + bbox[2]) / 2, (bbox[1] + bbox[3]) / 2];
        const label = raw.label || centroid;
        const pathData = rings
            .map((ring) => "M" + ring.map((p) => p[0] + " " + p[1]).join("L") + "Z")
            .join("");

        const d = {
            slug: raw.slug,
            name: name,
            parts: parts,
            rings: rings,
            bbox: bbox,
            area: area,
            centroid: centroid,
            lift: raw.lift_px || Math.round(H * 0.03),
            labelPt: label,
            labelR: typeof raw.label_radius === "number" ? raw.label_radius : 0,
            pathData: pathData,
            outlineData: raw.outline && raw.outline.length >= 3
                ? "M" + raw.outline.map((p) => p[0] + " " + p[1]).join("L") + "Z"
                : null,
            state: "idle",
            wanted: false,
            u: 0,
            u0: 0,
            float: 0,
            t0: 0,
            tAir: 0,
            nextSpill: 0,
            loading: null,
            ready: null,
            failed: false,
            edges: null,
        };

        // Katman grubu (ilk istekleri tetiklememek için src yok).
        d.group = el("div", "tm25__d");
        d.group.hidden = true;
        d.pit = img("tm25__pit");
        d.shadowWrap = el("div", "tm25__shadow-wrap");
        d.shadow = el("div", "tm25__lift-shadow");
        const sw = clamp((bbox[2] - bbox[0]) * 0.55, 60, 620);
        const sh = sw * 0.32;
        d.shadow.style.left = pct((centroid[0] - sw / 2) / W);
        d.shadow.style.top = pct((centroid[1] - sh / 2) / H);
        d.shadow.style.width = pct(sw / W);
        d.shadow.style.height = pct(sh / H);
        d.shadowWrap.append(d.shadow);
        d.full = img("tm25__full");
        d.occ = img("tm25__occ");
        d.occ.hidden = true;
        // Çukur: ilçenin söküldüğü yerde koyu, dokulu toprak (JS'te üretilir).
        d.soil = img("tm25__soil");
        // full'un dilimin altında kalan derin duvarları: zeminde kalan toprak gövde (il sınırında kesik duvar).
        d.walls = img("tm25__walls");
        d.group.append(d.soil, d.pit, d.walls, d.shadowWrap, d.full, d.occ);

        // Vurgu.
        d.hl = svg("svg", { class: "tm25__hl", viewBox: "0 0 " + W + " " + H, preserveAspectRatio: "none", focusable: "false" });
        d.hl.append(svg("path", { d: pathData }));

        // Etiket kartı.
        d.label = el("div", "tm25__label");
        d.label.style.left = pct(label[0] / W);
        d.label.style.top = pct(label[1] / H);
        const card = el("div", "teskilat-map__card");
        const cardName = el("p", "teskilat-map__card-name");
        cardName.textContent = name;
        const cardState = el("p", "teskilat-map__card-state");
        cardState.textContent = gorevOzet(dialog);
        card.append(cardName, cardState);
        d.label.append(card);
        d.stateEl = cardState;

        // Harita üstündeki ad yazısı (+ sığmazsa dışarı alan kısa çizgi).
        d.nameEl = el("div", "tm25__name");
        d.nameEl.textContent = name;
        d.leader = svg("g", { class: "tm25__leader" });
        d.leaderLine = svg("line", {});
        d.leaderDot = svg("circle", { r: "1.5" });
        d.leader.append(d.leaderLine, d.leaderDot);
        d.leader.style.display = "none";

        // Klavye düğmesi.
        d.key = el("button", "tm25__key");
        d.key.type = "button";
        d.key.setAttribute("aria-label", name);
        d.key.textContent = name;
        d.key.addEventListener("focus", () => setHover(d.slug));
        d.key.addEventListener("blur", () => { if (hoverSlug === d.slug) setHover(null); });
        d.key.addEventListener("click", () => select(d.slug));

        const cx = d.centroid[0] - W / 2;
        const cy = d.centroid[1] - H / 2;
        d.score = area / (1 + Math.hypot(cx, cy) / (W * 0.2));
        return d;
    }

    // ---------------------------------------------------------------- yükleme

    function pickVariant() {
        if (variant) return variant;
        // Tarayıcının srcset'ten seçtiği sürümle tutarlı kal (naturalWidth, 1700w tanımı yüzünden
        // gerçek piksel genişliği değildir; dosya adına bakılır).
        const current = mapImg.currentSrc || "";
        const small = sizes.filter((s) => s !== W).find((s) => current.indexOf("-" + s + ".webp") >= 0);
        if (small) {
            variant = small;
        } else if (current) {
            variant = W;
        } else {
            const small = Math.min.apply(null, sizes);
            const want = frameW * Math.min(window.devicePixelRatio || 1, 3);
            variant = want > BIG_VARIANT_OVER ? Math.max.apply(null, sizes) : small;
        }
        return variant;
    }

    function src(name) {
        const v = pickVariant();
        return base + name + (v === W ? "" : "-" + v) + ".webp";
    }

    let queue = [];
    let inflight = 0;

    function startPreload() {
        queue = districts.slice().sort((a, b) => b.score - a.score);
        idle(pump);
    }

    function pump() {
        while (inflight + 2 <= MAX_REQUESTS && queue.length) {
            const d = queue.shift();
            if (d.loading) continue;
            inflight += 2;
            load(d, false)
                .then(whenQuiet)
                .then(() => prepare(d))
                .catch(() => {})
                .then(() => {
                    inflight -= 2;
                    idle(pump);
                });
        }
    }

    // Arka plan hazırlığı (maske üretimi) imleç haritada gezinirken ya da animasyon sürerken bekler;
    // yoksa ilk saniyelerde kalkışı takıyor. Üzerine gelinen ilçe beklemeden hazırlanır.
    const QUIET_MS = 500;
    let lastMove = -QUIET_MS;
    root.addEventListener("pointermove", () => { lastMove = performance.now(); }, { passive: true });

    function whenQuiet() {
        return new Promise((resolve) => {
            const check = () => {
                if (!hoverSlug && performance.now() - lastMove >= QUIET_MS && !busy()) idle(resolve);
                else setTimeout(check, 200);
            };
            check();
        });
    }

    function load(d, urgent) {
        if (!d.loading) {
            const prio = urgent ? "high" : "low";
            d.loading = Promise.all([fetchImg(d.pit, src(d.slug + "_pit"), prio), fetchImg(d.full, src(d.slug + "_full"), prio)]);
            d.loading.catch(() => { d.failed = true; });
        }
        return d.loading;
    }

    function fetchImg(image, url, prio) {
        return new Promise((resolve, reject) => {
            image.onload = () => resolve();
            image.onerror = () => reject(new Error(url));
            try { image.fetchPriority = prio; } catch (e) { /* eski tarayıcı */ }
            image.src = url;
            if (image.complete && image.naturalWidth) resolve();
        });
    }

    function prepare(d) {
        if (!d.ready) {
            d.ready = load(d, true).then(() => buildMasks(d));
            d.ready.catch(() => { d.failed = true; });
        }
        return d.ready;
    }

    function decodeAll(d) {
        const list = [d.soil, d.pit, d.full, d.walls];
        if (!d.occ.hidden) list.push(d.occ);
        return Promise.all(list.map((image) => (image.decode ? image.decode().catch(() => {}) : null)));
    }

    // pit maskesi: siluet ⊕ 4 px. occluder maskesi: (önde kalan bölge) ∩ (full alfa izi ⊕ 2 px, lift + 8 yukarı süpürülmüş).
    function buildMasks(d) {
        const vw = pickVariant();
        const vh = Math.round((H * vw) / W);
        const k = vw / W;
        const b = d.bbox;
        const x0 = clamp(Math.floor((b[0] - 160) * k), 0, vw);
        const x1 = clamp(Math.ceil((b[2] + 160) * k), 0, vw);
        const y0 = clamp(Math.floor((b[1] - d.lift - 80) * k), 0, vh);
        const y1 = clamp(Math.ceil((b[3] + 520) * k), 0, vh);
        const rw = x1 - x0;
        const rh = y1 - y0;
        if (rw <= 0 || rh <= 0) return Promise.resolve();
        const path = new Path2D(d.pathData);

        const work = canvas(rw, rh);
        const ctx = work.getContext("2d", { willReadFrequently: true });
        ctx.drawImage(d.full, -x0, -y0, vw, vh);
        const fa = ctx.getImageData(0, 0, rw, rh).data;
        ctx.clearRect(0, 0, rw, rh);
        ctx.setTransform(k, 0, 0, k, -x0, -y0);
        ctx.fillStyle = "#000";
        ctx.fill(path, "evenodd");
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        const sa = ctx.getImageData(0, 0, rw, rh).data;
        let oa = null;
        if (d.outlineData) {
            ctx.clearRect(0, 0, rw, rh);
            ctx.setTransform(k, 0, 0, k, -x0, -y0);
            ctx.fill(new Path2D(d.outlineData));
            ctx.setTransform(1, 0, 0, 1, 0, 0);
            oa = ctx.getImageData(0, 0, rw, rh).data;
        }
        const slab = Math.round(SLAB_PX * k);
        const slabData = new Uint8ClampedArray(rw * rh * 4);
        const wallData = new Uint8ClampedArray(rw * rh * 4);

        const n = rw * rh;
        const S = new Uint8Array(n);
        const F = new Uint8Array(n);
        for (let i = 0; i < n; i++) {
            S[i] = sa[i * 4 + 3] >= 128 ? 1 : 0;
            F[i] = fa[i * 4 + 3] > 0 ? 1 : 0;
        }
        const Fd = dilate(F, rw, rh, Math.max(1, Math.round(OCC_DILATE * k)));
        const reach = Math.round((d.lift + OCC_EXTRA) * k);
        const occData = new Uint8ClampedArray(n * 4);
        const colR = new Uint8Array(rh);
        const edges = [];
        let any = false;
        for (let x = 0; x < rw; x++) {
            let bottom = -1;
            let top = -1;
            for (let y = 0; y < rh; y++) {
                const i = y * rw + x;
                if (S[i]) bottom = y;
                if (oa && oa[i * 4 + 3] >= 128) top = y;
            }
            // Dilim: üst yüzeyin (outline) bu sütundaki alt kenarı + SLAB_PX. Outline yoksa siluet.
            const base = top >= 0 ? top : bottom;
            const cut = base >= 0 ? Math.min(rh - 1, base + slab) : -1;
            let slabBottom = -1;
            for (let y = 0; y < rh; y++) {
                const i = y * rw + x;
                if (y <= cut) {
                    slabData[i * 4 + 3] = 255;
                    if (F[i]) slabBottom = y;
                } else {
                    wallData[i * 4 + 3] = 255;
                }
            }
            const edge = slabBottom >= 0 && bottom >= 0 ? Math.min(slabBottom, bottom) : bottom;
            if (edge >= 0) edges.push((x0 + x + 0.5) / k, (y0 + edge + 1) / k);
            let last = Infinity;
            for (let y = rh - 1; y >= 0; y--) {
                if (Fd[y * rw + x]) last = y;
                colR[y] = last - y <= reach ? 1 : 0;
            }
            let seen = false;
            for (let y = 0; y < rh; y++) {
                const i = y * rw + x;
                const s = S[i];
                const front = bottom < 0 ? true : !s && seen;
                if (s) seen = true;
                if (front && colR[y]) {
                    occData[i * 4 + 3] = 255;
                    any = true;
                }
            }
        }
        d.edges = new Float32Array(edges);

        const pitCanvas = canvas(rw, rh);
        const pctx = pitCanvas.getContext("2d");
        pctx.setTransform(k, 0, 0, k, -x0, -y0);
        pctx.fillStyle = "#000";
        pctx.strokeStyle = "#000";
        pctx.lineJoin = "round";
        pctx.lineWidth = PIT_DILATE * 2;
        pctx.fill(path, "evenodd");
        pctx.stroke(path);
        const cutCanvas = canvas(rw, rh);
        const cctx = cutCanvas.getContext("2d");
        cctx.setTransform(k, 0, 0, k, -x0, -y0);
        cctx.fillStyle = "#000";
        cctx.strokeStyle = "#000";
        cctx.lineJoin = "round";
        cctx.lineWidth = CUT_DILATE * 2;
        cctx.fill(path, "evenodd");
        cctx.stroke(path);
        const baseCutCanvas = canvas(rw, rh);
        const bctx = baseCutCanvas.getContext("2d");
        bctx.setTransform(k, 0, 0, k, -x0, -y0);
        bctx.fillStyle = "#000";
        bctx.strokeStyle = "#000";
        bctx.lineJoin = "round";
        bctx.fill(path, "evenodd");
        bctx.globalCompositeOperation = "destination-out";
        bctx.lineWidth = BASE_CUT_ERODE * 2;
        bctx.stroke(path);

        // Toprak, siluetin biraz içiyle sınırlı: il dış kenarında bekleme anında koyu çizgi görünmesin.
        const soilCanvas = makeSoil(d, path, baseCutCanvas, rw, rh, x0, y0, k);

        let occCanvas = null;
        if (any) {
            occCanvas = canvas(rw, rh);
            occCanvas.getContext("2d").putImageData(new ImageData(occData, rw, rh), 0, 0);
        }
        const slabCanvas = canvas(rw, rh);
        slabCanvas.getContext("2d").putImageData(new ImageData(slabData, rw, rh), 0, 0);
        const wallCanvas = canvas(rw, rh);
        wallCanvas.getContext("2d").putImageData(new ImageData(wallData, rw, rh), 0, 0);
        const box = { x0: x0, y0: y0, rw: rw, rh: rh, vw: vw, vh: vh };
        return Promise.all([
            blobUrl(pitCanvas),
            occCanvas ? blobUrl(occCanvas) : null,
            blobUrl(slabCanvas),
            blobUrl(wallCanvas),
            blobUrl(cutCanvas),
            blobUrl(baseCutCanvas),
            blobUrl(soilCanvas),
        ]).then((urls) => {
            const ss = d.soil.style;
            ss.left = pct(x0 / vw);
            ss.top = pct(y0 / vh);
            ss.width = pct(rw / vw);
            ss.height = pct(rh / vh);
            if (urls[6]) d.soil.src = urls[6];
            setMask(d.pit, urls[0], box);
            d.pitMask = maskInfo(urls[4], box);
            d.baseMask = maskInfo(urls[5], box);
            setMask(d.full, urls[2], box);
            // Vurgu da yalnızca kalkan dilimi çevrelesin (zeminde kalan duvarların etrafı boş kalmasın).
            setMask(d.hl, urls[2], box);
            setMask(d.walls, urls[3], box);
            d.walls.src = d.full.currentSrc || d.full.src;
            if (urls[1]) {
                setMask(d.occ, urls[1], box);
                d.occ.hidden = false;
                return fetchImg(d.occ, src("map_full"), "low");
            }
            return null;
        });
    }

    // Söküm çukuru: arkadan öne açılan toprak rengi, tane dokusu, kesekler ve kenarlarda
    // yumuşak kararma; verilen maske (siluetin biraz içi) ile sınırlı.
    function makeSoil(d, path, clipCanvas, rw, rh, x0, y0, k) {
        const c = canvas(rw, rh);
        const g = c.getContext("2d");
        const top = d.bbox[1] * k - y0;
        const bottom = d.bbox[3] * k - y0;
        const grad = g.createLinearGradient(0, top, 0, bottom);
        grad.addColorStop(0, PIT_SOIL_TOP);
        grad.addColorStop(0.5, PIT_SOIL_MID);
        grad.addColorStop(1, PIT_SOIL_FRONT);
        g.fillStyle = grad;
        g.fillRect(0, 0, rw, rh);
        // Tane dokusu (sabit tohum: her açılışta aynı görünür).
        let seed = 0;
        for (let i = 0; i < d.slug.length; i++) seed = (seed * 31 + d.slug.charCodeAt(i)) >>> 0;
        const rnd = () => {
            seed = (seed * 1664525 + 1013904223) >>> 0;
            return seed / 4294967296;
        };
        const grains = Math.round((rw * rh) / 18);
        for (let i = 0; i < grains; i++) {
            const sz = (0.6 + rnd() * 1.6) * Math.max(1, k * 2);
            g.globalAlpha = 0.12 + rnd() * 0.22;
            g.fillStyle = rnd() < 0.5 ? (rnd() < 0.5 ? "#1a110a" : "#2b1d12") : SOIL[(rnd() * SOIL.length) | 0];
            g.fillRect(rnd() * rw, rnd() * rh, sz, sz);
        }
        // Kesekler: biraz daha iri, üstü açık altı koyu.
        const clods = Math.round((rw * rh) / 1400);
        for (let i = 0; i < clods; i++) {
            const x = rnd() * rw;
            const y = rnd() * rh;
            const r = (1 + rnd() * 1.6) * Math.max(1, k * 2);
            g.globalAlpha = 0.3;
            g.fillStyle = "#150d07";
            g.beginPath();
            g.ellipse(x + r * 0.3, y + r * 0.35, r, r * 0.6, 0, 0, Math.PI * 2);
            g.fill();
            g.globalAlpha = 0.28;
            g.fillStyle = rnd() < 0.6 ? "#4e3620" : "#6b4a2b";
            g.beginPath();
            g.ellipse(x, y, r, r * 0.6, 0, 0, Math.PI * 2);
            g.fill();
        }
        // Kenarlarda kararma (ambient occlusion): giderek incelen yarı saydam konturlar.
        g.globalAlpha = 1;
        g.setTransform(k, 0, 0, k, -x0, -y0);
        g.lineJoin = "round";
        g.strokeStyle = "rgba(8, 5, 2, 0.11)";
        [46, 34, 25, 18, 12, 7, 4].forEach((w) => {
            g.lineWidth = w;
            g.stroke(path);
        });
        // Oyulan bölgeyle sınırla.
        g.setTransform(1, 0, 0, 1, 0, 0);
        g.globalCompositeOperation = "destination-in";
        g.drawImage(clipCanvas, 0, 0);
        return c;
    }

    function maskInfo(url, box) {
        const size = pct(box.rw / box.vw) + " " + pct(box.rh / box.vh);
        const px = box.vw > box.rw ? box.x0 / (box.vw - box.rw) : 0;
        const py = box.vh > box.rh ? box.y0 / (box.vh - box.rh) : 0;
        return url ? { url: url, size: size, pos: pct(px) + " " + pct(py) } : null;
    }

    function setMask(target, url, box) {
        if (!url) return;
        const size = pct(box.rw / box.vw) + " " + pct(box.rh / box.vh);
        const px = box.vw > box.rw ? box.x0 / (box.vw - box.rw) : 0;
        const py = box.vh > box.rh ? box.y0 / (box.vh - box.rh) : 0;
        const pos = pct(px) + " " + pct(py);
        const s = target.style;
        s.webkitMaskImage = s.maskImage = "url(" + url + ")";
        s.webkitMaskSize = s.maskSize = size;
        s.webkitMaskPosition = s.maskPosition = pos;
        s.webkitMaskRepeat = s.maskRepeat = "no-repeat";
        return { url: url, size: size, pos: pos };
    }

    // Aktif ilçelerin yeri map_full'dan oyulur: pit'in boş (saydam) kaldığı yerde alttaki
    // map_full'daki ilçenin kendisi görünmesin, delikten yalnızca masa + base_shadow görünsün.
    function cutGround() {
        const cuts = districts.filter((d) => d.pitMask && !d.group.hidden && d.state !== "fade");
        // base_shadow da oyulur: ilçenin altındaki zemin render'da tam gölgede (siyah); delikten
        // masa zemini ve yumuşak kalkış gölgesi görünsün.
        [[mapImg, "pitMask"], [baseImg, "baseMask"]].forEach(([target, key]) => {
            if (!target) return;
            const s = target.style;
            if (!cuts.length) {
                s.webkitMaskImage = s.maskImage = "";
                s.webkitMaskSize = s.maskSize = "";
                s.webkitMaskPosition = s.maskPosition = "";
                s.webkitMaskRepeat = s.maskRepeat = "";
                s.webkitMaskComposite = s.maskComposite = "";
                return;
            }
            // Katmanlar: tam opak zemin, ardından oyulacak bölgeler (kendi aralarında birleşim).
            s.webkitMaskImage = s.maskImage = ["linear-gradient(#000, #000)"].concat(cuts.map((d) => "url(" + d[key].url + ")")).join(", ");
            s.webkitMaskSize = s.maskSize = ["100% 100%"].concat(cuts.map((d) => d[key].size)).join(", ");
            s.webkitMaskPosition = s.maskPosition = ["0 0"].concat(cuts.map((d) => d[key].pos)).join(", ");
            s.webkitMaskRepeat = s.maskRepeat = "no-repeat";
            s.maskComposite = ["subtract"].concat(cuts.map(() => "add")).join(", ");
            s.webkitMaskComposite = ["source-out"].concat(cuts.map(() => "source-over")).join(", ");
        });
    }

    // ---------------------------------------------------------------- etkileşim

    function bindPointer() {
        let pending = null;
        let scheduled = false;
        let down = null;

        frame.addEventListener("pointermove", (event) => {
            if (event.pointerType !== "mouse") return;
            pending = event;
            if (scheduled) return;
            scheduled = true;
            requestAnimationFrame(() => {
                scheduled = false;
                const ev = pending;
                pending = null;
                if (!ev) return;
                const d = pickAt(ev);
                frame.style.cursor = d ? "pointer" : "default";
                aimHover(d ? d.slug : null);
            });
        });
        frame.addEventListener("pointerleave", (event) => {
            down = null;
            if (event.pointerType !== "mouse") return;
            pending = null;
            frame.style.cursor = "default";
            aimHover(null);
        });
        frame.addEventListener("pointerdown", (event) => {
            if (event.button !== undefined && event.button !== 0) return;
            const d = pickAt(event);
            down = { x: event.clientX, y: event.clientY, slug: d ? d.slug : null };
        });
        frame.addEventListener("pointercancel", () => { down = null; });
        frame.addEventListener("pointerup", (event) => {
            if (!down || (event.button !== undefined && event.button !== 0)) return;
            const start = down;
            down = null;
            if (Math.hypot(event.clientX - start.x, event.clientY - start.y) > CLICK_SLOP) return;
            const d = pickAt(event);
            const slug = d ? d.slug : null;
            if (event.pointerType === "mouse") {
                if (slug && slug === start.slug) select(slug);
                return;
            }
            // Dokunma: ilk dokunuş kaldırır, ikincisi seçer, boş alana dokunuş indirir.
            if (!slug) {
                setHover(null);
            } else if (slug === start.slug) {
                if (hoverSlug === slug) select(slug);
                else setHover(slug);
            }
        });
    }

    function pickAt(event) {
        const rect = frame.getBoundingClientRect();
        if (!rect.width || !rect.height) return null;
        const x = ((event.clientX - rect.left) / rect.width) * W;
        const y = ((event.clientY - rect.top) / rect.height) * H;
        // Havadaki ilçe kendi yükseltilmiş konumunda da yakalanır (üst kenarda titreme olmasın).
        for (let i = 0; i < districts.length; i++) {
            const d = districts[i];
            if (d.state !== "rise" && d.state !== "air") continue;
            const lifted = (d.u * d.lift * scale + d.float) / scale;
            if (lifted > 0.5 && inside(d, x, y + lifted)) return d;
        }
        for (let i = 0; i < districts.length; i++) {
            if (inside(districts[i], x, y)) return districts[i];
        }
        return null;
    }

    function inside(d, x, y) {
        const b = d.bbox;
        if (x < b[0] || x > b[2] || y < b[1] || y > b[3]) return false;
        let odd = false;
        const rings = d.rings;
        for (let r = 0; r < rings.length; r++) {
            const ring = rings[r];
            for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
                const xi = ring[i][0];
                const yi = ring[i][1];
                const xj = ring[j][0];
                const yj = ring[j][1];
                if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) odd = !odd;
            }
        }
        return odd;
    }

    // Fare için: hedef ilçe ancak imleç üzerinde kısa süre kalınca değişir.
    // Klavye, dokunma ve tıklama beklemeden setHover kullanır.
    let aimSlug = null;
    let inTimer = 0;
    let outTimer = 0;

    function aimHover(slug) {
        if (slug === aimSlug) return;
        aimSlug = slug;
        clearTimeout(inTimer);
        if (slug === hoverSlug) {
            clearTimeout(outTimer);
            outTimer = 0;
            return;
        }
        // Gecikme yoksa kalkış hemen olur. İniş sayacı buna eklenmez; yoksa ilçe kalkmadan iner.
        if (slug && HOVER_IN_MS <= 0) {
            setHover(slug);
            return;
        }
        if (slug) inTimer = setTimeout(() => setHover(slug), HOVER_IN_MS);
        if (hoverSlug && !outTimer) outTimer = setTimeout(() => setHover(null, true), HOVER_OUT_MS);
    }

    function setHover(slug, keepAim) {
        clearTimeout(outTimer);
        outTimer = 0;
        if (!keepAim) {
            clearTimeout(inTimer);
            aimSlug = slug;
        }
        if (slug === hoverSlug) return;
        hoverSlug = slug;
        sync();
    }

    function select(slug) {
        if (!slug || !bySlug[slug]) return;
        // Seçim kalıcı değil: ilçe yalnızca imleç/odak/dokunuş üzerindeyken havada kalır.
        if (hoverSlug !== slug) setHover(slug);
        openDistrict(slug);
        root.dispatchEvent(new CustomEvent("district:select", { bubbles: true, detail: { slug: slug } }));
    }

    function openDistrict(slug) {
        const api = window.TeskilatMerkez;
        if (!api) return;
        if (hasLive(dialogs[slug])) api.openLive(slug);
        else api.openArchive(slug);
    }

    function sync() {
        const cardSlug = hoverSlug;
        if (names) names.classList.toggle("has-active", !!cardSlug);
        districts.forEach((d) => {
            const want = d.slug === hoverSlug;
            // Havadaki ilçenin düz yazısı gizlenir, yerine kart çıkar.
            d.nameEl.classList.toggle("is-active", want);
            d.leader.classList.toggle("is-active", want);
            d.hl.classList.toggle("is-on", want);
            d.label.classList.toggle("is-on", d.slug === cardSlug);
            if (d.task) {
                d.task.card.classList.toggle("is-on", want);
                d.task.link.classList.toggle("is-on", want);
            }
            if (want && !d.wanted) {
                d.wanted = true;
                rise(d);
            } else if (!want && d.wanted) {
                d.wanted = false;
                land(d);
            }
        });
        apply(performance.now());
    }

    // ---------------------------------------------------------------- durum makinesi

    function rise(d) {
        if (d.state === "land" || d.state === "tremor" || d.state === "fade") {
            startRise(d);
            return;
        }
        d.state = "wait";
        // Görseller hazır değilse vurgu + etiket hemen görünür, kalkış yüklenince başlar.
        prepare(d)
            .then(() => decodeAll(d))
            .then(() => {
                if (d.wanted && d.state === "wait") startRise(d);
            })
            .catch(() => {
                if (d.state === "wait") d.state = "idle";
            });
    }

    function startRise(d) {
        const now = performance.now();
        const fromGround = d.state === "wait" || d.state === "idle";
        const height = currentHeight(d);
        d.u0 = d.lift ? height / (d.lift * scale) : 0;
        d.u = d.u0;
        d.float = 0;
        d.state = "rise";
        d.t0 = now;
        d.nextSpill = now + RISE_MS + SPILL_EVERY;
        if (d.group.hidden) {
            d.group.hidden = false;
            cutGround();
            void d.group.offsetWidth; // pit opaklık geçişi display:none'dan başlasın
        }
        d.group.classList.remove("is-fading");
        d.group.classList.add("is-active", "is-pit-on");
        cutGround();
        if (fromGround && !reduced) {
            addShake(now, SHAKE_MS, SHAKE_AMP, SHAKE_OSC);
            const n = Math.round((40 + Math.random() * 20) * (lowPower ? 0.5 : 1));
            spawnSoil(d, now, n, 260, 180);
        }
        kick();
    }

    function land(d) {
        if (d.state === "wait" || d.state === "idle") {
            hide(d);
            return;
        }
        if (d.state !== "rise" && d.state !== "air") return;
        // Aynı anda en fazla bir ilçe inişte.
        districts.forEach((other) => {
            if (other !== d && (other.state === "land" || other.state === "tremor" || other.state === "fade")) hide(other);
        });
        const height = currentHeight(d);
        d.u0 = d.lift ? height / (d.lift * scale) : 0;
        d.float = 0;
        d.state = "land";
        d.t0 = performance.now();
        kick();
    }

    function hide(d) {
        d.state = "idle";
        d.u = 0;
        d.u0 = 0;
        d.float = 0;
        d.group.hidden = true;
        cutGround();
        d.group.classList.remove("is-active", "is-pit-on", "is-fading");
        d.full.style.transform = "";
        d.pit.style.transform = "";
        d.occ.style.transform = "";
        d.walls.style.transform = "";
        d.soil.style.transform = "";
        d.shadowWrap.style.transform = "";
        d.shadow.style.opacity = "";
        d.shadow.style.transform = "";
        d.hl.style.transform = "";
        d.label.style.transform = "";
        aimLink(d, 0);
    }

    function currentHeight(d) {
        if (d.state === "rise" || d.state === "air" || d.state === "land") return d.u * d.lift * scale + d.float;
        return 0;
    }

    function step(d, now) {
        switch (d.state) {
            case "rise": {
                const p = (now - d.t0) / RISE_MS;
                const e = (reduced ? riseEaseReduced : riseEase)(Math.min(1, p));
                d.u = d.u0 + (1 - d.u0) * e;
                if (p >= 1) {
                    d.u = 1;
                    d.state = "air";
                    d.tAir = now;
                }
                break;
            }
            case "air": {
                d.u = 1;
                d.float = reduced ? 0 : FLOAT_AMP * Math.sin(((now - d.tAir) / FLOAT_PERIOD) * Math.PI * 2);
                if (!reduced && d.slug === hoverSlug && now >= d.nextSpill) {
                    d.nextSpill = now + SPILL_EVERY;
                    const n = Math.round((6 + Math.random() * 4) * (lowPower ? 0.5 : 1));
                    spawnSoil(d, now, n, 220, 0);
                }
                break;
            }
            case "land": {
                const p = (now - d.t0) / LAND_MS;
                d.u = d.u0 * (1 - landEase(Math.min(1, p)));
                if (p >= 1) {
                    d.u = 0;
                    d.t0 = now;
                    if (reduced) {
                        d.state = "fade";
                        d.group.classList.add("is-fading");
                        cutGround();
                    } else {
                        d.state = "tremor";
                        addShake(now, TREMOR_MS, TREMOR_AMP, TREMOR_OSC);
                        spawnDust(d, now);
                    }
                }
                break;
            }
            case "tremor":
                if (now - d.t0 >= TREMOR_MS) {
                    d.state = "fade";
                    d.t0 = now;
                    d.group.classList.add("is-fading");
                    cutGround();
                }
                break;
            case "fade":
                if (now - d.t0 >= FADE_MS) hide(d);
                break;
            default:
                break;
        }
    }

    // ---------------------------------------------------------------- döngü

    function kick() {
        if (rafId || document.hidden) return;
        lastNow = performance.now();
        rafId = requestAnimationFrame(tick);
    }

    function stopLoop() {
        if (rafId) cancelAnimationFrame(rafId);
        rafId = 0;
    }

    function tick(now) {
        rafId = 0;
        const dt = Math.min(0.05, Math.max(0, (now - lastNow) / 1000));
        lastNow = now;
        districts.forEach((d) => step(d, now));
        updateShake(now);
        updateParticles(now, dt);
        apply(now);
        drawParticles();
        if (busy()) rafId = requestAnimationFrame(tick);
    }

    function busy() {
        if (particles.length || shakes.length || fxDirty) return true;
        for (let i = 0; i < districts.length; i++) {
            const s = districts[i].state;
            if (s === "rise" || s === "land" || s === "tremor" || s === "fade") return true;
            if (s === "air" && !reduced) return true;
        }
        return false;
    }

    function apply() {
        const shaking = shakeX !== 0 || shakeY !== 0;
        const g = shaking ? "translate3d(" + shakeX.toFixed(2) + "px," + shakeY.toFixed(2) + "px,0)" : "";
        ground.style.transform = g;
        ground.classList.toggle("is-shaking", shaking);
        if (names) names.style.transform = g;
        districts.forEach((d) => {
            if (d.state === "idle") return;
            const h = currentHeight(d);
            const lifted = "translate3d(0," + (-h).toFixed(2) + "px,0)";
            d.hl.style.transform = lifted;
            d.label.style.transform = lifted;
            aimLink(d, h);
            if (d.state === "wait") return;
            d.pit.style.transform = g;
            d.occ.style.transform = g;
            d.walls.style.transform = g;
            d.soil.style.transform = g;
            d.shadowWrap.style.transform = g;
            // İnişten sonraki sarsıntıda full artık zeminin parçası.
            d.full.style.transform = d.state === "tremor" || d.state === "fade" ? g : lifted;
            const t = clamp(d.u, 0, 1.2);
            d.shadow.style.opacity = (Math.min(1, t) * 0.85).toFixed(3);
            d.shadow.style.transform = "scale(" + (0.7 + 0.3 * t).toFixed(3) + ")";
        });
    }

    function addShake(now, duration, amp, osc) {
        if (reduced) return;
        shakes.push({ t0: now, duration: duration, amp: amp, osc: osc, phase: Math.random() * Math.PI * 2 });
        kick();
    }

    function updateShake(now) {
        shakeX = 0;
        shakeY = 0;
        for (let i = shakes.length - 1; i >= 0; i--) {
            const s = shakes[i];
            const p = (now - s.t0) / s.duration;
            if (p >= 1) {
                shakes.splice(i, 1);
                continue;
            }
            const decay = Math.pow(1 - p, 1.6);
            const w = p * s.osc * Math.PI * 2;
            shakeX += s.amp * decay * Math.sin(w + s.phase);
            shakeY += s.amp * 0.45 * decay * Math.sin(w * 1.3 + s.phase * 0.7);
        }
    }

    // ---------------------------------------------------------------- parçacıklar

    function quad(size) {
        const pts = [];
        for (let i = 0; i < 4; i++) {
            const a = (i / 4) * Math.PI * 2 + (Math.random() - 0.5) * 0.9;
            const r = (size / 2) * (0.65 + Math.random() * 0.45);
            pts.push(Math.cos(a) * r, Math.sin(a) * r);
        }
        return pts;
    }

    function edgePoint(d) {
        const e = d.edges;
        if (!e || !e.length) return null;
        const i = Math.floor(Math.random() * (e.length / 2)) * 2;
        return [e[i] * scale, e[i + 1] * scale];
    }

    function spawnSoil(d, now, count, spread, stickMax) {
        if (reduced || !d.edges) return;
        for (let i = 0; i < count && particles.length < MAX_PARTICLES; i++) {
            const at = edgePoint(d);
            if (!at) return;
            const size = 2 + Math.random() * 3;
            particles.push({
                kind: "soil",
                d: d,
                x: at[0] + (Math.random() - 0.5) * 2,
                y: at[1],
                floor: at[1] + Math.random() * 3,
                born: now + Math.random() * spread,
                release: 0,
                stick: Math.random() * stickMax,
                jitter: Math.random() * 2.5,
                vx: 0,
                vy: 0,
                rot: Math.random() * Math.PI,
                vr: (Math.random() - 0.5) * 6,
                size: size,
                pts: quad(size),
                color: SOIL[(Math.random() * SOIL.length) | 0],
                phase: "wait",
                end: 0,
                alpha: 1,
                scale: 1,
            });
        }
        kick();
    }

    function spawnDust(d, now) {
        if (reduced || !d.edges) return;
        const count = 15 + Math.floor(Math.random() * 6);
        for (let i = 0; i < count && particles.length < MAX_PARTICLES; i++) {
            const at = edgePoint(d);
            if (!at) return;
            const size = 2 + Math.random() * 3;
            const side = Math.random() < 0.5 ? -1 : 1;
            particles.push({
                kind: "dust",
                x: at[0],
                y: at[1] - Math.random() * 2,
                vx: side * (40 + Math.random() * 80),
                vy: -(6 + Math.random() * 22),
                rot: Math.random() * Math.PI,
                vr: (Math.random() - 0.5) * 3,
                size: size,
                pts: quad(size),
                color: DUST[(Math.random() * DUST.length) | 0],
                born: now,
                life: 480 + Math.random() * 260,
                alpha: 0.7,
                scale: 1,
            });
        }
        kick();
    }

    function updateParticles(now, dt) {
        for (let i = particles.length - 1; i >= 0; i--) {
            const p = particles[i];
            if (p.kind === "dust") {
                const t = (now - p.born) / p.life;
                if (t >= 1) {
                    particles.splice(i, 1);
                    continue;
                }
                const drag = Math.exp(-3.2 * dt);
                p.vx *= drag;
                p.vy = p.vy * drag + 60 * dt;
                p.x += p.vx * dt;
                p.y += p.vy * dt;
                p.rot += p.vr * dt;
                p.alpha = 0.7 * (1 - t);
                p.scale = 1 + t * 0.8;
                continue;
            }
            if (p.phase === "wait") {
                if (now < p.born) continue;
                p.phase = "stick";
                p.release = now + p.stick;
            }
            if (p.phase === "stick") {
                // Yükselen bloğun alt kenarına yapışık.
                p.y = p.floor - currentHeight(p.d) - p.jitter;
                if (now >= p.release || p.d.state === "land" || p.d.state === "idle") {
                    p.phase = "fall";
                    p.vx = (Math.random() - 0.5) * 60;
                    p.vy = (Math.random() - 0.5) * 30;
                }
                continue;
            }
            if (p.phase === "fall") {
                p.vy += GRAVITY * dt;
                p.x += p.vx * dt;
                p.y += p.vy * dt;
                p.rot += p.vr * dt;
                if (p.y >= p.floor) {
                    p.y = p.floor;
                    p.phase = "die";
                    p.end = now;
                }
                continue;
            }
            // Pit tabanına değdi: küçülerek kaybolur.
            const k = 1 - (now - p.end) / 180;
            if (k <= 0) {
                particles.splice(i, 1);
                continue;
            }
            p.scale = k;
        }
    }

    function drawParticles() {
        if (!fxCtx) return;
        if (!particles.length && !fxDirty) return;
        fxCtx.setTransform(1, 0, 0, 1, 0, 0);
        fxCtx.clearRect(0, 0, fx.width, fx.height);
        fxDirty = false;
        for (let i = 0; i < particles.length; i++) {
            const p = particles[i];
            if (p.phase === "wait") continue;
            const s = p.scale * dpr;
            const c = Math.cos(p.rot) * s;
            const n = Math.sin(p.rot) * s;
            fxCtx.setTransform(c, n, -n, c, p.x * dpr, p.y * dpr);
            fxCtx.globalAlpha = p.alpha;
            fxCtx.fillStyle = p.color;
            const q = p.pts;
            fxCtx.beginPath();
            fxCtx.moveTo(q[0], q[1]);
            fxCtx.lineTo(q[2], q[3]);
            fxCtx.lineTo(q[4], q[5]);
            fxCtx.lineTo(q[6], q[7]);
            fxCtx.closePath();
            fxCtx.fill();
            fxDirty = true;
        }
        fxCtx.globalAlpha = 1;
    }

    // ---------------------------------------------------------------- boyut

    function measure() {
        frameW = frame.clientWidth;
        frameH = frame.clientHeight;
        scale = frameW / W || 1;
        dpr = Math.min(window.devicePixelRatio || 1, 2);
        if (fx) {
            const cw = Math.max(1, Math.round(frameW * dpr));
            const ch = Math.max(1, Math.round(frameH * dpr));
            if (fx.width !== cw || fx.height !== ch) {
                fx.width = cw;
                fx.height = ch;
            }
        }
    }

    function onResize() {
        const old = scale;
        measure();
        if (old !== scale && old > 0) {
            const r = scale / old;
            particles.forEach((p) => {
                p.x *= r;
                p.y *= r;
                if (p.floor) p.floor *= r;
            });
        }
        relayout();
        apply();
        fxDirty = true;
        drawParticles();
        syncNavHeight();
    }

    // ---------------------------------------------------------------- ilçe adları

    // Büyükten küçüğe: ad label noktasında siluete sığıyorsa ortalanır; sığmıyorsa biraz küçültülür;
    // yine sığmıyorsa kısa bir çizgiyle siluetin dışına, diğer adlara çakışmayacak yere alınır.
    function layoutNames() {
        if (!names || !frameW || !frameH) return;
        const fs = clamp(frameW * NAME_FONT_RATIO, NAME_FONT_MIN, NAME_FONT_MAX);
        const small = Math.max(NAME_SMALL_MIN, fs * NAME_SMALL) / fs;
        names.style.fontSize = fs.toFixed(2) + "px";
        districts.forEach((d) => {
            d.nameBox = null;
            d.nameEl.hidden = false;
            d.nameEl.style.fontSize = "";
        });
        const dims = districts.map((d) => [d.nameEl.offsetWidth, d.nameEl.offsetHeight]);
        const placed = [];
        const segments = [];
        const order = districts.map((d, i) => i).sort((a, b) => districts[b].labelR - districts[a].labelR);
        const points = districts.map((d) => [d.labelPt[0] * scale, d.labelPt[1] * scale]);

        order.forEach((i) => {
            const d = districts[i];
            const lx = points[i][0];
            const ly = points[i][1];
            for (const k of [1, small]) {
                const w = dims[i][0] * k;
                const h = dims[i][1] * k;
                const box = { x: lx - w / 2, y: ly - h / 2, w: w, h: h };
                if (insideFrame(box) && fitsIn(d, box) && isFree(box, placed) && !crossesAny(box, segments)) {
                    placeName(d, box, k, null, placed);
                    return;
                }
            }
            // Dar ekranda çizgiyle dışarı alma yok: sığmayan (küçük) ilçenin adı gizlenir,
            // dokununca kartta görünür.
            if (frameW < NAME_COMPACT_BELOW) {
                d.nameEl.hidden = true;
                d.leader.style.display = "none";
                return;
            }
            const w = dims[i][0] * small;
            const h = dims[i][1] * small;
            const r = d.labelR * scale;
            let best = null;
            for (let step = 0; step < 6; step++) {
                const dist = r + 6 + step * 8;
                for (let a = 0; a < 24; a++) {
                    const ang = (a / 24) * Math.PI * 2;
                    const ux = Math.cos(ang);
                    const uy = Math.sin(ang);
                    const ex = lx + ux * dist;
                    const ey = ly + uy * dist;
                    const box = { x: ex + ux * (w / 2) - w / 2, y: ey + uy * (h / 2) - h / 2, w: w, h: h };
                    if (!insideFrame(box) || !isFree(box, placed) || crossesAny(box, segments)) continue;
                    if (points.some((p, j) => j !== i && pointNear(box, p, 4))) continue;
                    // Çizgi başka bir çizgiyi ya da yerleşmiş bir adı kesmesin.
                    const seg = [lx, ly, ex, ey];
                    if (segments.some((o) => segCross(seg, o))) continue;
                    if (placed.some((o) => segHitsBox(seg, o))) continue;
                    // Siluetin dışı tercih edilir; diğer ilçelerin üstü serbest.
                    const score = dist + (touches(d, box) ? 1000 : 0);
                    if (!best || score < best.score) best = { box: box, score: score, ex: ex, ey: ey, ux: ux, uy: uy };
                }
            }
            if (best) {
                placeName(d, best.box, small, [lx, ly, best.ex - best.ux * 1.5, best.ey - best.uy * 1.5], placed);
                segments.push([lx, ly, best.ex, best.ey]);
            } else {
                d.nameEl.hidden = true; // yer yoksa gizle: çakışma olmasın (kart hover'da yine çıkar)
                d.leader.style.display = "none";
            }
        });
    }

    function placeName(d, box, k, line, placed) {
        d.nameEl.style.left = box.x.toFixed(1) + "px";
        d.nameEl.style.top = box.y.toFixed(1) + "px";
        d.nameEl.style.fontSize = k === 1 ? "" : k.toFixed(3) + "em";
        placed.push(box);
        if (!line) {
            d.nameBox = box;
            d.leader.style.display = "none";
            return;
        }
        d.leaderLine.setAttribute("x1", line[0].toFixed(1));
        d.leaderLine.setAttribute("y1", line[1].toFixed(1));
        d.leaderLine.setAttribute("x2", line[2].toFixed(1));
        d.leaderLine.setAttribute("y2", line[3].toFixed(1));
        d.leaderDot.setAttribute("cx", line[0].toFixed(1));
        d.leaderDot.setAttribute("cy", line[1].toFixed(1));
        d.leader.style.display = "";
    }

    // ---------------------------------------------------------------- görev kartları

    function relayout() {
        layoutNames();
        layoutTasks();
    }

    // Askıdaki görev panodan ayrıldığı için aktif sayılmaz.
    function activeTasks(slug) {
        const dialog = dialogs[slug];
        return ((dialog && dialog.live) || []).filter((task) => task && !task.suspended);
    }

    // Görev kümesi değişti: yer planı aynı kalır, yalnızca ilgili kart belirir ya da kaybolur.
    function refreshTasks() {
        const missing = districts.some((d) => activeTasks(d.slug).length && !(taskPlan && taskPlan.slots[d.slug]));
        if (missing) layoutTasks();
        else drawTasks();
    }

    function whenLoaded(image) {
        if (!image || (image.complete && image.naturalWidth)) return Promise.resolve();
        return new Promise((resolve) => {
            image.addEventListener("load", resolve, { once: true });
            image.addEventListener("error", resolve, { once: true });
        });
    }

    // Haritanın (duvarlar dahil) ve zemin gölgesinin kapladığı alan: 2 = harita, 1 = gölge, 0 = boş.
    function readMapMask() {
        const mw = TASK_MASK_W;
        const mh = Math.round((mw * H) / W);
        const read = (image) => {
            const ctx = canvas(mw, mh).getContext("2d", { willReadFrequently: true });
            try {
                ctx.drawImage(image, 0, 0, mw, mh);
                return ctx.getImageData(0, 0, mw, mh).data;
            } catch (error) {
                return null;
            }
        };
        const land = read(mapImg);
        const shade = baseImg ? read(baseImg) : null;
        const data = new Uint8Array(mw * mh);
        for (let i = 0; i < data.length; i++) {
            if (land && land[i * 4 + 3] > 24) data[i] = 2;
            else if (shade && shade[i * 4 + 3] > 70) data[i] = 1;
        }
        return { w: mw, h: mh, data: data };
    }

    function layoutTasks() {
        if (!tasks || !mapMask || !frameW) return;
        const view = {
            w: root.clientWidth,
            h: root.clientHeight,
            fx: frame.offsetLeft,
            fy: frame.offsetTop,
            blocks: [],
        };
        const origin = root.getBoundingClientRect();
        document.querySelectorAll(".teskilat-map__hud, .teskilat-board__alert").forEach((node) => {
            const r = node.getBoundingClientRect();
            if (r.width) view.blocks.push({ x: r.left - origin.left, y: r.top - origin.top, w: r.width, h: r.height });
        });
        links.setAttribute("viewBox", "0 0 " + view.w + " " + view.h);

        const active = districts.filter((d) => activeTasks(d.slug).length);
        const full = clamp(frameW * TASK_W_RATIO, TASK_W_MIN, TASK_W_MAX);
        const half = Math.floor((view.w - 2 * TASK_MARGIN - TASK_GAP) / 2);
        const normal = Math.min(full, Math.max(half, TASK_MINI_MIN));
        // Önce 17 ilçenin hepsine sabit yer ayrılır; sığmazsa yalnızca aktif olanlara,
        // o da sığmazsa kart küçültülür.
        const tries = [
            { width: normal, mini: false, list: districts },
            { width: normal, mini: false, list: active },
            { width: Math.min(normal, 150), mini: true, list: active },
            { width: TASK_MINI_MIN, mini: true, list: active },
        ];
        let best = null;
        for (const t of tries) {
            const height = taskHeight(t.width, t.mini);
            const slots = findSlots(view, t.width, height);
            const enough = slots.length >= t.list.length;
            if (!enough && (t.list === districts || (best && best.count >= slots.length))) continue;
            best = { count: slots.length, width: t.width, height: height, mini: t.mini, list: t.list.slice(0, slots.length), spots: slots };
            if (enough) break;
        }
        taskPlan = null;
        if (best) {
            taskPlan = { width: best.width, height: best.height, mini: best.mini, view: view, slots: assignSlots(view, best.list, best.spots) };
        }
        drawTasks();
    }

    // Tüm kartlar aynı yükseklikte; satırlar tek satıra kırpıldığı için örnek kart yeterli.
    function taskHeight(width, mini) {
        const probe = taskCard({ name: "İlçe", president: "Ad", archive: [] }, [{ title: "Görev", state: "Verildi", cable: "verildi", given: "01.01.2026", messages: [] }]);
        probe.classList.toggle("is-mini", mini);
        probe.style.width = width + "px";
        probe.style.visibility = "hidden";
        tasks.append(probe);
        const height = probe.offsetHeight;
        probe.remove();
        return height;
    }

    // Boş alan satır satır taranır; her boş aralığa sığdığı kadar kart yeri eşit aralıkla dizilir.
    function findSlots(view, w, h) {
        const out = [];
        const rows = Math.floor((view.h - 2 * TASK_MARGIN + TASK_GAP) / (h + TASK_GAP));
        if (rows < 1) return out;
        const stepY = rows > 1 ? (view.h - 2 * TASK_MARGIN - h) / (rows - 1) : 0;
        const mx = mapMask.w / frameW;
        const my = mapMask.h / frameH;
        const px = 4;
        const cols = Math.ceil(view.w / px);
        for (let r = 0; r < rows; r++) {
            const y = TASK_MARGIN + r * stepY;
            const land = new Uint8Array(cols);
            const shade = new Uint8Array(cols);
            const m0 = clamp(Math.floor((y - TASK_CLEAR - view.fy) * my), 0, mapMask.h);
            const m1 = clamp(Math.ceil((y + h + TASK_CLEAR - view.fy) * my), 0, mapMask.h);
            for (let c = 0; c < cols; c++) {
                const x = c * px;
                if (x < TASK_MARGIN || x + px > view.w - TASK_MARGIN + px) land[c] = 1;
                if (view.blocks.some((b) => x + px > b.x - TASK_CLEAR && x < b.x + b.w + TASK_CLEAR &&
                    y + h > b.y - TASK_CLEAR && y < b.y + b.h + TASK_CLEAR)) land[c] = 1;
                const from = Math.floor((x - TASK_CLEAR - view.fx) * mx);
                const to = Math.ceil((x + px + TASK_CLEAR - view.fx) * mx);
                for (let i = Math.max(0, from); i < Math.min(mapMask.w, to) && !land[c]; i++) {
                    for (let j = m0; j < m1; j++) {
                        const v = mapMask.data[j * mapMask.w + i];
                        if (v === 2) { land[c] = 1; break; }
                        if (v === 1) shade[c] = 1;
                    }
                }
            }
            let start = -1;
            for (let c = 0; c <= cols; c++) {
                if (c < cols && !land[c]) {
                    if (start < 0) start = c;
                    continue;
                }
                if (start < 0) continue;
                const x0 = Math.max(TASK_MARGIN, start * px);
                const x1 = Math.min(view.w - TASK_MARGIN, c * px);
                start = -1;
                const n = Math.floor((x1 - x0 + TASK_GAP) / (w + TASK_GAP));
                if (n < 1) continue;
                const room = x1 - x0 - n * w;
                for (let i = 0; i < n; i++) {
                    // Tek kart, aralığın sayfa kenarına bakan ucuna yaslanır.
                    const t = n > 1 ? i / (n - 1) : (x0 + x1) / 2 > view.w / 2 ? 1 : 0;
                    const x = x0 + i * w + room * t;
                    let dark = 0;
                    for (let k = Math.floor(x / px); k < Math.ceil((x + w) / px); k++) dark += shade[k] || 0;
                    out.push({ x: Math.round(x), y: Math.round(y), w: w, h: h, dark: (dark * px) / w });
                }
            }
        }
        return out;
    }

    // Çizginin ilçe ucu: ad yazısının karta bakan kenarı; ad yoksa etiket noktası.
    function linkFor(d, slot, view) {
        const ax = view.fx + d.labelPt[0] * scale;
        const ay = view.fy + d.labelPt[1] * scale;
        const dx = slot.x + slot.w / 2 - ax;
        const dy = slot.y + slot.h / 2 - ay;
        let x = ax;
        let y = ay;
        if (d.nameBox) {
            const hw = d.nameBox.w / 2 + 7;
            const hh = d.nameBox.h / 2 + 6;
            if (Math.abs(dx) / hw > Math.abs(dy) / hh) x += Math.sign(dx) * hw;
            else y += Math.sign(dy) * hh;
        }
        const inset = Math.min(18, slot.w / 4);
        // İlçe kartın altında / üstündeyse alt / üst kenardan, yanındaysa yan kenardan çıkar.
        if (y < slot.y || y > slot.y + slot.h) {
            return [x, y, clamp(x, slot.x + inset, slot.x + slot.w - inset), y < slot.y ? slot.y : slot.y + slot.h];
        }
        return [x, y, x < slot.x ? slot.x : slot.x + slot.w, clamp(y, slot.y + inset, slot.y + slot.h - inset)];
    }

    // Kısa, birbirini ve ilçe adlarını kesmeyen çizgiler: açgözlü başlangıç + yer değiştirme araması.
    // Rastgelelik yok; aynı ekran boyutunda sonuç hep aynıdır.
    function assignSlots(view, list, slots) {
        const n = list.length;
        const boxes = districts.filter((d) => d.nameBox).map((d) => ({
            slug: d.slug, x: view.fx + d.nameBox.x, y: view.fy + d.nameBox.y, w: d.nameBox.w, h: d.nameBox.h,
        }));
        const segs = list.map((d) => slots.map((slot) => linkFor(d, slot, view)));
        const base = list.map((d, i) => slots.map((slot, j) => {
            const s = segs[i][j];
            let cost = Math.hypot(s[2] - s[0], s[3] - s[1]) + slot.dark * 60;
            boxes.forEach((b) => { if (b.slug !== d.slug && segHitsBox(s, b)) cost += 70; });
            return cost;
        }));
        const at = new Array(n).fill(-1);
        const owner = new Array(slots.length).fill(-1);
        const pairs = [];
        for (let i = 0; i < n; i++) for (let j = 0; j < slots.length; j++) pairs.push([base[i][j], i, j]);
        pairs.sort((a, b) => a[0] - b[0] || a[1] - b[1] || a[2] - b[2]);
        pairs.forEach((p) => {
            if (at[p[1]] >= 0 || owner[p[2]] >= 0) return;
            at[p[1]] = p[2];
            owner[p[2]] = p[1];
        });
        const costOf = (i, skip) => {
            const s = segs[i][at[i]];
            let cost = base[i][at[i]];
            for (let o = 0; o < n; o++) {
                if (o === i || o === skip) continue;
                const other = segs[o][at[o]];
                if (segCross(s, other)) cost += 260;
                if (segHitsBox(s, slots[at[o]])) cost += 400;
                if (segHitsBox(other, slots[at[i]])) cost += 400;
            }
            return cost;
        };
        for (let pass = 0; pass < 20; pass++) {
            let moved = false;
            for (let i = 0; i < n; i++) {
                for (let j = 0; j < slots.length; j++) {
                    const from = at[i];
                    if (j === from) continue;
                    const o = owner[j];
                    const before = costOf(i, -1) + (o >= 0 ? costOf(o, i) : 0);
                    at[i] = j;
                    if (o >= 0) at[o] = from;
                    const after = costOf(i, -1) + (o >= 0 ? costOf(o, i) : 0);
                    if (after < before - 0.5) {
                        owner[j] = i;
                        owner[from] = o;
                        moved = true;
                    } else {
                        at[i] = from;
                        if (o >= 0) at[o] = j;
                    }
                }
            }
            if (!moved) break;
        }
        const out = {};
        list.forEach((d, i) => { out[d.slug] = { slot: slots[at[i]], line: segs[i][at[i]] }; });
        return out;
    }

    function taskCard(dialog, active) {
        const card = el("button", "tm25__task");
        card.type = "button";
        const line = (cls, text) => {
            const node = el("span", cls);
            node.textContent = text;
            return node;
        };
        const task = active[0];
        const head = el("span", "tm25__task-head");
        const marks = el("span", "tm25__task-marks");
        const state = line("tm25__task-state tm25__task-state--" + (task.cable === "suruyor" ? "suruyor" : "verildi"), task.state || "Verildi");
        marks.append(state);
        if (task.late) {
            card.classList.add("is-late");
            marks.append(line("tm25__task-state tm25__task-state--gecikti", "Gecikti"));
        }
        const unread = active.some((item) => (item.unread || 0) > 0);
        if (unread) {
            card.classList.add("is-unread");
            marks.append(line("tm25__task-state tm25__task-state--yeni", "yeni"));
        }
        head.append(line("tm25__task-name", dialog.name || ""), marks);

        const done = (dialog.archive || []).length;
        const about = [];
        if (dialog.president) about.push("Başkan: " + dialog.president);
        if (done) about.push(done + " görev bitti");
        else if (!dialog.president) about.push("Biten görev yok");

        const title = el("span", "tm25__task-title");
        title.append(line("tm25__task-title-text", task.title || "Görev"));
        if (active.length > 1) title.append(line("tm25__task-more", "+" + (active.length - 1)));

        const count = (task.messages || []).length;
        const meta = [];
        if (task.given) meta.push(task.given);
        if (task.due) meta.push(task.due);
        if (task.late) meta.push("Gecikti");
        meta.push(count ? count + " ileti" : "İleti yok");
        if (unread) meta.push("yeni");

        card.append(head, line("tm25__task-about", about.join(" · ")), title, line("tm25__task-meta", meta.join(" · ")));
        card.title = active.map((item) => item.title).filter(Boolean).join("\n");
        card.setAttribute("aria-label", [
            dialog.name, about.join(", "), "Görev: " + (task.title || ""), task.state, meta.join(", "),
            active.length > 1 ? "ve " + (active.length - 1) + " görev daha" : "",
        ].filter(Boolean).join(". "));
        return card;
    }

    function drawTasks() {
        districts.forEach((d) => {
            const active = activeTasks(d.slug);
            const spot = taskPlan && taskPlan.slots[d.slug];
            const old = d.task;
            if (!active.length || !spot) {
                if (old) {
                    old.card.remove();
                    old.link.remove();
                    d.task = null;
                }
                return;
            }
            const card = taskCard(dialogs[d.slug], active);
            card.classList.toggle("is-mini", taskPlan.mini);
            card.style.width = taskPlan.width + "px";
            card.style.left = spot.slot.x + "px";
            card.style.top = spot.slot.y + "px";
            bindTask(d, card);

            const link = svg("g", { class: "tm25__link" });
            const s = spot.line;
            const ends = { x1: s[2], y1: s[3], x2: s[0], y2: s[1] };
            const lines = ["tm25__link-under", "tm25__link-line"].map((cls) => svg("line", Object.assign({ class: cls }, ends)));
            const dot = svg("circle", { class: "tm25__link-dot", cx: s[0], cy: s[1], r: 4 });
            link.append(lines[0], lines[1], svg("circle", { class: "tm25__link-pin", cx: s[2], cy: s[3], r: 2.5 }), dot);

            if (old) {
                card.classList.add("is-still");
                old.card.replaceWith(card);
                old.link.replaceWith(link);
            } else {
                tasks.append(card);
                links.append(link);
            }
            d.task = { card: card, link: link, lines: lines, dot: dot, y: s[1], h: 0 };
            card.classList.toggle("is-on", d.slug === hoverSlug);
            link.classList.toggle("is-on", d.slug === hoverSlug);
            aimLink(d, currentHeight(d));
        });
    }

    function bindTask(d, card) {
        card.addEventListener("pointerenter", (event) => { if (event.pointerType === "mouse") aimHover(d.slug); });
        card.addEventListener("pointerleave", (event) => {
            if (event.pointerType === "mouse") aimHover(null);
        });
        card.addEventListener("focus", () => { if (card.matches(":focus-visible")) setHover(d.slug); });
        card.addEventListener("blur", () => { if (hoverSlug === d.slug && !card.matches(":hover")) setHover(null); });
        card.addEventListener("click", (event) => {
            // Fare / dokunma: odak karta geri dönüp ilçeyi havada bırakmasın.
            if (event.detail > 0) card.blur();
            openDistrict(d.slug);
            root.dispatchEvent(new CustomEvent("district:select", { bubbles: true, detail: { slug: d.slug } }));
        });
    }

    // Kart yerinde durur; çizginin yalnızca ilçe ucu havalanan ilçeyle birlikte kalkar.
    function aimLink(d, height) {
        const t = d.task;
        if (!t || t.h === height) return;
        t.h = height;
        const y = (t.y - height).toFixed(1);
        t.lines.forEach((line) => line.setAttribute("y2", y));
        t.dot.setAttribute("cy", y);
    }

    function boxSamples(box, inset) {
        const out = [];
        const x0 = box.x + inset;
        const y0 = box.y + inset;
        const x1 = box.x + box.w - inset;
        const y1 = box.y + box.h - inset;
        for (let t = 0; t <= 4; t++) {
            const x = x0 + ((x1 - x0) * t) / 4;
            out.push([x, y0], [x, y1]);
        }
        out.push([x0, (y0 + y1) / 2], [x1, (y0 + y1) / 2], [(x0 + x1) / 2, (y0 + y1) / 2]);
        return out;
    }

    function fitsIn(d, box) {
        const r = d.labelR * scale;
        if (Math.hypot(box.w / 2, box.h / 2) <= r) return true;
        return boxSamples(box, 0).every((p) => inside(d, p[0] / scale, p[1] / scale));
    }

    function touches(d, box) {
        return boxSamples(box, 0).some((p) => inside(d, p[0] / scale, p[1] / scale));
    }

    function insideFrame(box) {
        return box.x >= 2 && box.y >= 2 && box.x + box.w <= frameW - 2 && box.y + box.h <= frameH - 2;
    }

    function isFree(box, placed) {
        for (let i = 0; i < placed.length; i++) {
            const o = placed[i];
            if (box.x < o.x + o.w + NAME_GAP && o.x < box.x + box.w + NAME_GAP &&
                box.y < o.y + o.h + NAME_GAP && o.y < box.y + box.h + NAME_GAP) return false;
        }
        return true;
    }

    function crossesAny(box, segments) {
        return segments.some((s) => segHitsBox(s, box));
    }

    function segHitsBox(s, box) {
        for (let t = 0; t <= 12; t++) {
            const x = s[0] + ((s[2] - s[0]) * t) / 12;
            const y = s[1] + ((s[3] - s[1]) * t) / 12;
            if (x > box.x - NAME_GAP && x < box.x + box.w + NAME_GAP && y > box.y - NAME_GAP && y < box.y + box.h + NAME_GAP) return true;
        }
        return false;
    }

    function segCross(a, b) {
        const o = (px, py, qx, qy, rx, ry) => (qx - px) * (ry - py) - (qy - py) * (rx - px);
        const d1 = o(a[0], a[1], a[2], a[3], b[0], b[1]);
        const d2 = o(a[0], a[1], a[2], a[3], b[2], b[3]);
        const d3 = o(b[0], b[1], b[2], b[3], a[0], a[1]);
        const d4 = o(b[0], b[1], b[2], b[3], a[2], a[3]);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    function pointNear(box, p, m) {
        return p[0] > box.x - m && p[0] < box.x + box.w + m && p[1] > box.y - m && p[1] < box.y + box.h + m;
    }

    // ---------------------------------------------------------------- yardımcılar

    function syncNavHeight() {
        const bar = document.querySelector(".teskilat-board__topbar");
        if (bar) document.documentElement.style.setProperty("--teskilat-nav-h", bar.offsetHeight + "px");
    }

    function readDialogs() {
        const node = document.getElementById("teskilat-dialog-data");
        const out = {};
        if (!node) return out;
        let list = [];
        try {
            list = JSON.parse(node.textContent || "[]");
        } catch (error) {
            list = [];
        }
        if (!Array.isArray(list)) return out;
        list.forEach((item) => {
            if (item && item.slug) out[item.slug] = item;
        });
        return out;
    }

    // Kartta yalnızca görev olup olmadığı ve varsa görev adları.
    function gorevOzet(dialog) {
        const live = (dialog && dialog.live) || [];
        if (live.length && live.every((task) => task && task.suspended)) return "Görev askıda";
        const titles = live.filter((task) => !(task && task.suspended)).map((task) => (task && task.title ? String(task.title).trim() : "")).filter(Boolean);
        if (!titles.length) return live.length ? "Görev var" : "Görev yok";
        const shown = titles.slice(0, 3).join(" · ");
        return "Görev: " + shown + (titles.length > 3 ? " +" + (titles.length - 3) : "");
    }

    function hasLive(dialog) {
        return !!(dialog && dialog.live && dialog.live.length);
    }

    function bezier(x1, y1, x2, y2) {
        const cx = 3 * x1;
        const bx = 3 * (x2 - x1) - cx;
        const ax = 1 - cx - bx;
        const cy = 3 * y1;
        const by = 3 * (y2 - y1) - cy;
        const ay = 1 - cy - by;
        const sx = (t) => ((ax * t + bx) * t + cx) * t;
        const sy = (t) => ((ay * t + by) * t + cy) * t;
        const dx = (t) => (3 * ax * t + 2 * bx) * t + cx;
        return (x) => {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            let t = x;
            for (let i = 0; i < 8; i++) {
                const err = sx(t) - x;
                if (Math.abs(err) < 1e-6) return sy(t);
                const slope = dx(t);
                if (Math.abs(slope) < 1e-6) break;
                t -= err / slope;
            }
            let lo = 0;
            let hi = 1;
            t = x;
            for (let i = 0; i < 40; i++) {
                if (sx(t) < x) lo = t;
                else hi = t;
                t = (lo + hi) / 2;
            }
            return sy(t);
        };
    }

    function dilate(src, w, h, r) {
        const tmp = new Uint8Array(w * h);
        const out = new Uint8Array(w * h);
        for (let y = 0; y < h; y++) {
            const row = y * w;
            for (let x = 0; x < w; x++) {
                if (!src[row + x]) continue;
                const a = Math.max(0, x - r);
                const b = Math.min(w - 1, x + r);
                for (let i = a; i <= b; i++) tmp[row + i] = 1;
            }
        }
        for (let y = 0; y < h; y++) {
            for (let x = 0; x < w; x++) {
                if (!tmp[y * w + x]) continue;
                const a = Math.max(0, y - r);
                const b = Math.min(h - 1, y + r);
                for (let i = a; i <= b; i++) out[i * w + x] = 1;
            }
        }
        return out;
    }

    function ringArea(ring) {
        let a = 0;
        for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) a += ring[j][0] * ring[i][1] - ring[i][0] * ring[j][1];
        return a / 2;
    }

    function idle(fn) {
        if (window.requestIdleCallback) window.requestIdleCallback(fn, { timeout: 2000 });
        else setTimeout(fn, 50);
    }

    function blobUrl(c) {
        return new Promise((resolve) => {
            c.toBlob((blob) => resolve(blob ? URL.createObjectURL(blob) : null), "image/png");
        });
    }

    function canvas(w, h) {
        const c = document.createElement("canvas");
        c.width = w;
        c.height = h;
        return c;
    }

    function el(tag, cls) {
        const node = document.createElement(tag);
        if (cls) node.className = cls;
        return node;
    }

    function img(cls) {
        const node = el("img", cls);
        node.alt = "";
        node.decoding = "async";
        node.draggable = false;
        node.setAttribute("aria-hidden", "true");
        return node;
    }

    function svg(tag, attrs) {
        const node = document.createElementNS("http://www.w3.org/2000/svg", tag);
        Object.keys(attrs).forEach((key) => node.setAttribute(key, attrs[key]));
        if (tag === "svg") node.setAttribute("aria-hidden", "true");
        return node;
    }

    function pct(v) {
        return (v * 100).toFixed(4) + "%";
    }

    function clamp(v, lo, hi) {
        return v < lo ? lo : v > hi ? hi : v;
    }
})();
