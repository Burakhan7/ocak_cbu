r"""Render katmanlarını birleştirip kontrol eder (Blender dışı, normal Python).

Çalıştırma (tools/map-pipeline klasöründen):
    python compose_check.py <web klasörü> [--check-dir <klasör>]

<web klasörü>: districts.json ve map_full.webp'nin olduğu klasör (ör. ..\..\src\UOM.Web\wwwroot\img\map)
--check-dir:   {slug}_static.webp'lerin olduğu klasör. Verilmezse data/check, boyutu tutmazsa
               data/check_preview denenir. preview.png de bu klasöre yazılır.

1. 17 {slug}_static katmanını birleştirip <check-dir>/preview.png üretir.
2. Birleşik görselin iç bölgesinde alpha < 250 olan piksel (boşluk) arar.
3. districts.json poligonlarının static alpha'sıyla 2 px tolerans içinde örtüştüğünü kontrol eder.
4. Her label kendi ilçesinin siluetinin (parts − holes) içinde mi, iki label arası en az
   LABEL_MIN_DISTANCE_PX mi diye bakar.
5. İlçe ilçe GEÇTİ/KALDI tablosu yazar. Bir kontrol kalırsa çıkış kodu 1 olur.

Birleştirme: katmanlar holdout ile render edildiği için kenar piksellerinde alpha'ları
birbirini tamamlar (ör. 0.4 + 0.6). Bu yüzden katmanlar premultiplied TOPLAMA ile
birleştirilir; sonuç sıradan bağımsızdır. Web'de karşılığı her static <img> için
CSS `mix-blend-mode: plus-lighter` kullanmaktır.
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np

# ============================================================================
# AYARLANABİLİR PARAMETRELER
# ============================================================================
GAP_ALPHA_MIN = 250          # iç bölgede bunun altındaki alpha = boşluk
INTERIOR_ERODE_PX = 3        # harita dış kenarından bu kadar içerisi "iç bölge"
POLYGON_TOLERANCE_PX = 2     # poligon ↔ alpha uyumu toleransı
ALPHA_MASK_MIN = 128         # static alpha maskesi eşiği
MAX_REPORTED_GAPS = 15
LABEL_MIN_DISTANCE_PX = 60   # iki ilçe etiketi arasındaki en küçük uzaklık (tam boy px)
HERE = Path(__file__).resolve().parent
CHECK_DIR_CANDIDATES = (HERE / "data" / "check", HERE / "data" / "check_preview")
# ============================================================================


def main() -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    import argparse

    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("folder", help="web klasörü (districts.json, map_full.webp)")
    ap.add_argument("--check-dir", help="static katmanların klasörü")
    args = ap.parse_args()
    from PIL import Image, ImageDraw
    from scipy import ndimage

    folder = Path(args.folder).resolve()
    meta_path = folder / "districts.json"
    if not meta_path.exists():
        print(f"HATA: {meta_path} yok")
        return 2
    meta = json.loads(meta_path.read_text(encoding="utf-8"))
    W, H = meta["width"], meta["height"]
    districts = meta["districts"]
    slugs = [d["slug"] for d in districts]

    def static_size(d: Path):
        p = d / f"{slugs[0]}_static.webp"
        if not p.exists():
            return None
        with Image.open(p) as im:
            return im.size

    if args.check_dir:
        check_dir = Path(args.check_dir).resolve()
    else:
        check_dir = next((d for d in CHECK_DIR_CANDIDATES if static_size(d) == (W, H)), CHECK_DIR_CANDIDATES[0])
    print(f"Static katmanlar: {check_dir}")

    # ---- 1) Birleştirme ----
    acc_rgb = np.zeros((H, W, 3), dtype=np.float64)
    acc_a = np.zeros((H, W), dtype=np.float64)
    alphas: dict[str, np.ndarray] = {}
    missing = []
    for s in slugs:
        p = check_dir / f"{s}_static.webp"
        if not p.exists():
            missing.append(p.name)
            continue
        with Image.open(p) as im:
            arr = np.asarray(im.convert("RGBA"), dtype=np.float64) / 255.0
        if arr.shape[:2] != (H, W):
            print(f"HATA: {p.name} boyutu {arr.shape[1]}×{arr.shape[0]}, districts.json {W}×{H}")
            return 2
        a = arr[..., 3]
        alphas[s] = a
        acc_rgb += arr[..., :3] * a[..., None]
        acc_a += a
    if missing:
        print(f"HATA: eksik static katman(lar): {', '.join(missing)}")
        return 2
    over = acc_a > 1.0 + 2.0 / 255
    acc_a_c = np.clip(acc_a, 0.0, 1.0)
    rgb = np.where(acc_a_c[..., None] > 0, acc_rgb / np.maximum(acc_a, 1e-9)[..., None], 0.0)
    out = np.dstack([np.clip(rgb, 0, 1), acc_a_c])
    Image.fromarray((out * 255 + 0.5).astype(np.uint8), "RGBA").save(check_dir / "preview.png")
    print(f"{check_dir / 'preview.png'} yazıldı ({W}×{H}, {len(slugs)} katman, toplamalı birleştirme)")

    # ---- 2) Boşluk kontrolü ----
    A = np.round(acc_a_c * 255.0)
    region = ndimage.binary_fill_holes(A > 0)
    interior = ndimage.binary_erosion(region, iterations=INTERIOR_ERODE_PX)
    low = interior & (A < GAP_ALPHA_MIN)

    # Referans (map_full: tüm ilçeler tek render'da). İl dış sınırındaki girintilerde, bir sırtın
    # üstünden il dışındaki boşluğa bakan piksel gerçekten saydamdır; bu bir birleştirme hatası
    # değildir. Gerçek boşluk = referansta opak olup birleşimde olmayan piksel.
    ref_path = folder / "map_full.webp"
    see_through = np.zeros_like(low)
    if ref_path.exists():
        with Image.open(ref_path) as im:
            ref_a = np.asarray(im.convert("RGBA"), dtype=np.float64)[..., 3]
        if ref_a.shape != (H, W):
            print(f"HATA: map_full.webp boyutu districts.json ile uyuşmuyor")
            return 2
        see_through = low & (ref_a < GAP_ALPHA_MIN)
        gaps = low & ~see_through
        diff = np.abs(A - ref_a)
        print(f"\nReferansla fark (map_full): en büyük {int(diff.max())}/255, "
              f">{255 - GAP_ALPHA_MIN} olan {int((diff > 255 - GAP_ALPHA_MIN).sum())} px")
    else:
        print("\nuyarı: map_full.webp yok; il dışına bakan saydam pencereler de boşluk sayılacak")
        gaps = low
    labels, n_gap = ndimage.label(gaps)
    print(f"Boşluk kontrolü: iç bölge {int(interior.sum())} px, alpha<{GAP_ALPHA_MIN} olan {int(low.sum())} px")
    if see_through.any():
        _, n_st = ndimage.label(see_through)
        print(f"  {int(see_through.sum())} px ({n_st} bölge) referansta da saydam: il dışına bakan görüş "
              "penceresi, birleştirme hatası değil")
    print(f"  gerçek boşluk: {int(gaps.sum())} px, {n_gap} bölge")
    if int(over.sum()):
        print(f"  uyarı: {int(over.sum())} pikselde katmanlar üst üste biniyor (alpha toplamı > 1)")

    # Poligon maskeleri (hem boşlukları ilçeye atamak hem 3. kontrol için)
    poly_masks: dict[str, np.ndarray] = {}
    for d in districts:
        img = Image.new("L", (W, H), 0)
        draw = ImageDraw.Draw(img)
        # Koordinatlar piksel köşesi sisteminde (SVG/canvas gibi); PIL piksel merkezi kullanır.
        to_pil = lambda ring: [(x - 0.5, y - 0.5) for x, y in ring]
        for part in d.get("parts") or [d["polygon"]]:
            draw.polygon(to_pil(part), fill=1)
        for hole in d.get("holes") or []:
            draw.polygon(to_pil(hole), fill=0)
        poly_masks[d["slug"]] = np.asarray(img, dtype=bool)

    gap_by_district = {s: 0 for s in slugs}
    if n_gap:
        objs = ndimage.find_objects(labels)
        sizes = ndimage.sum(gaps, labels, range(1, n_gap + 1))
        order = np.argsort(-sizes)
        for rank, idx in enumerate(order):
            sl = objs[idx]
            comp = labels[sl] == idx + 1
            ys, xs = np.nonzero(comp)
            cy, cx = int(ys.mean() + sl[0].start), int(xs.mean() + sl[1].start)
            owners = [s for s in slugs if poly_masks[s][cy, cx]]
            if not owners:
                # en yakın poligon
                dist = {s: ndimage.distance_transform_edt(~poly_masks[s])[cy, cx] for s in slugs}
                owners = [min(dist, key=dist.get)]
            for s in owners:
                gap_by_district[s] += int(sizes[idx])
            if rank < MAX_REPORTED_GAPS:
                print(f"  boşluk #{rank + 1}: {int(sizes[idx])} px, merkez (x={cx}, y={cy}), "
                      f"bbox x {sl[1].start}–{sl[1].stop - 1}, y {sl[0].start}–{sl[0].stop - 1}, ilçe {'/'.join(owners)}")
        if n_gap > MAX_REPORTED_GAPS:
            print(f"  ... ve {n_gap - MAX_REPORTED_GAPS} bölge daha")

    # ---- 3) Poligon ↔ alpha uyumu ----
    print(f"\nPoligon kontrolü (tolerans {POLYGON_TOLERANCE_PX} px):")
    import shapely
    from shapely.geometry import LineString, MultiLineString

    by_slug = {d["slug"]: d for d in districts}
    poly_result = {}
    for s in slugs:
        pm = poly_masks[s]
        am = alphas[s] >= ALPHA_MASK_MIN / 255.0
        # Uyuşmayan her pikselin MERKEZİNİN poligon kenarına gerçek (sürekli) uzaklığı ölçülür.
        d = by_slug[s]
        rings = (d.get("parts") or [d["polygon"]]) + (d.get("holes") or [])
        boundary = MultiLineString([LineString(list(r) + [r[0]]) for r in rings if len(r) >= 2])
        far = np.zeros_like(pm)
        cand = am ^ pm
        ys, xs = np.nonzero(cand)
        if len(xs):
            dist = shapely.distance(boundary, shapely.points(xs + 0.5, ys + 0.5))
            far[ys, xs] = dist > POLYGON_TOLERANCE_PX
        extra = am & ~pm & far       # görselde var, poligonda yok
        lack = pm & ~am & far        # poligonda var, görselde yok
        poly_result[s] = (int(extra.sum()), int(lack.sum()))
        if extra.any() or lack.any():
            bad = extra | lack
            ys, xs = np.nonzero(bad)
            print(f"  {s}: fazla {int(extra.sum())} px, eksik {int(lack.sum())} px, "
                  f"bölge x {xs.min()}–{xs.max()}, y {ys.min()}–{ys.max()}")

    # ---- 4) Etiketler ----
    from shapely.geometry import Point, Polygon

    print(f"\nEtiket kontrolü (siluet içinde, aralarında en az {LABEL_MIN_DISTANCE_PX} px):")
    label_ok = {s: True for s in slugs}
    for s in slugs:
        d = by_slug[s]
        sil = shapely.union_all([Polygon(p) for p in (d.get("parts") or [d["polygon"]])])
        for hole in d.get("holes") or []:
            sil = sil.difference(Polygon(hole))
        lx, ly = d["label"]
        pt = Point(lx, ly)
        if not sil.contains(pt):
            label_ok[s] = False
            print(f"  {s}: label ({lx}, {ly}) siluetin dışında (kenara {sil.boundary.distance(pt):.1f} px)")
        r = d.get("label_radius")
        if r is not None and abs(sil.boundary.distance(pt) - r) > 1.0:
            print(f"  uyarı: {s}: label_radius {r}, ölçülen {sil.boundary.distance(pt):.1f} px")
    closest = None
    for i, a in enumerate(slugs):
        for b in slugs[i + 1:]:
            ax, ay = by_slug[a]["label"]
            bx, by = by_slug[b]["label"]
            dist = ((ax - bx) ** 2 + (ay - by) ** 2) ** 0.5
            if closest is None or dist < closest[0]:
                closest = (dist, a, b)
            if dist < LABEL_MIN_DISTANCE_PX:
                label_ok[a] = label_ok[b] = False
                print(f"  {a} ↔ {b}: {dist:.1f} px (< {LABEL_MIN_DISTANCE_PX})")
    if closest:
        print(f"  en yakın çift: {closest[1]} ↔ {closest[2]}, {closest[0]:.1f} px")

    # ---- 5) Tablo ----
    print("\n{:<12} {:>9} {:>11} {:>11} {:>7}  {}".format("ilçe", "boşluk", "poly fazla", "poly eksik", "label", "sonuç"))
    print("-" * 64)
    failed = 0
    for s in slugs:
        g = gap_by_district[s]
        ex, la = poly_result[s]
        ok = g == 0 and ex == 0 and la == 0 and label_ok[s]
        failed += not ok
        print("{:<12} {:>9} {:>11} {:>11} {:>7}  {}".format(
            s, g, ex, la, "ok" if label_ok[s] else "HATA", "GEÇTİ" if ok else "KALDI"))
    print("-" * 64)
    print(f"{len(slugs) - failed}/{len(slugs)} ilçe geçti" + ("" if n_gap == 0 else f"; toplam {n_gap} boşluk bölgesi"))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
