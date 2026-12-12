"""Manisa ilçe haritası için veri hazırlığı (Blender dışı, normal Python).

Çalıştırma (tools/map-pipeline klasöründen):
    python prepare_data.py              # her şeyi hazırla
    python prepare_data.py --refresh-water   # Overpass önbelleğini yok sayıp yeniden çek

Üretilenler (data/ altında):
    dem/*.tif                 indirilen Copernicus GLO-30 tile'ları (tekrar indirilmez)
    dem_utm_250m.tif          mozaiklenmiş, UTM 35N'e projekte edilmiş 250 m DEM
    overpass_water.json       Overpass yanıtı önbelleği
    districts/{slug}.ply      her ilçe için kapalı, manifold 3D blok
    district_rings.json       ilçe üst sınır halkaları (x, y, z_top), sahne birimi
    districts_meta.json       [{slug, name, centroid_xy, area_km2}]
    water.json                Gediz + göller (UTM km, z DEM'den)
    projection.json           orijin, CRS ve sahne parametreleri
    topology_report.json      sınır topolojisi kontrol sonuçları
"""
from __future__ import annotations

import argparse
import itertools
import json
import math
import sys
import time
from pathlib import Path

import numpy as np

# ============================================================================
# AYARLANABİLİR PARAMETRELER
# ============================================================================
HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent
GEOJSON_PATH = REPO_ROOT / "src" / "UOM.Web" / "wwwroot" / "maps" / "manisa-ilceler.geojson"
DATA_DIR = HERE / "data"

EXPECTED_DISTRICTS = 17
SNAP_TOLERANCE_DEG = 0.0001          # ortak sınır snap toleransı (derece)
TARGET_CRS = "EPSG:32635"            # UTM 35N
GRID_SPACING_KM = 0.25               # üst yüz grid aralığı ve sınır örnekleme aralığı
INTERIOR_MIN_EDGE_DIST = 0.35        # grid noktası sınıra bu kadar (× aralık) yakınsa atlanır
VERTICAL_EXAGGERATION = 6.0
BASE_Z = -1.2                        # blok tabanı (sahne birimi, km)

DEM_BUCKET_URL = "https://copernicus-dem-30m.s3.amazonaws.com"
DEM_RESOLUTION_M = 250
DEM_MARGIN_KM = 5.0                  # DEM ızgarasının il bbox'ı etrafındaki payı

OVERPASS_URLS = [
    "https://overpass-api.de/api/interpreter",
    "https://overpass.kumi.systems/api/interpreter",
    "https://overpass.private.coffee/api/interpreter",
]
OVERPASS_ATTEMPTS = 6                # her sunucu için deneme sayısı (üstel bekleme)
HTTP_USER_AGENT = "manisa-map-pipeline/1.0"
RIVER_NAME_REGEX = "Gediz"
LAKE_NAME_REGEXES = {
    # Türkçe karakterler '.' ile geçiliyor ki kodlama farkları eşleşmeyi bozmasın.
    "Demirköprü Baraj Gölü": "Demirk.pr. Baraj",
    "Marmara Gölü": "^Marmara G.l",
}
LAKE_SIMPLIFY_KM = 0.03              # göl kıyısı sadeleştirme toleransı
LAKE_LEVEL_SAMPLE_KM = 0.1           # göl seviyesi için iç örnekleme aralığı
LAKE_REMOVE_RIVER_BUFFER_KM = 0.05   # göl içindeki nehir parçaları çıkarılırken pay
# ============================================================================


def log(msg: str) -> None:
    print(msg, flush=True)


def fail(msg: str) -> None:
    print(f"HATA: {msg}", file=sys.stderr, flush=True)
    sys.exit(1)


# ---------------------------------------------------------------------------
# 1) GeoJSON okuma
# ---------------------------------------------------------------------------
def load_districts() -> list[dict]:
    if not GEOJSON_PATH.exists():
        fail(f"İlçe sınırı dosyası yok: {GEOJSON_PATH}")
    gj = json.loads(GEOJSON_PATH.read_text(encoding="utf-8"))
    out = []
    for feat in gj.get("features", []):
        geom = feat.get("geometry") or {}
        props = feat.get("properties") or {}
        slug, name = props.get("slug"), props.get("name")
        if geom.get("type") != "Polygon" or not slug or not name:
            fail(f"Beklenmeyen özellik: type={geom.get('type')} slug={slug}")
        if len(geom["coordinates"]) != 1:
            fail(f"{slug}: iç halkalı (delikli) poligon desteklenmiyor")
        ring = [tuple(map(float, c[:2])) for c in geom["coordinates"][0]]
        if ring[0] == ring[-1]:
            ring = ring[:-1]
        out.append({"slug": slug, "name": name, "neighbors": props.get("neighbors", []), "ring": ring})
    if len(out) != EXPECTED_DISTRICTS:
        fail(f"{EXPECTED_DISTRICTS} ilçe bekleniyordu, dosyada {len(out)} var")
    slugs = [d["slug"] for d in out]
    if len(set(slugs)) != len(slugs):
        fail("Tekrarlanan slug var")
    out.sort(key=lambda d: d["slug"])
    return out


