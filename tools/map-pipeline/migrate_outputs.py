"""Eski çıktı düzenini yeniden render etmeden yeni düzene taşır (Blender dışı, normal Python).

Çalıştırma (tools/map-pipeline klasöründen):
    python migrate_outputs.py            # taşı + 1600 px sürümlerini üret
    python migrate_outputs.py --dry-run  # sadece ne yapılacağını göster

Yaptıkları:
1. Web klasöründeki {slug}_static.webp ve preview.png dosyalarını data/check/ altına taşır.
2. Web klasöründe kalan her WebP için {ad}-1600.webp üretir (eksikse ya da kaynak daha yeniyse).
3. districts.json'a "sizes" alanını ekler.
4. Web klasöründe beklenmeyen bir dosya kalırsa listeler (silmez).

Tekrar çalıştırmak güvenlidir; yapılmış adımları atlar.
Not: 1600 sürümleri burada 3200 px WebP'den üretilir (render_layers.py ise doğrudan PNG'den).
"""
from __future__ import annotations

import argparse
import json
import shutil
import sys
from pathlib import Path

from render_layers import SMALL_WIDTH, save_small, small_name

# ============================================================================
# AYARLANABİLİR PARAMETRELER
# ============================================================================
HERE = Path(__file__).resolve().parent
WEB_DIR = HERE.parent.parent / "src" / "UOM.Web" / "wwwroot" / "img" / "map"
CHECK_DIR = HERE / "data" / "check"
GLOBAL_LAYERS = ("map_full", "base_shadow")
DISTRICT_LAYERS = ("full", "pit")
# ============================================================================


def human(n: int) -> str:
    return f"{n / 1024 / 1024:.1f} MB" if n >= 1024 * 1024 else f"{n / 1024:.0f} KB"


def main() -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--web", default=str(WEB_DIR), help="web çıktı klasörü")
    ap.add_argument("--check-dir", default=str(CHECK_DIR), help="static katmanların taşınacağı klasör")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()
    web, check = Path(args.web).resolve(), Path(args.check_dir).resolve()
    dry = args.dry_run

    meta_path = web / "districts.json"
    if not meta_path.exists():
        print(f"HATA: {meta_path} yok")
        return 2
    meta = json.loads(meta_path.read_text(encoding="utf-8"))
    slugs = [d["slug"] for d in meta["districts"]]
    if not dry:
        check.mkdir(parents=True, exist_ok=True)

    # 1) static + preview → data/check
    moved = 0
    for name in [f"{s}_static.webp" for s in slugs] + ["preview.png"]:
        src = web / name
        if not src.exists():
            continue
        print(f"  taşı   {name} → {check.name}/")
        if not dry:
            shutil.move(str(src), str(check / name))   # hedefte varsa üzerine yazar
        moved += 1

    # 2) 1600 px sürümleri
    from PIL import Image

    expected = [f"{g}.webp" for g in GLOBAL_LAYERS] + [f"{s}_{k}.webp" for s in slugs for k in DISTRICT_LAYERS]
    made, skipped, missing = 0, 0, []
    for name in expected:
        src = web / name
        if not src.exists():
            missing.append(name)
            continue
        dst = small_name(src)
        if dst.exists() and dst.stat().st_mtime >= src.stat().st_mtime:
            skipped += 1
            continue
        print(f"  üret   {dst.name}")
        if not dry:
            with Image.open(src) as im:
                if not save_small(im.convert("RGBA"), dst):
                    print(f"    atlandı: {name} zaten {SMALL_WIDTH} px veya daha dar")
                    continue
        made += 1

    # 3) districts.json → sizes
    W = meta["width"]
    sizes = [W] + ([SMALL_WIDTH] if W > SMALL_WIDTH else [])
    if meta.get("sizes") != sizes:
        print(f"  districts.json: sizes = {sizes}")
        if not dry:
            ordered = {}
            for k, v in meta.items():
                if k == "sizes":
                    continue
                ordered[k] = v
                if k == "height":
                    ordered["sizes"] = sizes
            meta_path.write_text(json.dumps(ordered, ensure_ascii=False, indent=1), encoding="utf-8")

    # 4) Beklenmeyen dosyalar
    allowed = set(expected) | {small_name(web / n).name for n in expected} | {"districts.json"}
    extra = sorted(p.name for p in web.iterdir() if p.name not in allowed)

    print(f"\nTaşınan: {moved}, üretilen 1600 sürümü: {made}, zaten güncel: {skipped}")
    if missing:
        print(f"UYARI: web klasöründe eksik katman(lar): {', '.join(missing)}")
    if extra:
        print(f"UYARI: web klasöründe beklenmeyen dosya(lar): {', '.join(extra)}")
    files = [p for p in web.iterdir() if p.is_file()]
    total = sum(p.stat().st_size for p in files)
    full_size = sum(p.stat().st_size for p in files if p.suffix == ".webp" and not p.stem.endswith(f"-{SMALL_WIDTH}"))
    small_size = sum(p.stat().st_size for p in files if p.stem.endswith(f"-{SMALL_WIDTH}"))
    print(f"{web}: {len(files)} dosya, toplam {human(total)} "
          f"(3200 px: {human(full_size)}, {SMALL_WIDTH} px: {human(small_size)}, "
          f"districts.json: {human((web / 'districts.json').stat().st_size)})")
    return 1 if (missing or extra) else 0


if __name__ == "__main__":
    sys.exit(main())
