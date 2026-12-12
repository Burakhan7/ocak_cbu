"""Sahneden ilçe katmanlarını render eder.

Çalıştırma (tools/map-pipeline klasöründen):
    blender scene.blend --background --python render_layers.py -- --out <web klasörü> [--check-dir <klasör>] [--only <slug>] [--preview]
    blender scene.blend --background --python render_layers.py -- --out <web klasörü> --json-only [--preview]

Web klasörüne (--out) gidenler:
    {slug}_full    sadece hedef ilçe (kaldırılmış hali için, yan duvarları açık)
    {slug}_pit     hedef ilçe yok; yeri boş delik (PIT_FLOOR=True ise koyu zemin plakası)
    base_shadow    sadece zemine düşen gölge
    map_full       tüm ilçeler tek görselde (compose_check referansı, JS'siz yedek görsel)
    districts.json piksel koordinatında poligon / etiket / merkez, sizes
    Her WebP için ayrıca {ad}-1600.webp (1600 px genişlik).
Kontrol klasörüne (--check-dir, varsayılan data/check; --preview ile data/check_preview):
    {slug}_static  tüm ilçeler var, diğerleri holdout → siluet polygon ve compose_check için

--only bir ilçe slug'ı ya da tek bir genel katman adı (base_shadow, map_full) alır.
--kinds static,full,pit ilçe katmanlarından yalnızca verilenleri render eder (ör. --kinds pit).
--json-only render almaz; districts.json'u mevcut sahne ve kontrol klasöründeki
{slug}_static.webp'lerden yeniden üretir.

Not: Bu dosya Blender dışında `python render_layers.py --to-webp [--small] a.png ...` olarak da
çalışır; Blender'ın Python'unda Pillow yoksa PNG→WebP dönüşümü bu yolla yapılır.
"""
from __future__ import annotations

import json
import math
import os
import subprocess
import sys
import time
from pathlib import Path

# ============================================================================
# AYARLANABİLİR PARAMETRELER
# ============================================================================
HERE = Path(__file__).resolve().parent
DATA_DIR = HERE / "data"

CHECK_DIR = DATA_DIR / "check"                   # static katmanlar (web'e gitmez)
CHECK_DIR_PREVIEW = DATA_DIR / "check_preview"   # --preview için
WEBP_QUALITY = 88
SMALL_WIDTH = 1600                 # web görselleri için ikinci sürüm: {ad}-1600.webp
SMALL_QUALITY = 85
PREVIEW_PERCENT = 25
PREVIEW_SAMPLES = 16
PIT_FLOOR = False                  # True: pit'te ilçenin yerine koyu zemin plakası. False: tabansız delik
                                   # (komşu duvarlar + altındaki masa). İl sınırındaki ilçelerde plaka,
                                   # dışı açık kaldığı için yerde duran bir levha gibi görünüyordu.
PIT_FLOOR_OFFSET = 0.05            # BASE_Z + bu kadar
PIT_FLOOR_COLOR = "#2b1d12"
POLYGON_SIMPLIFY_PX = 1.5          # Douglas-Peucker toleransı
SILHOUETTE_ALPHA = 0.5             # polygon, static alpha'nın bu eşiğindeki siluetten çıkarılır
LABEL_PRECISION_PX = 1.0           # polylabel hassasiyeti
LIFT_FRACTION = 0.072              # kalkma = görsel yüksekliğinin %7,2'si (3200×1800'de 130 px); öndeki komşuların
                                   # arkasındaki duvarlar ~100 px derin, blok çukurdan tamamen çıksın
# Sırayla denenir, hiçbiri yoksa CPU. MAP_PIPELINE_DEVICE=CPU|CUDA|... ile zorlanabilir.
DEVICE_PREFERENCE = tuple(
    os.environ["MAP_PIPELINE_DEVICE"].split(",") if os.environ.get("MAP_PIPELINE_DEVICE")
    else ("OPTIX", "CUDA", "HIP", "ONEAPI", "METAL")
)
# Blender'ın Python'unda Pillow yoksa dönüşüm için çağrılacak sistem Python'u
PYTHON_EXE = os.environ.get("MAP_PIPELINE_PYTHON", "python")
# ============================================================================


def log(msg: str) -> None:
    print(msg, flush=True)


# ---------------------------------------------------------------------------
# PNG → WebP (Blender içinde ya da dışında)
# ---------------------------------------------------------------------------
def small_name(path: Path) -> Path:
    return path.with_name(f"{path.stem}-{SMALL_WIDTH}.webp")