# ---------------------------------------------------------------------------
# 2) Topoloji: snap + T-kavşağı düzeltme + kontrol
# ---------------------------------------------------------------------------
def topology_stats(rings: dict[str, list[tuple[float, float]]]) -> dict:
    """Çakışma, delik ve eşleşmeyen sınır kenarı sayılarını ölçer."""
    from shapely.geometry import Polygon
    from shapely.ops import unary_union

    polys = {s: Polygon(r) for s, r in rings.items()}
    invalid = [s for s, p in polys.items() if not p.is_valid]
    overlaps = []
    for a, b in itertools.combinations(sorted(polys), 2):
        if not polys[a].envelope.intersects(polys[b].envelope):
            continue
        area = polys[a].intersection(polys[b]).area
        if area > 1e-10:
            overlaps.append({"a": a, "b": b, "area_deg2": area})
    union = unary_union(list(polys.values()))
    holes = []
    parts = list(getattr(union, "geoms", [union]))
    for part in parts:
        for interior in part.interiors:
            holes.append({"area_deg2": Polygon(interior).area, "at": list(interior.coords[0])})

    # Her kenar ya 2 ilçede ortak (iç sınır) ya da 1 ilçede ve il dış sınırında olmalı.
    key = lambda p: (round(p[0], 9), round(p[1], 9))
    edge_owner: dict[tuple, list[str]] = {}
    for s, ring in rings.items():
        n = len(ring)
        for i in range(n):
            a, b = key(ring[i]), key(ring[(i + 1) % n])
            edge_owner.setdefault(tuple(sorted((a, b))), []).append(s)
    outer = union.exterior if union.geom_type == "Polygon" else None
    unmatched = 0
    for (a, b), owners in edge_owner.items():
        if len(owners) == 1:
            mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
            if outer is None:
                unmatched += 1
                continue
            from shapely.geometry import Point
            if outer.distance(Point(mid)) > 1e-7:
                unmatched += 1
        elif len(owners) > 2:
            unmatched += 1
    return {
        "invalid": invalid,
        "overlaps": overlaps,
        "holes": holes,
        "union_parts": len(parts),
        "unmatched_edges": unmatched,
    }


def snap_vertices(rings: dict[str, list[tuple[float, float]]], tol: float) -> tuple[dict, int]:
    """tol içinde kalan tüm köşe noktalarını tek noktaya birleştirir (union-find)."""
    from scipy.spatial import cKDTree

    pts, owners = [], []
    for s, ring in rings.items():
        for i, p in enumerate(ring):
            pts.append(p)
            owners.append((s, i))
    arr = np.asarray(pts)
    parent = list(range(len(arr)))

    def find(i: int) -> int:
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for i, j in cKDTree(arr).query_pairs(tol):
        ri, rj = find(i), find(j)
        if ri != rj:
            parent[max(ri, rj)] = min(ri, rj)
    groups: dict[int, list[int]] = {}
    for i in range(len(arr)):
        groups.setdefault(find(i), []).append(i)
    rep = np.empty_like(arr)
    moved = 0
    for idxs in groups.values():
        sub = arr[idxs]
        if len({tuple(p) for p in sub}) > 1:
            moved += len(idxs)
        rep[idxs] = sub.mean(axis=0)
    new = {s: [] for s in rings}
    for k, (s, i) in enumerate(owners):
        new[s].append((float(rep[k, 0]), float(rep[k, 1])))
    return {s: clean_ring(r) for s, r in new.items()}, moved


def clean_ring(ring: list[tuple[float, float]]) -> list[tuple[float, float]]:
    """Ardışık tekrarları ve A-B-A dikenlerini temizler."""
    changed = True
    r = list(ring)
    while changed:
        changed = False
        out = []
        for p in r:
            if not out or out[-1] != p:
                out.append(p)
        if len(out) > 1 and out[0] == out[-1]:
            out.pop()
        r2 = []
        n = len(out)
        for i in range(n):
            if out[(i - 1) % n] == out[(i + 1) % n] and n > 3:
                changed = True
                continue
            r2.append(out[i])
        r = r2 if changed else out
    return r


def insert_t_junctions(rings: dict[str, list[tuple[float, float]]], tol: float) -> tuple[dict, int]:
    """Bir ilçenin köşesi komşunun kenarı üzerindeyse (tol içinde) o kenara aynı noktayı ekler.

    Böylece ortak sınırdaki her nokta iki tarafta da birebir bulunur.
    """
    total = 0
    for _ in range(10):
        inserted = 0
        slugs = sorted(rings)
        bboxes = {}
        for s in slugs:
            a = np.asarray(rings[s])
            bboxes[s] = (a[:, 0].min() - tol, a[:, 1].min() - tol, a[:, 0].max() + tol, a[:, 1].max() + tol)
        for target in slugs:
            ring = np.asarray(rings[target])
            n = len(ring)
            seg_a = ring
            seg_b = np.roll(ring, -1, axis=0)
            additions: dict[int, list[tuple[float, tuple[float, float]]]] = {}
            tb = bboxes[target]
            for other in slugs:
                if other == target:
                    continue
                ob = bboxes[other]
                if ob[0] > tb[2] or ob[2] < tb[0] or ob[1] > tb[3] or ob[3] < tb[1]:
                    continue
                pts = np.asarray(rings[other])
                # (P noktası) × (M kenarı) mesafe matrisi
                d = seg_b - seg_a                              # (M,2)
                len2 = (d ** 2).sum(1)                         # (M,)
                len2[len2 == 0] = 1e-30
                rel = pts[:, None, :] - seg_a[None, :, :]      # (P,M,2)
                t = (rel * d[None]).sum(2) / len2[None]        # (P,M)
                proj = seg_a[None] + t[..., None] * d[None]
                dist = np.sqrt(((pts[:, None, :] - proj) ** 2).sum(2))
                eps = 1e-9
                cand = (dist < tol) & (t > eps) & (t < 1 - eps)
                # Zaten uç noktası olan noktayı ekleme
                same_a = np.all(np.isclose(pts[:, None, :], seg_a[None], atol=1e-12, rtol=0), axis=2)
                same_b = np.all(np.isclose(pts[:, None, :], seg_b[None], atol=1e-12, rtol=0), axis=2)
                cand &= ~(same_a | same_b)
                for pi, mi in zip(*np.nonzero(cand)):
                    p = (float(pts[pi, 0]), float(pts[pi, 1]))
                    lst = additions.setdefault(int(mi), [])
                    if all(q != p for _, q in lst):
                        lst.append((float(t[pi, mi]), p))
            if additions:
                new_ring = []
                for i in range(n):
                    new_ring.append((float(ring[i, 0]), float(ring[i, 1])))
                    for _, p in sorted(additions.get(i, [])):
                        new_ring.append(p)
                        inserted += 1
                rings[target] = clean_ring(new_ring)
        total += inserted
        if inserted == 0:
            break
        # Eklenen noktalar başka kenarlarla yakın olabilir; tekrar snap.
        rings, _ = snap_vertices(rings, tol)
    return rings, total


