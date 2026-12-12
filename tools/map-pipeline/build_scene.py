"""Manisa ilçe bloklarından render'a hazır Blender sahnesi kurar.

Çalıştırma (tools/map-pipeline klasöründen):
    blender --background --python build_scene.py -- --out scene.blend

Girdi: prepare_data.py'nin data/ altına yazdığı dosyalar.
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Euler, Matrix, Vector
from mathutils.bvhtree import BVHTree

# ============================================================================
# AYARLANABİLİR PARAMETRELER
# ============================================================================
HERE = Path(__file__).resolve().parent
DATA_DIR = HERE / "data"

# Arazi materyali
COLOR_PLAIN = "#5f7d32"          # ova (canlı yeşil)
COLOR_HILL_LOW = "#6f7a38"       # alçak tepe (zeytin)
COLOR_HILL = "#77703f"           # tepe (zeytin/kahve)
COLOR_HILL_HIGH = "#7a6448"      # yüksek tepe (kahve)
COLOR_ROCK = "#8b8781"           # gri kaya
COLOR_PEAK = "#dcdad5"           # en yüksek %3 (açık gri)
PEAK_FRACTION = 0.03
FIELD_COLORS = ("#6d8c34", "#93a04a", "#c4b45c")   # tarla tonları (yeşil/sarı)
FIELD_OPACITY = 0.35
FIELD_CELL_SCALE = 1.4           # Voronoi ölçeği (1/km); büyüdükçe tarlalar küçülür
COLOR_NOISE_SCALE = 2.5
COLOR_NOISE_AMOUNT = 0.12
BUMP_STRENGTH = 0.15
TOP_ROUGHNESS = 0.92

# Yan duvar
WALL_COLORS = ("#6b4a2b", "#8a6238", "#4e3620", "#a07a4f")
WALL_BAND_SCALE = 1.1
WALL_BAND_DISTORTION = 3.0
GRASS_COLOR = "#4f6b2a"
GRASS_STRIP_KM = 0.09            # üst kenardaki çim şeridi kalınlığı

# Su
RIVER_WIDTH_KM = 0.35
RIVER_STEP_KM = 0.1              # şerit boyunca köşe aralığı
WATER_OFFSET = 0.02              # arazinin bu kadar üstünde
WATER_COLOR = "#3fa3a0"
WATER_ROUGHNESS = 0.18
WATER_EMISSION = 0.12

# Ağaçlar (Geometry Nodes)
TREE_DENSITY_MAX = 1.6           # en uygun bölgede km² başına ağaç
TREE_DENSITY_MIN = 0.06          # ova / kayalık tabanı
TREE_SCALE = (0.15, 0.30)
TREE_LEAF_COLORS = ("#3f6a2a", "#4d7a2f", "#5c7f34")
TREE_TRUNK_COLOR = "#5a3d24"

# Zemin, kamera, ışık
GROUND_SIZE_FACTOR = 4.0
CAMERA_ROTATION_DEG = (55.0, 0.0, 0.0)
CAMERA_MARGIN = 0.08             # her kenarda boşluk (kadrajın oranı)
SUN_AZIMUTH_DEG = 315.0          # kuzeyden saat yönünde
SUN_ELEVATION_DEG = 40.0
SUN_STRENGTH = 4.0
SUN_ANGLE_DEG = 3.0
SUN_COLOR = "#fff1dc"
WORLD_COLOR = "#bcd8f0"
WORLD_STRENGTH = 0.4

# Render
RESOLUTION = (3200, 1800)
SAMPLES = 96
RENDER_SEED = 0
# ============================================================================


def log(msg: str) -> None:
    print(msg, flush=True)


def hex_to_linear(h: str, alpha: float = 1.0) -> tuple[float, float, float, float]:
    h = h.lstrip("#")
    out = []
    for i in (0, 2, 4):
        c = int(h[i:i + 2], 16) / 255.0
        out.append(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4)
    return (*out, alpha)


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="build_scene.py")
    ap.add_argument("--out", required=True, help="kaydedilecek .blend yolu")
    return ap.parse_args(argv)


# ---------------------------------------------------------------------------
# Yardımcılar
# ---------------------------------------------------------------------------
class NodeBuilder:
    """Node ağacı kurarken kısa yazım için."""

    def __init__(self, tree):
        self.tree = tree
        self.nodes = tree.nodes
        self.links = tree.links
        self._x = 0

    def node(self, kind: str, **props):
        n = self.nodes.new(kind)
        n.location = (self._x, 0)
        self._x += 40
        for k, v in props.items():
            setattr(n, k, v)
        return n

    def link(self, out_sock, in_sock):
        link = self.links.new(out_sock, in_sock)
        if not link.is_valid:
            raise RuntimeError(f"geçersiz bağlantı {out_sock.node.name}.{out_sock.name} → {in_sock.node.name}.{in_sock.name}")
        return link

    def math(self, op: str, a, b=None, clamp: bool = False):
        n = self.node("ShaderNodeMath", operation=op, use_clamp=clamp)
        self._feed(n.inputs[0], a)
        if b is not None:
            self._feed(n.inputs[1], b)
        return n.outputs[0]

    def map_range(self, value, fmin, fmax, tmin=0.0, tmax=1.0, interp="LINEAR"):
        n = self.node("ShaderNodeMapRange", interpolation_type=interp, clamp=True)
        self._feed(n.inputs["Value"], value)
        n.inputs["From Min"].default_value = fmin
        n.inputs["From Max"].default_value = fmax
        n.inputs["To Min"].default_value = tmin
        n.inputs["To Max"].default_value = tmax
        return n.outputs["Result"]

    def mix_color(self, fac, a, b, blend="MIX"):
        n = self.node("ShaderNodeMix", data_type="RGBA", blend_type=blend, clamp_result=True)
        ins = [s for s in n.inputs if s.enabled]
        fac_in = next(s for s in ins if s.name == "Factor")
        a_in = next(s for s in ins if s.name == "A")
        b_in = next(s for s in ins if s.name == "B")
        self._feed(fac_in, fac)
        self._feed(a_in, a)
        self._feed(b_in, b)
        return next(s for s in n.outputs if s.enabled and s.name == "Result")

    def ramp(self, fac, stops, interp="LINEAR"):
        n = self.node("ShaderNodeValToRGB")
        cr = n.color_ramp
        cr.interpolation = interp
        while len(cr.elements) > 1:
            cr.elements.remove(cr.elements[-1])
        cr.elements[0].position = stops[0][0]
        cr.elements[0].color = hex_to_linear(stops[0][1])
        for pos, col in stops[1:]:
            e = cr.elements.new(pos)
            e.color = hex_to_linear(col)
        self._feed(n.inputs["Factor"], fac)
        return n.outputs["Color"]

    def _feed(self, sock, val):
        if hasattr(val, "is_output") and val.is_output:
            self.link(val, sock)
        elif isinstance(val, str):
            sock.default_value = hex_to_linear(val)
        elif isinstance(val, (tuple, list)):
            sock.default_value = val
        else:
            sock.default_value = val


def new_material(name: str):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    mat.node_tree.nodes.clear()
    return mat


def simple_material(name: str, color: str, roughness: float = 0.8, emission: float = 0.0):
    mat = new_material(name)
    nb = NodeBuilder(mat.node_tree)
    bsdf = nb.node("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = hex_to_linear(color)
    bsdf.inputs["Roughness"].default_value = roughness
    if emission > 0:
        bsdf.inputs["Emission Color"].default_value = hex_to_linear(color)
        bsdf.inputs["Emission Strength"].default_value = emission
    out = nb.node("ShaderNodeOutputMaterial")
    nb.link(bsdf.outputs["BSDF"], out.inputs["Surface"])
    mat.diffuse_color = hex_to_linear(color)
    return mat


def mesh_object(name: str, verts, faces, collection, material=None):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], [tuple(f) for f in faces])
    me.validate(clean_customdata=False)
    me.update()
    ob = bpy.data.objects.new(name, me)
    collection.objects.link(ob)
    if material is not None:
        me.materials.append(material)
    return ob


# ---------------------------------------------------------------------------
# 1) İlçeler
# ---------------------------------------------------------------------------
def import_districts(meta: list[dict], base_z: float, coll) -> dict[str, bpy.types.Object]:
    objs = {}
    for m in meta:
        slug = m["slug"]
        path = DATA_DIR / "districts" / f"{slug}.ply"
        if not path.exists():
            raise SystemExit(f"HATA: {path} yok; önce prepare_data.py çalıştırın")
        bpy.ops.object.select_all(action="DESELECT")
        bpy.ops.wm.ply_import(filepath=str(path), merge_verts=False)
        ob = bpy.context.selected_objects[0]
        for c in list(ob.users_collection):
            c.objects.unlink(ob)
        coll.objects.link(ob)
        ob.name = slug
        ob.data.name = slug
        ob["district_name"] = m["name"]
        me = ob.data
        # Bazı içe aktarıcılar vertex rengi/normal ekleyebilir; temizle
        for attr in [a.name for a in me.color_attributes]:
            me.color_attributes.remove(me.color_attributes[attr])

        n = len(me.vertices)
        co = np.empty(n * 3, dtype=np.float32)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        # wall_depth: köşenin, kendi xy'sindeki üst yüzeyin ne kadar altında olduğu
        is_bottom = np.abs(co[:, 2] - base_z) < 1e-5
        top_lookup = {(round(float(x), 5), round(float(y), 5)): float(z) for x, y, z in co[~is_bottom]}
        depth = np.zeros(n, dtype=np.float32)
        for i in np.nonzero(is_bottom)[0]:
            key = (round(float(co[i, 0]), 5), round(float(co[i, 1]), 5))
            depth[i] = top_lookup.get(key, base_z) - base_z
        attr = me.attributes.new("wall_depth", "FLOAT", "POINT")
        attr.data.foreach_set("value", depth)

        # Üst yüz yumuşak, duvar ve taban düz gölgelensin
        npoly = len(me.polygons)
        normals = np.empty(npoly * 3, dtype=np.float32)
        me.polygons.foreach_get("normal", normals)
        smooth = normals.reshape(-1, 3)[:, 2] > 0.05
        me.polygons.foreach_set("use_smooth", smooth)
        me.update()
        objs[slug] = ob
    return objs


# ---------------------------------------------------------------------------
# 2) Arazi materyali
# ---------------------------------------------------------------------------
def terrain_material(zmax: float):
    mat = new_material("Terrain")
    nb = NodeBuilder(mat.node_tree)
    geo = nb.node("ShaderNodeNewGeometry")
    pos = nb.node("ShaderNodeSeparateXYZ")
    nb.link(geo.outputs["Position"], pos.inputs[0])
    true_n = nb.node("ShaderNodeSeparateXYZ")
    nb.link(geo.outputs["True Normal"], true_n.inputs[0])
    smooth_n = nb.node("ShaderNodeSeparateXYZ")
    nb.link(geo.outputs["Normal"], smooth_n.inputs[0])

    # Üst / yan ayrımı: yüz normalinin Z'si (duvarlar tam dikey → 0)
    is_top = nb.math("GREATER_THAN", true_n.outputs["Z"], 0.05)

    # --- Üst yüz ---
    h = nb.map_range(pos.outputs["Z"], 0.0, zmax)                 # normalize yükseklik
    slope = nb.math("SUBTRACT", 1.0, smooth_n.outputs["Z"], clamp=True)

    peak_start = 1.0 - PEAK_FRACTION
    height_col = nb.ramp(h, [
        (0.0, COLOR_PLAIN),
        (0.10, COLOR_PLAIN),
        (0.24, COLOR_HILL_LOW),
        (0.42, COLOR_HILL),
        (0.62, COLOR_HILL_HIGH),
        (0.80, COLOR_ROCK),
        (peak_start - 0.005, COLOR_ROCK),
        (peak_start + 0.005, COLOR_PEAK),
        (1.0, COLOR_PEAK),
    ])
    # Yüksek ve dik → gri kaya
    rock_fac = nb.math(
        "MULTIPLY",
        nb.map_range(slope, 0.42, 0.62),
        nb.map_range(h, 0.18, 0.40),
        clamp=True,
    )
    top_col = nb.mix_color(rock_fac, height_col, COLOR_ROCK)

    # Ovalarda Voronoi tarla deseni
    vor = nb.node("ShaderNodeTexVoronoi", feature="F1", distance="EUCLIDEAN")
    vor.inputs["Scale"].default_value = FIELD_CELL_SCALE
    nb.link(geo.outputs["Position"], vor.inputs["Vector"])
    field_col = nb.ramp(vor.outputs["Color"], [
        (0.0, FIELD_COLORS[0]), (0.34, FIELD_COLORS[1]), (0.67, FIELD_COLORS[2]),
    ], interp="CONSTANT")
    flat = nb.map_range(slope, 0.04, 0.12, 1.0, 0.0)
    low = nb.map_range(h, 0.06, 0.16, 1.0, 0.0)
    field_fac = nb.math("MULTIPLY", nb.math("MULTIPLY", flat, low), FIELD_OPACITY)
    top_col = nb.mix_color(field_fac, top_col, field_col)

    # Küçük ölçekli renk varyasyonu
    noise = nb.node("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = COLOR_NOISE_SCALE
    noise.inputs["Detail"].default_value = 4.0
    nb.link(geo.outputs["Position"], noise.inputs["Vector"])
    var = nb.map_range(noise.outputs["Factor"], 0.3, 0.7, 1.0 - COLOR_NOISE_AMOUNT, 1.0 + COLOR_NOISE_AMOUNT)
    var_rgb = nb.node("ShaderNodeCombineColor")
    for ch in ("Red", "Green", "Blue"):
        nb.link(var, var_rgb.inputs[ch])
    top_col = nb.mix_color(1.0, top_col, var_rgb.outputs["Color"], blend="MULTIPLY")

    # --- Yan duvar: World Z'ye göre katmanlı toprak ---
    wave = nb.node("ShaderNodeTexWave", wave_type="BANDS", bands_direction="Z", wave_profile="SIN")
    wave.inputs["Scale"].default_value = WALL_BAND_SCALE
    wave.inputs["Distortion"].default_value = WALL_BAND_DISTORTION
    wave.inputs["Detail"].default_value = 3.0
    wave.inputs["Detail Scale"].default_value = 1.5
    nb.link(geo.outputs["Position"], wave.inputs["Vector"])
    wall_col = nb.ramp(wave.outputs["Factor"], [
        (0.0, WALL_COLORS[0]), (0.25, WALL_COLORS[1]), (0.5, WALL_COLORS[2]), (0.75, WALL_COLORS[3]),
    ], interp="CONSTANT")
    depth_attr = nb.node("ShaderNodeAttribute", attribute_type="GEOMETRY", attribute_name="wall_depth")
    grass_fac = nb.map_range(depth_attr.outputs["Factor"], GRASS_STRIP_KM * 0.8, GRASS_STRIP_KM, 1.0, 0.0)
    wall_col = nb.mix_color(grass_fac, wall_col, GRASS_COLOR)

    base_col = nb.mix_color(is_top, wall_col, top_col)

    # Hafif bump
    bump_noise = nb.node("ShaderNodeTexNoise")
    bump_noise.inputs["Scale"].default_value = 9.0
    bump_noise.inputs["Detail"].default_value = 6.0
    nb.link(geo.outputs["Position"], bump_noise.inputs["Vector"])
    bump = nb.node("ShaderNodeBump")
    bump.inputs["Strength"].default_value = BUMP_STRENGTH
    bump.inputs["Distance"].default_value = 0.05
    nb.link(bump_noise.outputs["Factor"], bump.inputs["Height"])

    bsdf = nb.node("ShaderNodeBsdfPrincipled")
    nb.link(base_col, bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = TOP_ROUGHNESS
    nb.link(bump.outputs["Normal"], bsdf.inputs["Normal"])
    out = nb.node("ShaderNodeOutputMaterial")
    nb.link(bsdf.outputs["BSDF"], out.inputs["Surface"])
    mat.diffuse_color = hex_to_linear(COLOR_PLAIN)
    return mat


# ---------------------------------------------------------------------------
# 3) Su
# ---------------------------------------------------------------------------
def point_in_rings(px: np.ndarray, py: np.ndarray, rings: dict[str, np.ndarray]) -> np.ndarray:
    """Her nokta için içinde bulunduğu ilçenin indeksini (-1 = hiçbiri) döndürür."""
    slugs = list(rings)
    owner = np.full(len(px), -1, dtype=np.int64)
    for k, s in enumerate(slugs):
        r = rings[s]
        x1, y1 = r[:, 0], r[:, 1]
        x2, y2 = np.roll(x1, -1), np.roll(y1, -1)
        inside = np.zeros(len(px), dtype=bool)
        for a, b, c, d in zip(x1, y1, x2, y2):
            cond = (b > py) != (d > py)
            with np.errstate(divide="ignore", invalid="ignore"):
                xin = (c - a) * (py - b) / (d - b) + a
            inside ^= cond & (px < xin)
        owner[(owner < 0) & inside] = k
    return owner


def resample_polyline(pts: np.ndarray, step: float) -> np.ndarray:
    seg = np.sqrt((np.diff(pts[:, :2], axis=0) ** 2).sum(1))
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    n = max(2, int(math.ceil(cum[-1] / step)) + 1)
    t = np.linspace(0, cum[-1], n)
    return np.column_stack([np.interp(t, cum, pts[:, 0]), np.interp(t, cum, pts[:, 1])])


def build_water(water: dict, district_objs: dict, rings: dict, coll, mat) -> int:
    # Tüm ilçelerin üst yüzleri için ışın izleme ağacı (su arazinin hemen üstüne otursun)
    verts_all, polys_all = [], []
    for ob in district_objs.values():
        me = ob.data
        off = len(verts_all)
        verts_all.extend(v.co.copy() for v in me.vertices)
        polys_all.extend([[off + i for i in p.vertices] for p in me.polygons if p.normal.z > 0.05])
    bvh = BVHTree.FromPolygons(verts_all, polys_all)

    def drape(x: float, y: float) -> float | None:
        hit = bvh.ray_cast(Vector((x, y, 200.0)), Vector((0, 0, -1)))
        return None if hit[0] is None else hit[0].z + WATER_OFFSET

    slugs = list(rings)
    created = 0
    pieces: dict[str, tuple[list, list]] = {s: ([], []) for s in slugs}
    half = RIVER_WIDTH_KM / 2.0
    for river in water["rivers"]:
        pts = resample_polyline(np.asarray(river["points"], dtype=np.float64), RIVER_STEP_KM)
        if len(pts) < 2:
            continue
        d = np.gradient(pts, axis=0)
        d /= np.linalg.norm(d, axis=1, keepdims=True) + 1e-12
        nrm = np.column_stack([-d[:, 1], d[:, 0]])
        left = pts + nrm * half
        right = pts - nrm * half
        mid = (pts[:-1] + pts[1:]) / 2.0
        owner = point_in_rings(mid[:, 0], mid[:, 1], rings)
        zl = [drape(x, y) for x, y in left]
        zr = [drape(x, y) for x, y in right]
        for i in range(len(pts) - 1):
            k = owner[i]
            if k < 0:
                continue
            zs = (zl[i], zr[i], zr[i + 1], zl[i + 1])
            if any(z is None for z in zs):
                continue
            V, F = pieces[slugs[k]]
            base = len(V)
            V.extend([(*left[i], zs[0]), (*right[i], zs[1]), (*right[i + 1], zs[2]), (*left[i + 1], zs[3])])
            F.append((base, base + 1, base + 2, base + 3))
    for s, (V, F) in pieces.items():
        if not F:
            continue
        ob = mesh_object(f"water_river_{s}", V, F, coll, mat)
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
        for f in bm.faces:
            if f.normal.z < 0:
                f.normal_flip()
        bm.to_mesh(ob.data)
        bm.free()
        ob.parent = district_objs[s]
        ob.matrix_parent_inverse = Matrix.Identity(4)
        created += 1

    for i, lake in enumerate(water["lakes"]):
        s = lake["slug"]
        z = lake["z"] + WATER_OFFSET
        V = [(x, y, z) for x, y in lake["vertices"]]
        F = [tuple(t) for t in lake["triangles"]]
        tag = "".join(ch for ch in lake["name"].lower() if ch.isascii() and ch.isalnum())[:12]
        ob = mesh_object(f"water_lake_{tag}_{s}_{i:02d}", V, F, coll, mat)
        for p in ob.data.polygons:
            if p.normal.z < 0:
                p.flip()
        ob.parent = district_objs[s]
        ob.matrix_parent_inverse = Matrix.Identity(4)
        created += 1
    return created


# ---------------------------------------------------------------------------
# 4) Ağaçlar
# ---------------------------------------------------------------------------
def make_tree_assets(coll) -> None:
    leaf_mats = [simple_material(f"TreeLeaf{i}", c, 0.85) for i, c in enumerate(TREE_LEAF_COLORS)]
    trunk = simple_material("TreeTrunk", TREE_TRUNK_COLOR, 0.9)

    def tree(name: str, crowns: list[tuple], leaf_mat, round_crown: bool = False):
        bm = bmesh.new()
        # gövde: silindir (taban z=-0.05; eğimde havada kalmasın)
        res = bmesh.ops.create_cone(bm, cap_ends=True, segments=6, radius1=0.07, radius2=0.06, depth=0.4)
        bmesh.ops.translate(bm, verts=res["verts"], vec=(0, 0, 0.15))
        trunk_faces = set(bm.faces)
        for (r, depth, z) in crowns:
            if round_crown:
                res = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=r)
                bmesh.ops.scale(bm, verts=res["verts"], vec=(1, 1, depth / (2 * r)))
            else:
                res = bmesh.ops.create_cone(bm, cap_ends=True, segments=7, radius1=r, radius2=0.0, depth=depth)
            bmesh.ops.translate(bm, verts=res["verts"], vec=(0, 0, z))
        me = bpy.data.meshes.new(name)
        bm.to_mesh(me)
        bm.free()
        me.materials.append(trunk)
        me.materials.append(leaf_mat)
        for i, p in enumerate(me.polygons):
            p.material_index = 0 if i < len(trunk_faces) else 1
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)

    tree("tree_conifer", [(0.32, 0.9, 0.75)], leaf_mats[0])
    tree("tree_tiered", [(0.36, 0.55, 0.55), (0.26, 0.5, 0.9)], leaf_mats[1])
    tree("tree_round", [(0.34, 0.6, 0.72)], leaf_mats[2], round_crown=True)


def tree_node_group(asset_coll, zmax: float):
    ng = bpy.data.node_groups.new("TreeScatter", "GeometryNodeTree")
    ng.interface.new_socket(name="Geometry", in_out="INPUT", socket_type="NodeSocketGeometry")
    seed_sock = ng.interface.new_socket(name="Seed", in_out="INPUT", socket_type="NodeSocketInt")
    ng.interface.new_socket(name="Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    nb = NodeBuilder(ng)
    gin = nb.node("NodeGroupInput")
    gout = nb.node("NodeGroupOutput")

    pos = nb.node("GeometryNodeInputPosition")
    nrm = nb.node("GeometryNodeInputNormal")
    sp = nb.node("ShaderNodeSeparateXYZ")
    nb.link(pos.outputs["Position"], sp.inputs[0])
    sn = nb.node("ShaderNodeSeparateXYZ")
    nb.link(nrm.outputs["Normal"], sn.inputs[0])

    h = nb.map_range(sp.outputs["Z"], 0.0, zmax)
    slope = nb.math("SUBTRACT", 1.0, sn.outputs["Z"], clamp=True)
    # Orta rakım ve orta eğimde yoğun; ova ve kayalıkta seyrek
    h_mask = nb.math("MULTIPLY", nb.map_range(h, 0.08, 0.25), nb.map_range(h, 0.55, 0.78, 1.0, 0.0))
    s_mask = nb.math("MULTIPLY", nb.map_range(slope, 0.03, 0.12), nb.map_range(slope, 0.45, 0.65, 1.0, 0.0))
    suit = nb.math("MULTIPLY", h_mask, s_mask)
    density = nb.map_range(suit, 0.0, 1.0, TREE_DENSITY_MIN, TREE_DENSITY_MAX)
    rocky = nb.map_range(slope, 0.55, 0.7, 1.0, 0.0)
    density = nb.math("MULTIPLY", density, rocky)

    is_top = nb.math("GREATER_THAN", sn.outputs["Z"], 0.3)

    dist = nb.node("GeometryNodeDistributePointsOnFaces", distribute_method="RANDOM")
    nb.link(gin.outputs["Geometry"], dist.inputs["Mesh"])
    nb.link(is_top, dist.inputs["Selection"])
    nb.link(density, dist.inputs["Density"])
    nb.link(gin.outputs["Seed"], dist.inputs["Seed"])

    cinfo = nb.node("GeometryNodeCollectionInfo")
    cinfo.inputs["Collection"].default_value = asset_coll
    cinfo.inputs["Separate Children"].default_value = True
    cinfo.inputs["Reset Children"].default_value = True

    r_idx = nb.node("FunctionNodeRandomValue", data_type="INT")
    r_idx.inputs["Min"].default_value = 0
    r_idx.inputs["Max"].default_value = len(asset_coll.objects) - 1
    nb.link(gin.outputs["Seed"], r_idx.inputs["Seed"])
    r_rot = nb.node("FunctionNodeRandomValue", data_type="FLOAT_VECTOR")
    r_rot.inputs["Min"].default_value = (0.0, 0.0, 0.0)
    r_rot.inputs["Max"].default_value = (0.0, 0.0, 2 * math.pi)
    nb.link(gin.outputs["Seed"], r_rot.inputs["Seed"])
    r_scale = nb.node("FunctionNodeRandomValue", data_type="FLOAT")
    r_scale.inputs["Min"].default_value = TREE_SCALE[0]
    r_scale.inputs["Max"].default_value = TREE_SCALE[1]
    nb.link(gin.outputs["Seed"], r_scale.inputs["Seed"])
    euler_to_rot = nb.node("FunctionNodeEulerToRotation")
    nb.link(r_rot.outputs["Value"], euler_to_rot.inputs[0])

    inst = nb.node("GeometryNodeInstanceOnPoints")
    nb.link(dist.outputs["Points"], inst.inputs["Points"])
    nb.link(cinfo.outputs["Instances"], inst.inputs["Instance"])
    inst.inputs["Pick Instance"].default_value = True
    nb.link(r_idx.outputs["Value"], inst.inputs["Instance Index"])
    nb.link(euler_to_rot.outputs[0], inst.inputs["Rotation"])
    nb.link(r_scale.outputs["Value"], inst.inputs["Scale"])

    join = nb.node("GeometryNodeJoinGeometry")
    nb.link(inst.outputs["Instances"], join.inputs["Geometry"])
    nb.link(gin.outputs["Geometry"], join.inputs["Geometry"])
    nb.link(join.outputs["Geometry"], gout.inputs["Geometry"])
    return ng, seed_sock.identifier


# ---------------------------------------------------------------------------
# 5-8) Zemin, kamera, ışık, render
# ---------------------------------------------------------------------------
def set_modifier_input(mod, identifier: str, value) -> None:
    """Geometry Nodes modifier girdisi (Blender 5: properties.inputs, 4.x: id property)."""
    props = getattr(mod, "properties", None)
    if props is not None and hasattr(props, "inputs"):
        props.inputs[identifier]["value"] = value
    else:
        mod[identifier] = value


def camera_fit(cam_ob, points: np.ndarray, aspect: float) -> float:
    rot = Euler([math.radians(a) for a in CAMERA_ROTATION_DEG], "XYZ").to_matrix()
    right = np.asarray(rot @ Vector((1, 0, 0)))
    up = np.asarray(rot @ Vector((0, 1, 0)))
    view = np.asarray(rot @ Vector((0, 0, -1)))
    u = points @ right
    v = points @ up
    uc, vc = (u.min() + u.max()) / 2, (v.min() + v.max()) / 2
    w, h = u.max() - u.min(), v.max() - v.min()
    scale = max(w, h * aspect) / (1.0 - 2.0 * CAMERA_MARGIN)
    center = uc * right + vc * up
    cam_ob.location = Vector(center - view * 600.0)
    cam_ob.rotation_euler = Euler([math.radians(a) for a in CAMERA_ROTATION_DEG], "XYZ")
    cam_ob.data.ortho_scale = scale
    return scale


def main() -> None:
    args = parse_args()
    out_path = Path(args.out)
    if not out_path.is_absolute():
        out_path = (Path.cwd() / out_path).resolve()

    proj = json.loads((DATA_DIR / "projection.json").read_text(encoding="utf-8"))
    meta = json.loads((DATA_DIR / "districts_meta.json").read_text(encoding="utf-8"))
    rings_raw = json.loads((DATA_DIR / "district_rings.json").read_text(encoding="utf-8"))
    water = json.loads((DATA_DIR / "water.json").read_text(encoding="utf-8"))
    base_z = float(proj["base_z"])
    zmax = float(proj["z_top_max"])
    rings = {s: np.asarray(r, dtype=np.float64)[:, :2] for s, r in rings_raw.items()}

    log("[1/9] Temiz sahne")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.name = "ManisaMap"
    scene.unit_settings.system = "NONE"
    root = scene.collection
    coll_d = bpy.data.collections.new("Districts")
    coll_w = bpy.data.collections.new("Water")
    coll_t = bpy.data.collections.new("TreeAssets")
    coll_e = bpy.data.collections.new("Environment")
    for c in (coll_d, coll_w, coll_t, coll_e):
        root.children.link(c)

    log("[2/9] İlçeler içe aktarılıyor")
    objs = import_districts(meta, base_z, coll_d)
    log(f"  {len(objs)} ilçe objesi")

    log("[3/9] Arazi materyali")
    terrain = terrain_material(zmax)
    for ob in objs.values():
        ob.data.materials.clear()
        ob.data.materials.append(terrain)

    log("[4/9] Su (Gediz + göller)")
    water_mat = simple_material("Water", WATER_COLOR, WATER_ROUGHNESS, WATER_EMISSION)
    n_water = build_water(water, objs, rings, coll_w, water_mat)
    log(f"  {n_water} su parçası, ilçelere parent edildi")

    log("[5/9] Ağaçlar (Geometry Nodes)")
    make_tree_assets(coll_t)
    scene.view_layers[0].layer_collection.children["TreeAssets"].exclude = True
    ng, seed_id = tree_node_group(coll_t, zmax)
    for i, ob in enumerate(sorted(objs.values(), key=lambda o: o.name)):
        mod = ob.modifiers.new("Trees", "NODES")
        mod.node_group = ng
        set_modifier_input(mod, seed_id, 1000 + i * 17)

    log("[6/9] Zemin (shadow catcher)")
    allv = np.vstack([np.array([v.co[:] for v in ob.data.vertices]) for ob in objs.values()])
    cx, cy = (allv[:, 0].min() + allv[:, 0].max()) / 2, (allv[:, 1].min() + allv[:, 1].max()) / 2
    size = max(np.ptp(allv[:, 0]), np.ptp(allv[:, 1])) * GROUND_SIZE_FACTOR
    hs = size / 2
    ground = mesh_object("Ground", [(cx - hs, cy - hs, base_z - 0.01), (cx + hs, cy - hs, base_z - 0.01),
                                    (cx + hs, cy + hs, base_z - 0.01), (cx - hs, cy + hs, base_z - 0.01)],
                         [(0, 1, 2, 3)], coll_e, simple_material("GroundMat", "#ffffff", 1.0))
    ground.is_shadow_catcher = True

    log("[7/9] Kamera")
    cam_data = bpy.data.cameras.new("Camera")
    cam_data.type = "ORTHO"
    cam_data.clip_start = 1.0
    cam_data.clip_end = 2000.0
    cam = bpy.data.objects.new("Camera", cam_data)
    coll_e.objects.link(cam)
    scene.camera = cam
    # Ağaç tepeleri için küçük pay
    fit_pts = np.vstack([allv, allv[allv[:, 2] > base_z + 1e-4] + np.array([0, 0, TREE_SCALE[1] * 1.3])])
    scale = camera_fit(cam, fit_pts, RESOLUTION[0] / RESOLUTION[1])
    log(f"  ortho scale {scale:.2f} km")

    log("[8/9] Işık ve dünya")
    sun_data = bpy.data.lights.new("Sun", "SUN")
    sun_data.energy = SUN_STRENGTH
    sun_data.angle = math.radians(SUN_ANGLE_DEG)
    sun_data.color = hex_to_linear(SUN_COLOR)[:3]
    sun = bpy.data.objects.new("Sun", sun_data)
    coll_e.objects.link(sun)
    az, el = math.radians(SUN_AZIMUTH_DEG), math.radians(SUN_ELEVATION_DEG)
    to_sun = Vector((math.cos(el) * math.sin(az), math.cos(el) * math.cos(az), math.sin(el)))
    sun.rotation_euler = to_sun.to_track_quat("Z", "Y").to_euler()
    sun.location = Vector((cx, cy, 0)) + to_sun * 100

    world = bpy.data.worlds.new("World")
    scene.world = world
    if world.node_tree is None:
        world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.bl_idname == "ShaderNodeBackground")
    bg.inputs["Color"].default_value = hex_to_linear(WORLD_COLOR)
    bg.inputs["Strength"].default_value = WORLD_STRENGTH

    log("[9/9] Render ayarları")
    scene.render.engine = "CYCLES"
    cy_ = scene.cycles
    cy_.samples = SAMPLES
    cy_.use_adaptive_sampling = False   # holdout katmanlarının kenar alpha'ları birebir tamamlansın
    cy_.seed = RENDER_SEED
    cy_.use_animated_seed = False
    # Blackman-Harris filtresi bazı sample'ları alpha'ya yazmıyor (iç bölgede alpha 15/16 delikler);
    # BOX filtreyle holdout katmanlarının alpha toplamı her pikselde tam 1 oluyor.
    cy_.pixel_filter_type = "BOX"
    cy_.use_denoising = True
    cy_.denoiser = "OPENIMAGEDENOISE"
    cy_.device = "GPU"                  # render_layers.py GPU yoksa CPU'ya düşer
    scene.render.film_transparent = True
    scene.render.resolution_x, scene.render.resolution_y = RESOLUTION
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = "AgX"
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"

    scene["base_z"] = base_z
    scene["z_top_max"] = zmax
    out_path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(out_path), compress=True)
    log(f"Kaydedildi: {out_path}")


if __name__ == "__main__":
    main()