def save_small(im, dst: Path) -> bool:
    """RGBA görselden SMALL_WIDTH genişlikte sürüm (LANCZOS, alpha korunur).
    Görsel zaten o kadar dar ise (ör. --preview) üretilmez."""
    from PIL import Image

    if im.width <= SMALL_WIDTH:
        return False
    h = round(im.height * SMALL_WIDTH / im.width)
    # Pillow RGBA'yı premultiplied (RGBa) olarak yeniden örnekler: kenarlarda koyu hale oluşmaz
    small = im.resize((SMALL_WIDTH, h), Image.LANCZOS)
    small.save(dst, "WEBP", quality=SMALL_QUALITY, alpha_quality=100, method=6, exact=True)
    return True


def png_to_webp_local(png: Path, small: bool = False) -> Path:
    from PIL import Image

    webp = png.with_suffix(".webp")
    with Image.open(png) as im:
        im = im.convert("RGBA")
        im.save(webp, "WEBP", quality=WEBP_QUALITY, alpha_quality=100, method=6, exact=True)
        if small:
            save_small(im, small_name(webp))
    png.unlink()
    return webp


def png_to_webp(png: Path, small: bool = False) -> Path:
    try:
        import PIL  # noqa: F401
        return png_to_webp_local(png, small)
    except ImportError:
        pass
    cmd = [PYTHON_EXE, str(Path(__file__).resolve()), "--to-webp"] + (["--small"] if small else []) + [str(png)]
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0:
        raise RuntimeError(
            f"WebP dönüşümü başarısız ({' '.join(cmd)}):\n{r.stdout}\n{r.stderr}\n"
            "Sistem Python'unda Pillow kurulu olmalı (pip install Pillow) ya da "
            "MAP_PIPELINE_PYTHON ortam değişkeni doğru python.exe'yi göstermeli."
        )
    return png.with_suffix(".webp")


# ---------------------------------------------------------------------------
# Geometri yardımcıları
# ---------------------------------------------------------------------------
def douglas_peucker(pts: list[tuple[float, float]], tol: float) -> list[tuple[float, float]]:
    if len(pts) < 3:
        return list(pts)
    keep = [False] * len(pts)
    keep[0] = keep[-1] = True
    stack = [(0, len(pts) - 1)]
    while stack:
        a, b = stack.pop()
        ax, ay = pts[a]
        bx, by = pts[b]
        dx, dy = bx - ax, by - ay
        L = math.hypot(dx, dy)
        best, idx = -1.0, -1
        for i in range(a + 1, b):
            px, py = pts[i]
            d = abs(dy * (px - ax) - dx * (py - ay)) / L if L > 0 else math.hypot(px - ax, py - ay)
            if d > best:
                best, idx = d, i
        if best > tol:
            keep[idx] = True
            stack.extend([(a, idx), (idx, b)])
    return [p for p, k in zip(pts, keep) if k]


def trace_mask(mask) -> list[list[tuple[float, float]]]:
    """İkili maskenin tüm sınır halkalarını piksel köşesi koordinatlarında döndürür.

    Halkalar, maske sağda kalacak şekilde yönlüdür (y aşağı). Dış halkaların işaretli
    alanı pozitif, deliklerinki negatiftir.
    """
    import numpy as np

    m = np.pad(mask.astype(bool), 1)
    H, W = m.shape
    nxt: dict[tuple[int, int], list[tuple[int, int]]] = {}

    def add(ys, xs, d0, d1):
        for y, x in zip(ys.tolist(), xs.tolist()):
            a = (x + d0[0], y + d0[1])
            b = (x + d1[0], y + d1[1])
            nxt.setdefault(a, []).append(b)

    inner = m[1:-1, 1:-1]
    # (x, y) piksel köşeleri; pad nedeniyle 1 çıkarılır
    ys, xs = np.nonzero(inner & ~m[:-2, 1:-1]); add(ys, xs, (0, 0), (1, 0))      # üst kenar →
    ys, xs = np.nonzero(inner & ~m[1:-1, 2:]);  add(ys, xs, (1, 0), (1, 1))      # sağ kenar ↓
    ys, xs = np.nonzero(inner & ~m[2:, 1:-1]);  add(ys, xs, (1, 1), (0, 1))      # alt kenar ←
    ys, xs = np.nonzero(inner & ~m[1:-1, :-2]); add(ys, xs, (0, 1), (0, 0))      # sol kenar ↑

    loops = []
    while nxt:
        start = next(iter(nxt))
        loop = [start]
        prev = start
        cur = nxt[start].pop()
        if not nxt[start]:
            del nxt[start]
        while cur != start:
            loop.append(cur)
            opts = nxt[cur]
            if len(opts) == 1:
                n = opts.pop()
            else:
                # Çapraz (eyer) köşede sağa dönen kenarı seç → 4-bağlantılı ayrık halkalar
                dx, dy = cur[0] - prev[0], cur[1] - prev[1]
                right = (cur[0] - dy, cur[1] + dx)
                n = right if right in opts else opts[0]
                opts.remove(n)
            if not opts:
                del nxt[cur]
            prev, cur = cur, n
        # Doğrusal ara köşeleri at
        pts = []
        k = len(loop)
        for i in range(k):
            a, b, c = loop[i - 1], loop[i], loop[(i + 1) % k]
            if (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]) != 0:
                pts.append((float(b[0]), float(b[1])))
        if len(pts) >= 3:
            loops.append(pts)
    return loops