def ensure_ccw(ring: list) -> list:
    a = np.asarray(ring)
    x, y = a[:, 0], a[:, 1]
    area2 = np.sum(x * np.roll(y, -1) - np.roll(x, -1) * y)
    return list(ring) if area2 > 0 else list(reversed(ring))


# ---------------------------------------------------------------------------
# 2b) Ortak yaylar (arc) ve topolojiyi koruyan 250 m yeniden örnekleme
# ---------------------------------------------------------------------------
def build_shared_arcs(rings_xy: dict[str, np.ndarray], step: float) -> dict[str, np.ndarray]:
    """Tüm il için birlikte: halkaları ortak yaylara böl, her yayı BİR KEZ örnekle,
    iki komşu ilçe aynı yayı (ters yönde) birebir aynı noktalarla kullansın."""
    # Global köşe kimlikleri (snap sonrası koordinatlar birebir aynı)
    vid: dict[tuple, int] = {}
    coords: list[tuple[float, float]] = []
    rings_id: dict[str, list[int]] = {}
    for s, r in rings_xy.items():
        ids = []
        for p in r:
            k = (float(p[0]), float(p[1]))
            if k not in vid:
                vid[k] = len(coords)
                coords.append(k)
            ids.append(vid[k])
        rings_id[s] = ids
    coords_arr = np.asarray(coords)

    edge_owners: dict[tuple[int, int], set[str]] = {}
    for s, ids in rings_id.items():
        n = len(ids)
        for i in range(n):
            e = tuple(sorted((ids[i], ids[(i + 1) % n])))
            edge_owners.setdefault(e, set()).add(s)

    arc_cache: dict[tuple[int, ...], np.ndarray] = {}

    def resample(ids: tuple[int, ...]) -> np.ndarray:
        key = min(ids, tuple(reversed(ids)))
        if key not in arc_cache:
            pts = coords_arr[list(key)]
            seg = np.sqrt((np.diff(pts, axis=0) ** 2).sum(1))
            cum = np.concatenate([[0.0], np.cumsum(seg)])
            total = cum[-1]
            n = max(1, int(math.ceil(total / step - 1e-9)))
            ts = np.linspace(0.0, total, n + 1)
            xs = np.interp(ts, cum, pts[:, 0])
            ys = np.interp(ts, cum, pts[:, 1])
            res = np.column_stack([xs, ys])
            res[0], res[-1] = pts[0], pts[-1]   # uçlar birebir korunur
            arc_cache[key] = res
        res = arc_cache[key]
        return res if key == ids else res[::-1]

    out: dict[str, np.ndarray] = {}
    for s, ids in rings_id.items():
        n = len(ids)
        owners = [frozenset(edge_owners[tuple(sorted((ids[i], ids[(i + 1) % n])))]) for i in range(n)]
        breaks = [i for i in range(n) if owners[i - 1] != owners[i]]
        if not breaks:
            # Tek parça halka: kanonik başlangıç = en küçük kimlikli köşe
            start = int(np.argmin(ids))
            breaks = [start]
            single = True
        else:
            single = False
        pieces = []
        for bi, b in enumerate(breaks):
            e = breaks[(bi + 1) % len(breaks)]
            if single or e <= b:
                e += n
            arc = tuple(ids[k % n] for k in range(b, e + 1))
            pts = resample(arc)
            pieces.append(pts[:-1])           # son nokta bir sonraki yayın başı
        out[s] = np.concatenate(pieces, axis=0)
    return out


# ---------------------------------------------------------------------------
# 3) Overpass: Gediz + göller
# ---------------------------------------------------------------------------
def fetch_overpass(bbox_lonlat: tuple[float, float, float, float], refresh: bool) -> dict:
    import requests

    cache = DATA_DIR / "overpass_water.json"
    if cache.exists() and not refresh:
        log(f"  Overpass önbelleği kullanılıyor: {cache.name}")
        return json.loads(cache.read_text(encoding="utf-8"))
    w, s, e, n = bbox_lonlat
    bb = f"{s:.4f},{w:.4f},{n:.4f},{e:.4f}"
    lake_parts = "\n".join(f'  nwr["natural"="water"]["name"~"{rx}"]({bb});' for rx in LAKE_NAME_REGEXES.values())
    query = f"""[out:json][timeout:180];
(
  way["waterway"="river"]["name"~"{RIVER_NAME_REGEX}"]({bb});
{lake_parts}
);
out geom;"""
    last_err = None
    for url in OVERPASS_URLS:
        wait = 10
        for attempt in range(1, OVERPASS_ATTEMPTS + 1):
            try:
                log(f"  Overpass isteği: {url} (deneme {attempt})")
                r = requests.post(url, data={"data": query}, headers={"User-Agent": HTTP_USER_AGENT}, timeout=240)
                if r.status_code == 200:
                    data = r.json()
                    cache.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
                    return data
                last_err = f"HTTP {r.status_code}"
                if r.status_code not in (429, 502, 503, 504):
                    break
            except Exception as ex:  # ağ hatası, JSON hatası
                last_err = repr(ex)
            log(f"    başarısız ({last_err}); {wait} sn sonra tekrar")
            time.sleep(wait)
            wait = min(wait * 2, 120)
    fail(f"Overpass verisi alınamadı: {last_err}")
    return {}


def parse_water(osm: dict):
    """Overpass yanıtından nehir çizgileri ve göl poligonları (lon/lat) üretir."""
    import re
    from shapely.geometry import LineString, Polygon
    from shapely.ops import linemerge, polygonize, unary_union

    river_lines = []
    lakes: dict[str, list] = {k: [] for k in LAKE_NAME_REGEXES}

    def lake_key(name: str) -> str | None:
        for k, rx in LAKE_NAME_REGEXES.items():
            if re.search(rx, name or ""):
                return k
        return None

    for el in osm.get("elements", []):
        tags = el.get("tags", {})
        name = tags.get("name", "")
        if el["type"] == "way" and tags.get("waterway") == "river":
            geom = [(p["lon"], p["lat"]) for p in el.get("geometry", [])]
            if len(geom) >= 2:
                river_lines.append(LineString(geom))
        elif tags.get("natural") == "water":
            key = lake_key(name)
            if key is None:
                continue
            if el["type"] == "way":
                geom = [(p["lon"], p["lat"]) for p in el.get("geometry", [])]
                if len(geom) >= 4:
                    lakes[key].append(Polygon(geom).buffer(0))
            elif el["type"] == "relation":
                outers, inners = [], []
                for m in el.get("members", []):
                    if m.get("type") != "way" or "geometry" not in m:
                        continue
                    line = LineString([(p["lon"], p["lat"]) for p in m["geometry"]])
                    (inners if m.get("role") == "inner" else outers).append(line)
                outer = unary_union(list(polygonize(linemerge(outers)))) if outers else None
                if outer is None or outer.is_empty:
                    continue
                if inners:
                    inner = unary_union(list(polygonize(linemerge(inners))))
                    outer = outer.difference(inner)
                lakes[key].append(outer.buffer(0))
    river = linemerge(river_lines) if river_lines else None
    lake_geoms = {k: unary_union(v) for k, v in lakes.items() if v}
    return river, lake_geoms


# ---------------------------------------------------------------------------
# 5) DEM: Copernicus GLO-30
# ---------------------------------------------------------------------------
def dem_tile_name(lat: int, lon: int) -> str:
    ns = "N" if lat >= 0 else "S"
    ew = "E" if lon >= 0 else "W"
    return f"Copernicus_DSM_COG_10_{ns}{abs(lat):02d}_00_{ew}{abs(lon):03d}_00_DEM"


def download_dem_tiles(bbox_lonlat) -> list[Path]:
    import requests

    w, s, e, n = bbox_lonlat
    tiles_dir = DATA_DIR / "dem"
    tiles_dir.mkdir(parents=True, exist_ok=True)
    paths = []
    for lat in range(math.floor(s), math.floor(n) + 1):
        for lon in range(math.floor(w), math.floor(e) + 1):
            name = dem_tile_name(lat, lon)
            dst = tiles_dir / f"{name}.tif"
            if dst.exists() and dst.stat().st_size > 0:
                log(f"  [var] {dst.name}")
                paths.append(dst)
                continue
            url = f"{DEM_BUCKET_URL}/{name}/{name}.tif"
            for attempt in range(1, 5):
                try:
                    with requests.get(url, stream=True, timeout=120, headers={"User-Agent": HTTP_USER_AGENT}) as r:
                        if r.status_code == 404:
                            log(f"  [yok] {name} (bucket'ta bu tile yok, atlanıyor)")
                            break
                        r.raise_for_status()
                        total = int(r.headers.get("Content-Length", 0))
                        tmp = dst.with_suffix(".part")
                        got = 0
                        with open(tmp, "wb") as f:
                            for chunk in r.iter_content(chunk_size=1 << 20):
                                f.write(chunk)
                                got += len(chunk)
                        if total and got != total:
                            raise IOError(f"eksik indirme {got}/{total}")
                        tmp.replace(dst)
                        log(f"  [indi] {dst.name} ({got / 1e6:.1f} MB)")
                        paths.append(dst)
                        break
                except Exception as ex:
                    log(f"    indirme hatası ({ex}); tekrar deneniyor")
                    time.sleep(5 * attempt)
            else:
                fail(f"DEM tile indirilemedi: {url}")
    if not paths:
        fail("Hiç DEM tile'ı bulunamadı")
    return paths