def ring_area(pts) -> float:
    s = 0.0
    for i in range(len(pts)):
        x1, y1 = pts[i - 1]
        x2, y2 = pts[i]
        s += x1 * y2 - x2 * y1
    return s / 2.0


def _seg_dist2(px, py, ax, ay, bx, by) -> float:
    dx, dy = bx - ax, by - ay
    if dx or dy:
        t = ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)
        if t > 1:
            ax, ay = bx, by
        elif t > 0:
            ax, ay = ax + dx * t, ay + dy * t
    dx, dy = px - ax, py - ay
    return dx * dx + dy * dy


def signed_distance(px: float, py: float, rings) -> float:
    """Noktanın halkalara (dış + delikler, even-odd) uzaklığı; içerideyse pozitif."""
    inside = False
    best = math.inf
    for ring in rings:
        n = len(ring)
        for i in range(n):
            ax, ay = ring[i - 1]
            bx, by = ring[i]
            if (ay > py) != (by > py) and px < (bx - ax) * (py - ay) / (by - ay) + ax:
                inside = not inside
            best = min(best, _seg_dist2(px, py, ax, ay, bx, by))
    d = math.sqrt(best)
    return d if inside else -d


def polylabel(rings, precision: float = 1.0) -> tuple[float, float, float]:
    """Pole of inaccessibility (Mapbox polylabel). rings[0] dış halka, kalanı delikler.
    Döner: (x, y, kenara uzaklık)."""
    import heapq

    outer = rings[0]
    xs = [p[0] for p in outer]
    ys = [p[1] for p in outer]
    x0, y0, x1, y1 = min(xs), min(ys), max(xs), max(ys)
    w, h = x1 - x0, y1 - y0
    cell = min(w, h)
    if cell <= 0:
        return x0, y0, 0.0
    sqrt2 = math.sqrt(2.0)

    def make(cx, cy, half):
        d = signed_distance(cx, cy, rings)
        return (-(d + half * sqrt2), cx, cy, half, d)

    heap = []
    half = cell / 2
    x = x0
    while x < x1:
        y = y0
        while y < y1:
            heapq.heappush(heap, make(x + half, y + half, half))
            y += cell
        x += cell
    # başlangıç adayları: alan ağırlık merkezi ve bbox merkezi
    a = ring_area(outer)
    if a:
        cx = sum((outer[i - 1][0] + outer[i][0]) * (outer[i - 1][0] * outer[i][1] - outer[i][0] * outer[i - 1][1]) for i in range(len(outer))) / (6 * a)
        cy = sum((outer[i - 1][1] + outer[i][1]) * (outer[i - 1][0] * outer[i][1] - outer[i][0] * outer[i - 1][1]) for i in range(len(outer))) / (6 * a)
        best = make(cx, cy, 0)
    else:
        best = make(x0, y0, 0)
    box = make(x0 + w / 2, y0 + h / 2, 0)
    if box[4] > best[4]:
        best = box
    while heap:
        c = heapq.heappop(heap)
        if c[4] > best[4]:
            best = c
        if -c[0] - best[4] <= precision:
            continue
        hh = c[3] / 2
        for dx in (-hh, hh):
            for dy in (-hh, hh):
                heapq.heappush(heap, make(c[1] + dx, c[2] + dy, hh))
    return best[1], best[2], best[4]