def build_dem(tile_paths, bbox_lonlat, utm_bounds_m) -> tuple[np.ndarray, "Affine"]:
    import rasterio
    from rasterio.merge import merge
    from rasterio.transform import from_origin
    from rasterio.warp import Resampling, reproject

    out_path = DATA_DIR / "dem_utm_250m.tif"
    xmin, ymin, xmax, ymax = utm_bounds_m
    res = DEM_RESOLUTION_M
    margin = DEM_MARGIN_KM * 1000
    xmin = math.floor((xmin - margin) / res) * res
    ymin = math.floor((ymin - margin) / res) * res
    xmax = math.ceil((xmax + margin) / res) * res
    ymax = math.ceil((ymax + margin) / res) * res
    width, height = int((xmax - xmin) / res), int((ymax - ymin) / res)
    dst_transform = from_origin(xmin, ymax, res, res)

    if out_path.exists():
        with rasterio.open(out_path) as ds:
            if ds.transform == dst_transform and ds.width == width and ds.height == height:
                log(f"  [var] {out_path.name}")
                return ds.read(1).astype(np.float64), ds.transform

    w, s, e, n = bbox_lonlat
    pad = 0.1
    srcs = [rasterio.open(p) for p in tile_paths]
    try:
        mosaic, src_transform = merge(srcs, bounds=(w - pad, s - pad, e + pad, n + pad))
        src_crs = srcs[0].crs
        nodata = srcs[0].nodata
    finally:
        for ds in srcs:
            ds.close()
    dst = np.full((height, width), np.nan, dtype=np.float32)
    reproject(
        source=mosaic[0].astype(np.float32),
        destination=dst,
        src_transform=src_transform,
        src_crs=src_crs,
        src_nodata=nodata,
        dst_transform=dst_transform,
        dst_crs=TARGET_CRS,
        dst_nodata=np.nan,
        resampling=Resampling.average,
    )
    nan = np.isnan(dst)
    if nan.any():
        log(f"  uyarı: {int(nan.sum())} boş DEM hücresi 0 m ile dolduruldu")
        dst[nan] = 0.0
    with rasterio.open(
        out_path, "w", driver="GTiff", width=width, height=height, count=1, dtype="float32",
        crs=TARGET_CRS, transform=dst_transform, compress="deflate",
    ) as ds:
        ds.write(dst, 1)
    log(f"  DEM: {width}×{height} hücre, {res} m, min {dst.min():.0f} m, max {dst.max():.0f} m")
    return dst.astype(np.float64), dst_transform


class DemSampler:
    """Sahne koordinatında (km, orijin merkezli) bilineer DEM örnekleme; sonuç metre."""

    def __init__(self, dem: np.ndarray, transform, origin_m: tuple[float, float]):
        self.dem = dem
        self.t = transform
        self.ox, self.oy = origin_m

    def elevation_m(self, x_km, y_km) -> np.ndarray:
        from scipy.ndimage import map_coordinates

        x = np.asarray(x_km, dtype=np.float64) * 1000.0 + self.ox
        y = np.asarray(y_km, dtype=np.float64) * 1000.0 + self.oy
        col = (x - self.t.c) / self.t.a - 0.5
        row = (y - self.t.f) / self.t.e - 0.5
        return map_coordinates(self.dem, [row.ravel(), col.ravel()], order=1, mode="nearest").reshape(x.shape)

    def scene_z(self, x_km, y_km) -> np.ndarray:
        return self.elevation_m(x_km, y_km) / 1000.0 * VERTICAL_EXAGGERATION


# ---------------------------------------------------------------------------
# 6) İlçe blokları
# ---------------------------------------------------------------------------
def build_block(ring: np.ndarray, sampler: DemSampler) -> tuple[np.ndarray, list, dict]:
    """Kapalı manifold blok: üst yüz (CDT), yan duvarlar (dörtgen), alt yüz."""
    import shapely
    import triangle
    from shapely.geometry import Polygon

    poly = Polygon(ring)
    n_ring = len(ring)
    s = GRID_SPACING_KM
    minx, miny, maxx, maxy = poly.bounds
    gx = np.arange(math.ceil(minx / s) * s, maxx, s)
    gy = np.arange(math.ceil(miny / s) * s, maxy, s)
    xx, yy = np.meshgrid(gx, gy)
    xx, yy = xx.ravel(), yy.ravel()
    inside = shapely.contains_xy(poly, xx, yy)
    xx, yy = xx[inside], yy[inside]
    dist = shapely.distance(poly.exterior, shapely.points(xx, yy))
    keep = dist > INTERIOR_MIN_EDGE_DIST * s
    interior = np.column_stack([xx[keep], yy[keep]])

    top_xy = np.vstack([ring, interior])
    segs = np.column_stack([np.arange(n_ring), (np.arange(n_ring) + 1) % n_ring])
    tri = triangle.triangulate({"vertices": top_xy, "segments": segs}, "p")
    if len(tri["vertices"]) != len(top_xy):
        raise RuntimeError(f"triangle {len(tri['vertices']) - len(top_xy)} ek nokta ekledi (sınır kendini kesiyor olabilir)")
    top_tris = np.asarray(tri["triangles"], dtype=np.int64)
    # CCW (normal +Z) garanti et
    p = top_xy[top_tris]
    area2 = (p[:, 1, 0] - p[:, 0, 0]) * (p[:, 2, 1] - p[:, 0, 1]) - (p[:, 2, 0] - p[:, 0, 0]) * (p[:, 1, 1] - p[:, 0, 1])
    top_tris[area2 < 0] = top_tris[area2 < 0][:, [0, 2, 1]]
    top_tris = top_tris[np.abs(area2) > 1e-12]

    z_top = sampler.scene_z(top_xy[:, 0], top_xy[:, 1])
    n_top = len(top_xy)
    bottom_xyz = np.column_stack([ring, np.full(n_ring, BASE_Z)])
    verts = np.vstack([np.column_stack([top_xy, z_top]), bottom_xyz])

    faces: list = [tuple(t) for t in top_tris.tolist()]
    # Duvarlar: (top_i, bot_i, bot_i+1, top_i+1) → CCW halka için dışa bakan normal
    for i in range(n_ring):
        j = (i + 1) % n_ring
        faces.append((i, n_top + i, n_top + j, j))
    # Alt yüz: sadece halka ile CDT, ters çevrilmiş (normal -Z)
    btri = triangle.triangulate({"vertices": ring, "segments": segs}, "p")
    if len(btri["vertices"]) != n_ring:
        raise RuntimeError("alt yüz üçgenlemesinde ek nokta oluştu")
    bt = np.asarray(btri["triangles"], dtype=np.int64)
    p = ring[bt]
    area2 = (p[:, 1, 0] - p[:, 0, 0]) * (p[:, 2, 1] - p[:, 0, 1]) - (p[:, 2, 0] - p[:, 0, 0]) * (p[:, 1, 1] - p[:, 0, 1])
    bt[area2 < 0] = bt[area2 < 0][:, [0, 2, 1]]
    bt = bt[np.abs(area2) > 1e-12]
    for a, b, c in bt.tolist():
        faces.append((n_top + a, n_top + c, n_top + b))

    stats = {
        "vertices": len(verts),
        "faces": len(faces),
        "interior_points": len(interior),
        "ring_points": n_ring,
        "z_top_min": float(z_top.min()),
        "z_top_max": float(z_top.max()),
    }
    return verts, faces, stats


def check_manifold(verts: np.ndarray, faces: list) -> tuple[bool, str]:
    directed: dict[tuple[int, int], int] = {}
    for f in faces:
        n = len(f)
        if len(set(f)) != n:
            return False, f"dejenere yüz {f}"
        for i in range(n):
            e = (f[i], f[(i + 1) % n])
            directed[e] = directed.get(e, 0) + 1
    for (a, b), c in directed.items():
        if c != 1:
            return False, f"kenar {a}->{b} {c} kez kullanılmış (yönelim tutarsız)"
        if directed.get((b, a), 0) != 1:
            return False, f"kenar {a}-{b} açık (tek yüze ait)"
    used = {i for f in faces for i in f}
    if len(used) != len(verts):
        return False, f"{len(verts) - len(used)} kullanılmayan köşe"
    # Hacim (diverjans) > 0 → normaller dışa bakıyor
    vol = 0.0
    for f in faces:
        p0 = verts[f[0]]
        for k in range(1, len(f) - 1):
            vol += np.dot(p0, np.cross(verts[f[k]], verts[f[k + 1]])) / 6.0
    if vol <= 0:
        return False, f"hacim negatif ({vol:.3f}); normaller içe bakıyor"
    return True, f"hacim {vol:.1f} km³"


def write_ply(path: Path, verts: np.ndarray, faces: list) -> None:
    header = (
        "ply\nformat binary_little_endian 1.0\n"
        f"comment manisa map pipeline, units km (UTM 35N, origin-centred), VE={VERTICAL_EXAGGERATION}\n"
        f"element vertex {len(verts)}\nproperty float x\nproperty float y\nproperty float z\n"
        f"element face {len(faces)}\nproperty list uchar int vertex_indices\nend_header\n"
    )
    with open(path, "wb") as f:
        f.write(header.encode("ascii"))
        f.write(np.asarray(verts, dtype="<f4").tobytes())
        for n in (3, 4):
            group = [fc for fc in faces if len(fc) == n]
            if not group:
                continue
            dt = np.dtype([("n", "u1"), ("i", "<i4", (n,))])
            arr = np.empty(len(group), dtype=dt)
            arr["n"] = n
            arr["i"] = np.asarray(group, dtype="<i4")
            f.write(arr.tobytes())


# ---------------------------------------------------------------------------
# 7) Su
# ---------------------------------------------------------------------------
def triangulate_polygon(poly) -> tuple[np.ndarray, np.ndarray]:
    import triangle

    verts, segs, holes = [], [], []

    def add_ring(coords):
        c = list(coords)[:-1]
        base = len(verts)
        verts.extend(c)
        for i in range(len(c)):
            segs.append((base + i, base + (i + 1) % len(c)))

    add_ring(poly.exterior.coords)
    from shapely.geometry import Polygon

    for interior in poly.interiors:
        add_ring(interior.coords)
        rp = Polygon(interior).representative_point()
        holes.append((rp.x, rp.y))
    data = {"vertices": np.asarray(verts), "segments": np.asarray(segs)}
    if holes:
        data["holes"] = np.asarray(holes)
    t = triangle.triangulate(data, "p")
    return np.asarray(t["vertices"]), np.asarray(t["triangles"])