def simplify_ring(pts: list[tuple[float, float]], tol: float) -> list[tuple[float, float]]:
    """Kapalı halka için DP: halkayı en uzak iki noktadan ikiye bölüp sadeleştirir."""
    n = len(pts)
    if n < 4:
        return pts
    far = max(range(n), key=lambda i: (pts[i][0] - pts[0][0]) ** 2 + (pts[i][1] - pts[0][1]) ** 2)
    a = douglas_peucker(pts[: far + 1], tol)
    b = douglas_peucker(pts[far:] + [pts[0]], tol)
    return a[:-1] + b[:-1]


# ---------------------------------------------------------------------------
# Blender tarafı
# ---------------------------------------------------------------------------
def run_blender() -> None:
    import argparse

    import bpy
    from bpy_extras.object_utils import world_to_camera_view
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree

    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="render_layers.py")
    ap.add_argument("--out", required=True, help="web çıktı klasörü")
    ap.add_argument("--check-dir", help="static katmanların klasörü (varsayılan data/check, --preview ile data/check_preview)")
    ap.add_argument("--only", help="sadece bu ilçeyi render et (slug)")
    ap.add_argument("--preview", action="store_true", help=f"%{PREVIEW_PERCENT} çözünürlük, {PREVIEW_SAMPLES} sample")
    ap.add_argument("--kinds", help="yalnızca bu ilçe katman türleri, virgülle: static,full,pit (genel katmanlar atlanır)")
    ap.add_argument("--json-only", action="store_true",
                    help="render alma; districts.json'u sahne + kontrol klasöründeki static'lerden yeniden üret")
    args = ap.parse_args(argv)
    if args.json_only and args.only:
        raise SystemExit("HATA: --json-only ile --only birlikte kullanılamaz")
    kinds = ("static", "full", "pit")
    if args.kinds:
        kinds = tuple(k.strip() for k in args.kinds.split(",") if k.strip())
        bad = [k for k in kinds if k not in ("static", "full", "pit")]
        if bad or not kinds:
            raise SystemExit(f"HATA: --kinds yalnızca static, full, pit alır (verilen: {args.kinds})")

    def resolve(p) -> Path:
        p = Path(p)
        return p if p.is_absolute() else (Path.cwd() / p).resolve()

    out_dir = resolve(args.out)
    check_dir = resolve(args.check_dir) if args.check_dir else (CHECK_DIR_PREVIEW if args.preview else CHECK_DIR)
    out_dir.mkdir(parents=True, exist_ok=True)
    check_dir.mkdir(parents=True, exist_ok=True)
    log(f"Web çıktıları: {out_dir}\nStatic katmanlar: {check_dir}")

    scene = bpy.context.scene
    cam = scene.camera
    base_z = float(scene.get("base_z", -1.2))
    coll_d = bpy.data.collections["Districts"]
    districts = sorted(coll_d.objects, key=lambda o: o.name)
    by_slug = {o.name: o for o in districts}
    ground = bpy.data.objects.get("Ground")
    meta = {m["slug"]: m for m in json.loads((DATA_DIR / "districts_meta.json").read_text(encoding="utf-8"))}
    rings = json.loads((DATA_DIR / "district_rings.json").read_text(encoding="utf-8"))

    GLOBAL_LAYERS = ("base_shadow", "map_full")
    if args.only and args.only not in by_slug and args.only not in GLOBAL_LAYERS:
        raise SystemExit(f"HATA: bilinmeyen ilçe/katman '{args.only}'. Geçerli: {', '.join(list(by_slug) + list(GLOBAL_LAYERS))}")

    # ---- Render cihazı ----
    prefs = None if args.json_only else bpy.context.preferences.addons["cycles"].preferences
    device = "CPU"
    for dt in (() if args.json_only else DEVICE_PREFERENCE):
        try:
            prefs.compute_device_type = dt
        except TypeError:
            continue
        prefs.get_devices()
        gpus = [d for d in prefs.devices if d.type == dt]
        if gpus:
            for d in prefs.devices:
                d.use = d.type == dt
            device = dt
            break
    scene.cycles.device = "GPU" if device != "CPU" else "CPU"
    if not args.json_only:
        log(f"Render cihazı: {device}")

    if args.preview:
        scene.render.resolution_percentage = PREVIEW_PERCENT
        scene.cycles.samples = PREVIEW_SAMPLES
    W = int(scene.render.resolution_x * scene.render.resolution_percentage / 100)
    H = int(scene.render.resolution_y * scene.render.resolution_percentage / 100)
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.render.film_transparent = True

    def children_of(ob):
        return [c for c in bpy.data.objects if c.parent == ob]

    # Bayrakların yedeği / geri yükleme
    managed = list(districts) + [c for d in districts for c in children_of(d)] + ([ground] if ground else [])
    flags = ("is_holdout", "hide_render", "visible_camera")

    def snapshot():
        return {o.name: {f: getattr(o, f) for f in flags} for o in managed}

    def restore(snap):
        for o in managed:
            for f, v in snap[o.name].items():
                setattr(o, f, v)

    def set_group(ob, **kw):
        for o in [ob] + children_of(ob):
            for k, v in kw.items():
                setattr(o, k, v)

    pit_mat = bpy.data.materials.get("PitFloor")
    if pit_mat is None:
        pit_mat = bpy.data.materials.new("PitFloor")
        if pit_mat.node_tree is None:
            pit_mat.use_nodes = True
        h = PIT_FLOOR_COLOR.lstrip("#")
        lin = []
        for i in (0, 2, 4):
            c = int(h[i:i + 2], 16) / 255.0
            lin.append(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4)
        bsdf = next(n for n in pit_mat.node_tree.nodes if n.bl_idname == "ShaderNodeBsdfPrincipled")
        bsdf.inputs["Base Color"].default_value = (*lin, 1.0)
        bsdf.inputs["Roughness"].default_value = 1.0

    def make_pit(slug):
        ring = rings[slug]
        verts = [(x, y, base_z + PIT_FLOOR_OFFSET) for x, y, _ in ring]
        me = bpy.data.meshes.new(f"pit_{slug}")
        me.from_pydata(verts, [], [list(range(len(verts)))])
        me.update()
        if me.polygons[0].normal.z < 0:
            me.polygons[0].flip()
        me.materials.append(pit_mat)
        ob = bpy.data.objects.new(f"pit_{slug}", me)
        scene.collection.objects.link(ob)
        return ob

    jobs = []
    if args.json_only:
        log("--json-only: render yok, districts.json static katmanlardan yeniden üretiliyor")
    elif args.only in GLOBAL_LAYERS:
        jobs.append((None, args.only))
    else:
        targets = [by_slug[args.only]] if args.only else districts
        for d in targets:
            jobs += [(d.name, k) for k in ("static", "full", "pit") if k in kinds]
        if not args.only and not args.kinds:
            jobs += [(None, "base_shadow"), (None, "map_full")]

    import numpy as np

    def load_alpha(path: Path):
        img = bpy.data.images.load(str(path), check_existing=False)
        try:
            w, h = img.size
            px = np.empty(w * h * 4, dtype=np.float32)
            img.pixels.foreach_get(px)
            return np.flipud(px.reshape(h, w, 4)[..., 3])   # Blender pikselleri alttan üste
        finally:
            bpy.data.images.remove(img)

    static_alpha: dict[str, "np.ndarray"] = {}
    total = len(jobs)
    t_all = time.time()
    for k, (slug, kind) in enumerate(jobs, 1):
        name = f"{slug}_{kind}" if slug else kind
        snap = snapshot()
        temp = None
        try:
            if kind == "static":
                if ground:
                    ground.hide_render = True
                for d in districts:
                    set_group(d, is_holdout=(d.name != slug), hide_render=False, visible_camera=True)
            elif kind == "full":
                if ground:
                    ground.hide_render = True
                for d in districts:
                    set_group(d, is_holdout=False, hide_render=(d.name != slug), visible_camera=True)
            elif kind == "pit":
                if ground:
                    ground.hide_render = True
                for d in districts:
                    set_group(d, is_holdout=False, hide_render=(d.name == slug), visible_camera=True)
                if PIT_FLOOR:
                    temp = make_pit(slug)
            elif kind == "map_full":
                if ground:
                    ground.hide_render = True
                for d in districts:
                    set_group(d, is_holdout=False, hide_render=False, visible_camera=True)
            elif kind == "base_shadow":
                if ground:
                    ground.hide_render = False
                for d in districts:
                    set_group(d, is_holdout=False, hide_render=False, visible_camera=False)
            png = (check_dir if kind == "static" else out_dir) / f"{name}.png"
            scene.render.filepath = str(png)
            t0 = time.time()
            bpy.ops.render.render(write_still=True)
            if kind == "static":
                static_alpha[slug] = load_alpha(png)
            webp = png_to_webp(png, small=(kind != "static"))
            log(f"[{k}/{total}] {name}  ({time.time() - t0:.1f} sn) → {webp.name}")
        finally:
            if temp is not None:
                me = temp.data
                bpy.data.objects.remove(temp, do_unlink=True)
                bpy.data.meshes.remove(me)
            restore(snap)

    # ---- districts.json ----
    depsgraph = bpy.context.evaluated_depsgraph_get()

    def to_px(co):
        v = world_to_camera_view(scene, cam, Vector(co))
        return (v.x * W, (1.0 - v.y) * H)

    # Koordinatlar her zaman `width` (tam boy) içindir; frontend küçük sürümde ölçekler.
    out = {"width": W, "height": H, "sizes": [W] + ([SMALL_WIDTH] if W > SMALL_WIDTH else []), "districts": []}
    for d in districts:
        slug = d.name
        ring = rings[slug]
        # outline: ilçenin üst sınır halkasının izdüşümü (coğrafi sınır, görselde)
        outline = simplify_ring([to_px(p) for p in ring], POLYGON_SIMPLIFY_PX)

        # polygon: static katmanda gerçekten görünen bölgenin silueti. Rakım abartısı yüzünden
        # dağlar komşuların üstüne taşar, dış sınırdaki duvarlar halkanın altına sarkar;
        # hover/tıklama için doğru şekil budur.
        alpha = static_alpha.get(slug)
        if alpha is None:
            existing = check_dir / f"{slug}_static.webp"
            if existing.exists():
                alpha = load_alpha(existing)
        parts, holes = [], []
        if alpha is not None and alpha.shape == (H, W):
            for loop in trace_mask(alpha >= SILHOUETTE_ALPHA):
                simp = simplify_ring(loop, POLYGON_SIMPLIFY_PX)
                if len(simp) < 3:
                    simp = loop     # 1-2 piksellik parça/delik: sadeleştirme onu yok etmesin
                (parts if ring_area(loop) > 0 else holes).append(simp)
            parts.sort(key=lambda p: -abs(ring_area(p)))
            holes.sort(key=lambda p: -abs(ring_area(p)))
        if not parts:
            log(f"  uyarı: {slug}_static bulunamadı, polygon = outline")
            parts = [outline]
        poly_px = parts[0]
        # label: görünen siluetin en büyük parçasında kenarlara en uzak nokta (polylabel).
        own_holes = [hh for hh in holes if signed_distance(hh[0][0], hh[0][1], [poly_px]) > 0]
        lx, ly, _ = polylabel([poly_px] + own_holes, LABEL_PRECISION_PX)
        label = (lx, ly)
        label_radius = max(0.0, signed_distance(lx, ly, parts + holes))
        cx, cy = meta[slug]["centroid_xy"]
        bvh = BVHTree.FromObject(d, depsgraph)
        hit = bvh.ray_cast(Vector((cx, cy, 200.0)), Vector((0, 0, -1)))
        cz = hit[0].z if hit[0] is not None else sorted(p[2] for p in ring)[len(ring) // 2]
        centroid = to_px((cx, cy, cz))
        out["districts"].append({
            "slug": slug,
            "name": meta[slug]["name"],
            "polygon": [[round(x, 1), round(y, 1)] for x, y in poly_px],
            "parts": [[[round(x, 1), round(y, 1)] for x, y in p] for p in parts],
            "holes": [[[round(x, 1), round(y, 1)] for x, y in p] for p in holes],
            "outline": [[round(x, 1), round(y, 1)] for x, y in outline],
            "label": [round(label[0], 1), round(label[1], 1)],
            "label_radius": round(label_radius, 1),
            "centroid": [round(centroid[0], 1), round(centroid[1], 1)],
            "lift_px": round(H * LIFT_FRACTION),
        })
    (out_dir / "districts.json").write_text(json.dumps(out, ensure_ascii=False, indent=1), encoding="utf-8")
    log(f"districts.json yazıldı ({W}×{H}). Toplam süre {(time.time() - t_all) / 60:.1f} dk")


if __name__ == "__main__":
    if "--to-webp" in sys.argv:
        rest = sys.argv[sys.argv.index("--to-webp") + 1:]
        small = "--small" in rest
        for p in (a for a in rest if a != "--small"):
            png_to_webp_local(Path(p), small)
    else:
        run_blender()