def build_water(river_ll, lakes_ll, to_km, province, district_polys, sampler) -> dict:
    from shapely.geometry import LineString, MultiLineString, Polygon, MultiPolygon
    from shapely.ops import unary_union
    import shapely

    def transform(fn, geom):
        return shapely.transform(geom, lambda xy: np.column_stack(fn(xy[:, 0], xy[:, 1])))

    def lines_of(g):
        if g is None or g.is_empty:
            return []
        if isinstance(g, LineString):
            return [g]
        if isinstance(g, MultiLineString):
            return list(g.geoms)
        return [x for x in getattr(g, "geoms", []) if isinstance(x, LineString)]

    def polys_of(g):
        if g is None or g.is_empty:
            return []
        if isinstance(g, Polygon):
            return [g]
        return [x for x in getattr(g, "geoms", []) if isinstance(x, Polygon)]

    lakes_out = []
    lake_union_km = []
    for name, geom in lakes_ll.items():
        g = transform(to_km, geom).intersection(province)
        g = g.simplify(LAKE_SIMPLIFY_KM, preserve_topology=True)
        if g.is_empty:
            log(f"  uyarı: {name} il sınırları içinde değil")
            continue
        lake_union_km.append(g)
        # Göl seviyesi: göl içindeki DEM örneklerinin medyanı (Copernicus'ta göller düzleştirilmiş)
        minx, miny, maxx, maxy = g.bounds
        s = LAKE_LEVEL_SAMPLE_KM
        xx, yy = np.meshgrid(np.arange(minx, maxx, s), np.arange(miny, maxy, s))
        mask = shapely.contains_xy(g, xx.ravel(), yy.ravel())
        if mask.sum() < 3:
            rp = g.representative_point()
            elev = float(sampler.elevation_m(np.array([rp.x]), np.array([rp.y]))[0])
        else:
            elev = float(np.median(sampler.elevation_m(xx.ravel()[mask], yy.ravel()[mask])))
        z = elev / 1000.0 * VERTICAL_EXAGGERATION
        for slug, dpoly in district_polys.items():
            piece = g.intersection(dpoly)
            for part in polys_of(piece):
                if part.area < 1e-4:
                    continue
                v, t = triangulate_polygon(part)
                lakes_out.append({
                    "name": name,
                    "slug": slug,
                    "elevation_m": round(elev, 2),
                    "z": round(z, 5),
                    "area_km2": round(part.area, 4),
                    "vertices": np.round(v, 5).tolist(),
                    "triangles": np.asarray(t, dtype=int).tolist(),
                    "rings": [np.round(np.asarray(part.exterior.coords), 5).tolist()]
                    + [np.round(np.asarray(r.coords), 5).tolist() for r in part.interiors],
                })
        log(f"  {name}: seviye {elev:.1f} m, {g.area:.1f} km²")

    rivers_out = []
    if river_ll is not None:
        g = transform(to_km, river_ll).intersection(province)
        if lake_union_km:
            g = g.difference(unary_union(lake_union_km).buffer(LAKE_REMOVE_RIVER_BUFFER_KM))
        from shapely.ops import linemerge

        merged = linemerge(lines_of(g)) if lines_of(g) else None
        total = 0.0
        for line in lines_of(merged):
            if line.length < 0.2:
                continue
            c = np.asarray(line.coords)[:, :2]
            z = sampler.scene_z(c[:, 0], c[:, 1])
            rivers_out.append({"name": "Gediz Nehri", "points": np.round(np.column_stack([c, z]), 5).tolist()})
            total += line.length
        log(f"  Gediz: {len(rivers_out)} parça, {total:.1f} km (il içinde, göller hariç)")
    return {
        "units": "km; x/y = UTM 35N orijin merkezli, z = sahne birimi (DEM km × VERTICAL_EXAGGERATION)",
        "vertical_exaggeration": VERTICAL_EXAGGERATION,
        "rivers": rivers_out,
        "lakes": lakes_out,
    }


# ---------------------------------------------------------------------------
# Ana akış
# ---------------------------------------------------------------------------
def main() -> None:
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--refresh-water", action="store_true", help="Overpass önbelleğini yok say")
    args = ap.parse_args()

    from pyproj import Transformer
    from shapely.geometry import Polygon
    from shapely.ops import unary_union

    DATA_DIR.mkdir(parents=True, exist_ok=True)
    (DATA_DIR / "districts").mkdir(parents=True, exist_ok=True)

    log("[1/7] İlçe sınırları okunuyor")
    districts = load_districts()
    names = {d["slug"]: d["name"] for d in districts}
    rings_ll = {d["slug"]: clean_ring(d["ring"]) for d in districts}
    log(f"  {len(districts)} ilçe: {', '.join(names[s] for s in sorted(names))}")

    log("[2/7] Sınır topolojisi kontrol ediliyor")
    before = topology_stats(rings_ll)
    log(f"  önce: {len(before['overlaps'])} çakışma, {len(before['holes'])} boşluk (delik), "
        f"{before['unmatched_edges']} eşleşmeyen sınır kenarı, geçersiz: {before['invalid'] or 'yok'}")
    rings_ll, moved = snap_vertices(rings_ll, SNAP_TOLERANCE_DEG)
    rings_ll, inserted = insert_t_junctions(rings_ll, SNAP_TOLERANCE_DEG)
    rings_ll = {s: ensure_ccw(r) for s, r in rings_ll.items()}
    after = topology_stats(rings_ll)
    log(f"  snap: {moved} nokta birleştirildi, {inserted} ortak sınır noktası karşı tarafa eklendi")
    log(f"  sonra: {len(after['overlaps'])} çakışma, {len(after['holes'])} boşluk, "
        f"{after['unmatched_edges']} eşleşmeyen sınır kenarı, il {after['union_parts']} parça")
    if after["overlaps"] or after["holes"] or after["unmatched_edges"] or after["invalid"] or after["union_parts"] != 1:
        fail("Topoloji düzeltilemedi; topology_report.json'a bakın")

    log("[3/7] UTM 35N'e projeksiyon (orijin = il bbox merkezi, birim km)")
    to_utm = Transformer.from_crs("EPSG:4326", TARGET_CRS, always_xy=True)
    rings_m = {s: np.column_stack(to_utm.transform(*np.asarray(r).T)) for s, r in rings_ll.items()}
    allm = np.vstack(list(rings_m.values()))
    xmin, ymin = allm.min(0)
    xmax, ymax = allm.max(0)
    origin = ((xmin + xmax) / 2.0, (ymin + ymax) / 2.0)
    rings_km = {s: (r - np.asarray(origin)) / 1000.0 for s, r in rings_m.items()}

    def to_km(x, y, z=None):
        X, Y = to_utm.transform(x, y)
        return (np.asarray(X) - origin[0]) / 1000.0, (np.asarray(Y) - origin[1]) / 1000.0

    log(f"  orijin: E {origin[0]:.1f} m, N {origin[1]:.1f} m; boyut {(xmax - xmin) / 1000:.1f} × {(ymax - ymin) / 1000:.1f} km")

    # Topolojiyi koruyan ortak yaylarla 250 m yeniden örnekleme (tüm il birlikte)
    rings_rs = build_shared_arcs(rings_km, GRID_SPACING_KM)
    polys_rs = {s: Polygon(r) for s, r in rings_rs.items()}
    bad = [s for s, p in polys_rs.items() if not p.is_valid]
    if bad:
        fail(f"250 m örnekleme sonrası geçersiz poligon: {bad}")
    rs_stats = topology_stats({s: [tuple(p) for p in r] for s, r in rings_rs.items()})
    if rs_stats["overlaps"] or rs_stats["holes"] or rs_stats["unmatched_edges"]:
        fail(f"250 m örnekleme topolojiyi bozdu: {rs_stats}")
    province = unary_union(list(polys_rs.values()))
    log(f"  250 m örnekleme: {sum(len(r) for r in rings_rs.values())} sınır noktası, topoloji korunuyor")

    (DATA_DIR / "topology_report.json").write_text(json.dumps({
        "before": before, "after_snap": after, "after_resample": rs_stats,
        "snapped_points": moved, "inserted_points": inserted,
    }, ensure_ascii=False, indent=2), encoding="utf-8")

    bbox_ll = (
        min(p[0] for r in rings_ll.values() for p in r), min(p[1] for r in rings_ll.values() for p in r),
        max(p[0] for r in rings_ll.values() for p in r), max(p[1] for r in rings_ll.values() for p in r),
    )

    log("[4/7] Copernicus DEM GLO-30")
    tiles = download_dem_tiles(bbox_ll)
    dem, transform_ = build_dem(tiles, bbox_ll, (xmin, ymin, xmax, ymax))
    sampler = DemSampler(dem, transform_, origin)

    log("[5/7] İlçe blokları (.ply)")
    meta, rings_json = [], {}
    zmax_all = 0.0
    for s in sorted(rings_rs):
        ring = rings_rs[s]
        try:
            verts, faces, st = build_block(ring, sampler)
        except RuntimeError as ex:
            fail(f"{s}: {ex}")
        ok, msg = check_manifold(verts, faces)
        if not ok:
            fail(f"{s}.ply manifold değil: {msg}")
        write_ply(DATA_DIR / "districts" / f"{s}.ply", verts, faces)
        zmax_all = max(zmax_all, st["z_top_max"])
        poly = polys_rs[s]
        c = poly.centroid
        meta.append({"slug": s, "name": names[s], "centroid_xy": [round(c.x, 4), round(c.y, 4)], "area_km2": round(poly.area, 2)})
        rings_json[s] = np.round(verts[: len(ring)], 5).tolist()
        log(f"  {s:<11} {st['vertices']:>6} köşe {st['faces']:>6} yüz  z {st['z_top_min']:.2f}–{st['z_top_max']:.2f}  manifold ✓ ({msg})")

    (DATA_DIR / "districts_meta.json").write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
    (DATA_DIR / "district_rings.json").write_text(json.dumps(rings_json), encoding="utf-8")

    log("[6/7] Gediz ve göller (Overpass)")
    osm = fetch_overpass(bbox_ll, args.refresh_water)
    river_ll, lakes_ll = parse_water(osm)
    if river_ll is None:
        fail("Overpass yanıtında Gediz bulunamadı")
    for k in LAKE_NAME_REGEXES:
        if k not in lakes_ll:
            fail(f"Overpass yanıtında '{k}' bulunamadı")
    water = build_water(river_ll, lakes_ll, to_km, province, polys_rs, sampler)
    (DATA_DIR / "water.json").write_text(json.dumps(water, ensure_ascii=False), encoding="utf-8")

    log("[7/7] Meta dosyaları")
    (DATA_DIR / "projection.json").write_text(json.dumps({
        "crs": TARGET_CRS,
        "origin_utm_m": [round(origin[0], 3), round(origin[1], 3)],
        "units": "km",
        "vertical_exaggeration": VERTICAL_EXAGGERATION,
        "base_z": BASE_Z,
        "grid_spacing_km": GRID_SPACING_KM,
        "z_top_max": round(zmax_all, 5),
        "extent_km": [round((xmax - xmin) / 1000, 3), round((ymax - ymin) / 1000, 3)],
    }, indent=2), encoding="utf-8")
    log(f"Bitti: {len(meta)} .ply → {DATA_DIR / 'districts'}")


if __name__ == "__main__":
    main()
