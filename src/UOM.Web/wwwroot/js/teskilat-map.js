import * as THREE from "three";

// Parent Teşkilat alanı welcome only. Fixed isometric camera, no orbit.
// The group yaws +90° so Yunusemre and Şehzadeler sit bottom-left and
// Demirci and Selendi sit top-right. Districts are one terrain mass: buildings,
// trees and peaks sit on the land. Hover lifts a district by 0.4. Click calls TeskilatMerkez.

const GOLD = 0xc4a574;
const TURQUOISE = 0x5f948f;
const BLOCK = 0.36;
const LIFT = 0.4;
const SHAKE = 0.015;
const SHAKE_TIME = 0.25;
const SPILL_TIME = 0.4;
const GRAVITY = 7.4;
const SCALE = 28;
const LAT0 = 38.62;
const LON0 = 28.15;
const COS = Math.cos((LAT0 * Math.PI) / 180);
const KM = 111.32;
const ELEVATION = (42 * Math.PI) / 180;
const AZIMUTH = (45 * Math.PI) / 180;
const YAW = Math.PI / 2;
const MAP_SCALE = 1.5;
const VIEW_FILL = 0.85;
const CAMERA_CLOSER = 1.08;
const BORDER = 0xf5d08a;
const BORDER_WIDTH = 0.011;
const LOOK_LEFT = -0.9;
const LOOK_RIGHT = 0.92;
const LOOK_TOP = 0.58;
const LOOK_BOTTOM = -0.92;
const PARTICLE_SLOTS = 64;
const CRUMBS = [0x6b4e32, 0x8a6244, 0x5c5348, 0x4a433c, 0x7a756e, 0xc4a574];

const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

function project(lon, lat) {
    const x = ((lon - LON0) * KM * COS) / SCALE;
    const y = ((lat - LAT0) * KM) / SCALE;
    return [x, y];
}

function hash2(ix, iy) {
    let n = Math.imul(ix, 374761393) + Math.imul(iy, 668265263);
    n = Math.imul(n ^ (n >> 13), 1274126177);
    return ((n ^ (n >> 16)) >>> 0) / 4294967295;
}

function fade(t) {
    return t * t * (3 - 2 * t);
}

function noise(x, y) {
    const x0 = Math.floor(x);
    const y0 = Math.floor(y);
    const fx = fade(x - x0);
    const fy = fade(y - y0);
    const a = hash2(x0, y0);
    const b = hash2(x0 + 1, y0);
    const c = hash2(x0, y0 + 1);
    const d = hash2(x0 + 1, y0 + 1);
    return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
}

function relief(x, y) {
    const broad = noise(x * 0.62, y * 0.62);
    const detail = noise(x * 1.8 + 9.2, y * 1.8 - 3.4);
    const ridge = noise(x * 4.4 + 2, y * 4.1);
    return broad * 0.58 + detail * 0.28 + ridge * 0.14;
}

function mixChannel(a, b, t) {
    return a + (b - a) * t;
}

function terrainRgb(h) {
    const water = [46, 210, 198];
    const meadow = [112, 156, 72];
    const olive = [86, 122, 58];
    const field = [168, 148, 86];
    const rock = [138, 136, 128];
    const peak = [214, 216, 210];
    let r;
    let g;
    let b;
    if (h < 0.16) {
        const t = h / 0.16;
        r = mixChannel(water[0], meadow[0], t);
        g = mixChannel(water[1], meadow[1], t);
        b = mixChannel(water[2], meadow[2], t);
    } else if (h < 0.62) {
        const t = (h - 0.16) / 0.46;
        r = mixChannel(meadow[0], olive[0], t);
        g = mixChannel(meadow[1], olive[1], t);
        b = mixChannel(meadow[2], olive[2], t);
        if (t > 0.45 && t < 0.62) {
            r = mixChannel(r, field[0], 0.45);
            g = mixChannel(g, field[1], 0.45);
            b = mixChannel(b, field[2], 0.45);
        }
    } else if (h < 0.84) {
        const t = (h - 0.62) / 0.22;
        r = mixChannel(olive[0], rock[0], t);
        g = mixChannel(olive[1], rock[1], t);
        b = mixChannel(olive[2], rock[2], t);
    } else {
        const t = Math.min(1, (h - 0.84) / 0.16);
        r = mixChannel(rock[0], peak[0], t);
        g = mixChannel(rock[1], peak[1], t);
        b = mixChannel(rock[2], peak[2], t);
    }
    return [r, g, b];
}

function readDialogs() {
    const el = document.getElementById("teskilat-dialog-data");
    const bySlug = {};
    if (!el) return bySlug;
    let list = [];
    try {
        list = JSON.parse(el.textContent || "[]");
    } catch (error) {
        list = [];
    }
    if (!Array.isArray(list)) return bySlug;
    list.forEach(function (district) {
        if (district && district.slug) bySlug[district.slug] = district;
    });
    return bySlug;
}

function gorevDurum(dialog) {
    const live = dialog && dialog.live;
    if (!live || !live.length) return "";
    return live
        .map(function (task) {
            return task && task.state ? String(task.state) : "";
        })
        .filter(Boolean)
        .join(" · ");
}

function hasLive(dialog) {
    return !!(dialog && dialog.live && dialog.live.length);
}

function ringOf(geometry) {
    if (!geometry || geometry.type === "Polygon") {
        return geometry && geometry.coordinates ? geometry.coordinates[0] : null;
    }
    if (geometry.type === "MultiPolygon" && geometry.coordinates && geometry.coordinates[0]) {
        return geometry.coordinates[0][0];
    }
    return null;
}

function holesOf(geometry) {
    if (!geometry || geometry.type !== "Polygon" || !geometry.coordinates) return [];
    return geometry.coordinates.slice(1);
}

function toSceneRing(ring, origin) {
    const out = [];
    for (let i = 0; i < ring.length; i++) {
        const projected = project(ring[i][0], ring[i][1]);
        const point = [projected[0] - origin[0], projected[1] - origin[1]];
        if (!out.length || point[0] !== out[out.length - 1][0] || point[1] !== out[out.length - 1][1]) {
            out.push(point);
        }
    }
    if (out.length > 1 && out[0][0] === out[out.length - 1][0] && out[0][1] === out[out.length - 1][1]) {
        out.pop();
    }
    return out;
}

function areaCentroid(ring) {
    let twice = 0;
    let cx = 0;
    let cy = 0;
    for (let i = 0; i < ring.length; i++) {
        const j = (i + 1) % ring.length;
        const cross = ring[i][0] * ring[j][1] - ring[j][0] * ring[i][1];
        twice += cross;
        cx += (ring[i][0] + ring[j][0]) * cross;
        cy += (ring[i][1] + ring[j][1]) * cross;
    }
    if (Math.abs(twice) < 1e-8) return ring[0].slice();
    return [cx / (3 * twice), cy / (3 * twice)];
}

function boundsOf(ring) {
    let minX = Infinity;
    let maxX = -Infinity;
    let minY = Infinity;
    let maxY = -Infinity;
    ring.forEach(function (point) {
        if (point[0] < minX) minX = point[0];
        if (point[0] > maxX) maxX = point[0];
        if (point[1] < minY) minY = point[1];
        if (point[1] > maxY) maxY = point[1];
    });
    return { minX: minX, maxX: maxX, minY: minY, maxY: maxY };
}

function insideRing(x, y, ring) {
    let hit = false;
    for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
        const yi = ring[i][1];
        const yj = ring[j][1];
        if ((yi > y) === (yj > y)) continue;
        const xi = ring[i][0];
        const xj = ring[j][0];
        const xCross = ((xj - xi) * (y - yi)) / (yj - yi + 0.0) + xi;
        if (x < xCross) hit = !hit;
    }
    return hit;
}

function riverHits(lines, ring) {
    const box = boundsOf(ring);
    const pad = 0.08;
    for (let n = 0; n < lines.length; n++) {
        const line = lines[n];
        for (let i = 0; i < line.length; i++) {
            const x = line[i][0];
            const y = line[i][1];
            const near =
                x >= box.minX - pad &&
                x <= box.maxX + pad &&
                y >= box.minY - pad &&
                y <= box.maxY + pad;
            if (!near) continue;
            if (insideRing(x, y, ring)) return true;
            if (i === 0) continue;
            if (insideRing((line[i - 1][0] + x) / 2, (line[i - 1][1] + y) / 2, ring)) return true;
        }
    }
    return false;
}

function makeShape(ring, holes) {
    const shape = new THREE.Shape();
    shape.moveTo(ring[0][0], ring[0][1]);
    for (let i = 1; i < ring.length; i++) shape.lineTo(ring[i][0], ring[i][1]);
    holes.forEach(function (holeRing) {
        if (holeRing.length < 3) return;
        const hole = new THREE.Path();
        hole.moveTo(holeRing[0][0], holeRing[0][1]);
        for (let i = 1; i < holeRing.length; i++) hole.lineTo(holeRing[i][0], holeRing[i][1]);
        shape.holes.push(hole);
    });
    return shape;
}

function splitLidGroups(geometry) {
    const groups = geometry.groups.slice();
    if (groups.length < 2) return null;
    const lid = groups[0];
    const side = groups[1];
    const half = lid.count / 2;
    const pos = geometry.attributes.position;
    const zFirst = pos.getZ(lid.start);
    const zSecond = pos.getZ(lid.start + half);
    const bottomStart = zFirst <= zSecond ? lid.start : lid.start + half;
    const topStart = zFirst <= zSecond ? lid.start + half : lid.start;
    geometry.clearGroups();
    geometry.addGroup(bottomStart, half, 0);
    geometry.addGroup(topStart, half, 1);
    geometry.addGroup(side.start, side.count, 0);
    return topStart;
}

function writeUvs(geometry, box) {
    const pos = geometry.attributes.position;
    const uv = geometry.attributes.uv;
    const top = new Set();
    geometry.groups.forEach(function (group) {
        if (group.materialIndex !== 1) return;
        for (let i = group.start; i < group.start + group.count; i++) top.add(i);
    });
    const spanX = Math.max(1e-6, box.maxX - box.minX);
    const spanY = Math.max(1e-6, box.maxY - box.minY);
    for (let i = 0; i < pos.count; i++) {
        const x = pos.getX(i);
        const y = pos.getY(i);
        const z = pos.getZ(i);
        if (top.has(i)) uv.setXY(i, (x - box.minX) / spanX, (y - box.minY) / spanY);
        else uv.setXY(i, (x + y) * 0.85, z / BLOCK);
    }
    uv.needsUpdate = true;
}

function makeSoilTexture() {
    const canvas = document.createElement("canvas");
    canvas.width = 128;
    canvas.height = 128;
    const ctx = canvas.getContext("2d");
    const bands = [
        [0, 16, "#e7d3b4"],
        [16, 34, "#f3e6cf"],
        [34, 46, "#d9c4a2"],
        [46, 68, "#f7efe2"],
        [68, 82, "#e4cba6"],
        [82, 104, "#fff6ea"],
        [104, 128, "#d8b88a"],
    ];
    bands.forEach(function (band) {
        ctx.fillStyle = band[2];
        ctx.fillRect(0, band[0], 128, band[1] - band[0]);
    });
    for (let i = 0; i < 220; i++) {
        const x = (i * 47) % 128;
        const y = (i * 29) % 128;
        ctx.fillStyle = i % 4 === 0 ? "rgba(255,248,236,0.7)" : "rgba(176,132,86,0.28)";
        ctx.fillRect(x, y, i % 5 === 0 ? 3 : 2, 2);
    }
    const texture = new THREE.CanvasTexture(canvas);
    texture.colorSpace = THREE.SRGBColorSpace;
    texture.wrapS = THREE.RepeatWrapping;
    texture.wrapT = THREE.ClampToEdgeWrapping;
    texture.anisotropy = 4;
    return texture;
}

function makeTerrainTexture(ring, box, riverLines) {
    const size = 512;
    const canvas = document.createElement("canvas");
    canvas.width = size;
    canvas.height = size;
    const bumpCanvas = document.createElement("canvas");
    bumpCanvas.width = size;
    bumpCanvas.height = size;
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    const bumpCtx = bumpCanvas.getContext("2d");
    const image = ctx.createImageData(size, size);
    const bumpImage = bumpCtx.createImageData(size, size);
    const spanX = Math.max(1e-6, box.maxX - box.minX);
    const spanY = Math.max(1e-6, box.maxY - box.minY);
    for (let py = 0; py < size; py++) {
        const y = box.maxY - ((py + 0.5) / size) * spanY;
        for (let px = 0; px < size; px++) {
            const x = box.minX + ((px + 0.5) / size) * spanX;
            const h = relief(x, y);
            const rgb = terrainRgb(h);
            const grain = (hash2(px, py) - 0.5) * 22;
            const index = (py * size + px) * 4;
            image.data[index] = Math.max(0, Math.min(255, rgb[0] + grain));
            image.data[index + 1] = Math.max(0, Math.min(255, rgb[1] + grain));
            image.data[index + 2] = Math.max(0, Math.min(255, rgb[2] + grain * 0.55));
            image.data[index + 3] = 255;
            const height = Math.max(0, Math.min(255, (h - 0.18) * 360));
            bumpImage.data[index] = height;
            bumpImage.data[index + 1] = height;
            bumpImage.data[index + 2] = height;
            bumpImage.data[index + 3] = 255;
        }
    }
    ctx.putImageData(image, 0, 0);
    bumpCtx.putImageData(bumpImage, 0, 0);
    if (riverLines.length && riverHits(riverLines, ring)) {
        ctx.save();
        ctx.beginPath();
        ctx.moveTo(((ring[0][0] - box.minX) / spanX) * size, ((box.maxY - ring[0][1]) / spanY) * size);
        for (let i = 1; i < ring.length; i++) {
            ctx.lineTo(((ring[i][0] - box.minX) / spanX) * size, ((box.maxY - ring[i][1]) / spanY) * size);
        }
        ctx.closePath();
        ctx.clip();
        ctx.lineCap = "round";
        ctx.lineJoin = "round";
        const pixelWidth = Math.max(2.4, (0.04 / spanX) * size);
        riverLines.forEach(function (line) {
            for (let i = 0; i < line.length; i += 6) {
                if (!insideRing(line[i][0], line[i][1], ring)) continue;
                const px = ((line[i][0] - box.minX) / spanX) * size;
                const py = ((box.maxY - line[i][1]) / spanY) * size;
                ctx.fillStyle = "rgba(46, 210, 200, 0.95)";
                ctx.beginPath();
                ctx.ellipse(px, py, pixelWidth * 3.4, pixelWidth * 2.1, 0, 0, Math.PI * 2);
                ctx.fill();
            }
            ctx.beginPath();
            for (let i = 0; i < line.length; i++) {
                const px = ((line[i][0] - box.minX) / spanX) * size;
                const py = ((box.maxY - line[i][1]) / spanY) * size;
                if (i === 0) ctx.moveTo(px, py);
                else ctx.lineTo(px, py);
            }
            ctx.strokeStyle = "rgba(168, 255, 246, 0.7)";
            ctx.lineWidth = pixelWidth * 3.6;
            ctx.stroke();
            ctx.strokeStyle = "#3ee0d4";
            ctx.lineWidth = pixelWidth * 1.7;
            ctx.stroke();
            ctx.strokeStyle = "#f3fffd";
            ctx.lineWidth = Math.max(1.2, pixelWidth * 0.45);
            ctx.stroke();
        });
        ctx.restore();
    }
    const texture = new THREE.CanvasTexture(canvas);
    texture.colorSpace = THREE.SRGBColorSpace;
    texture.anisotropy = 8;
    const bump = new THREE.CanvasTexture(bumpCanvas);
    bump.colorSpace = THREE.NoColorSpace;
    bump.anisotropy = 4;
    return { map: texture, bump: bump };
}

function linePositions(ring, y) {
    const positions = [];
    for (let i = 0; i < ring.length; i++) {
        const next = ring[(i + 1) % ring.length];
        positions.push(ring[i][0], y, -ring[i][1], next[0], y, -next[1]);
    }
    return positions;
}

function makeBorderRibbon(ring, y, width) {
    const half = width * 0.5;
    const positions = [];
    const indices = [];
    for (let i = 0; i < ring.length; i++) {
        const a = ring[i];
        const b = ring[(i + 1) % ring.length];
        const ax = a[0];
        const az = -a[1];
        const bx = b[0];
        const bz = -b[1];
        const dx = bx - ax;
        const dz = bz - az;
        const len = Math.hypot(dx, dz);
        if (len < 1e-6) continue;
        const nx = (-dz / len) * half;
        const nz = (dx / len) * half;
        const base = positions.length / 3;
        positions.push(
            ax + nx, y, az + nz,
            ax - nx, y, az - nz,
            bx + nx, y, bz + nz,
            bx - nx, y, bz - nz
        );
        indices.push(base, base + 2, base + 1, base + 1, base + 2, base + 3);
    }
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.Float32BufferAttribute(positions, 3));
    geometry.setIndex(indices);
    geometry.computeVertexNormals();
    const material = new THREE.MeshStandardMaterial({
        color: BORDER,
        emissive: BORDER,
        emissiveIntensity: 0.45,
        roughness: 0.4,
        metalness: 0.08,
        side: THREE.DoubleSide,
        polygonOffset: true,
        polygonOffsetFactor: -4,
        polygonOffsetUnits: -4,
    });
    const mesh = new THREE.Mesh(geometry, material);
    mesh.raycast = function () {};
    return mesh;
}

function makeRoad(a, b) {
    const dx = b.x - a.x;
    const dz = b.z - a.z;
    const len = Math.hypot(dx, dz);
    if (len < 0.04) return null;
    const mesh = new THREE.Mesh(
        new THREE.BoxGeometry(0.026, 0.008, len),
        new THREE.MeshStandardMaterial({
            color: 0xf6f1e6,
            emissive: 0xd8c7a4,
            emissiveIntensity: 0.12,
            roughness: 0.62,
            metalness: 0.02,
        })
    );
    mesh.position.set((a.x + b.x) / 2, BLOCK + 0.028, (a.z + b.z) / 2);
    mesh.rotation.y = Math.atan2(dx, dz);
    mesh.raycast = function () {};
    return mesh;
}

function makeLines(ring, y, color, opacity) {
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.Float32BufferAttribute(linePositions(ring, y), 3));
    const material = new THREE.LineBasicMaterial({
        color: color,
        transparent: true,
        opacity: opacity,
        polygonOffset: true,
        polygonOffsetFactor: -2,
        polygonOffsetUnits: -2,
    });
    const lines = new THREE.LineSegments(geometry, material);
    lines.raycast = function () {};
    return lines;
}

function originOf(features) {
    let sx = 0;
    let sy = 0;
    let n = 0;
    features.forEach(function (feature) {
        const ring = ringOf(feature.geometry);
        if (!ring || !ring.length) return;
        const mid = ring[Math.floor(ring.length / 2)];
        const projected = project(mid[0], mid[1]);
        sx += projected[0];
        sy += projected[1];
        n += 1;
    });
    return n ? [sx / n, sy / n] : [0, 0];
}

function riverLines(geo, origin) {
    const geometry = geo.gediz && geo.gediz.geometry;
    if (!geometry) return [];
    const raw = geometry.type === "LineString" ? [geometry.coordinates] : geometry.coordinates || [];
    return raw
        .map(function (line) {
            return line.map(function (coord) {
                const projected = project(coord[0], coord[1]);
                return [projected[0] - origin[0], projected[1] - origin[1]];
            });
        })
        .filter(function (line) {
            return line.length > 1;
        });
}

function stepSpring(district, target, dt) {
    if (reduced) {
        district.y = target;
        district.vy = 0;
        return;
    }
    const acc = (target - district.y) * 86 - district.vy * 14;
    district.vy += acc * dt;
    district.y += district.vy * dt;
    if (Math.abs(target - district.y) < 0.0004 && Math.abs(district.vy) < 0.0004) {
        district.y = target;
        district.vy = 0;
    }
}

function shakeOffset(elapsed, phase) {
    if (elapsed < 0 || elapsed >= SHAKE_TIME) return 0;
    return SHAKE * Math.exp(-elapsed / 0.07) * Math.cos(elapsed * 48 + phase);
}

function landmarkMaterials() {
    if (landmarkMaterials.cache) return landmarkMaterials.cache;
    function mat(color, extra) {
        return new THREE.MeshStandardMaterial(Object.assign({
            color: color,
            roughness: 0.72,
            metalness: 0.12,
        }, extra));
    }
    landmarkMaterials.cache = {
        glass: mat(0xd7ebe9, { transparent: true, opacity: 0.46, metalness: 0.62, roughness: 0.16, emissive: 0x163330, emissiveIntensity: 0.18 }),
        metal: mat(0xb7a48a, { metalness: 0.74, roughness: 0.28 }),
        gold: mat(GOLD, { metalness: 0.48, roughness: 0.38 }),
        marble: mat(0xf4efe6, { roughness: 0.48, metalness: 0.02 }),
        green: mat(0x6a7a52, { roughness: 0.92, metalness: 0 }),
        rock: mat(0x6a6258, { roughness: 0.96, metalness: 0 }),
        stone: mat(0x8a8178, { roughness: 0.9, metalness: 0 }),
        dark: mat(0x3e3832, { roughness: 0.62, metalness: 0.28 }),
        wood: mat(0x8a6244, { roughness: 0.84, metalness: 0 }),
        plaster: mat(0xe7d8c4, { roughness: 0.78, metalness: 0 }),
        concrete: mat(0xc8c2b8, { roughness: 0.88, metalness: 0.04 }),
        neon: mat(TURQUOISE, { emissive: TURQUOISE, emissiveIntensity: 0.7, roughness: 0.32, metalness: 0.18 }),
        crystal: mat(0xf6f1e6, { transparent: true, opacity: 0.72, metalness: 0.35, roughness: 0.12, emissive: GOLD, emissiveIntensity: 0.22 }),
    };
    return landmarkMaterials.cache;
}

function putPart(parent, geometry, material, x, y, z) {
    const mesh = new THREE.Mesh(geometry, material);
    mesh.position.set(x, y, z);
    mesh.raycast = function () {};
    parent.add(mesh);
    return mesh;
}

function settlementUnit(slug, n) {
    let h = 2166136261;
    for (let i = 0; i < slug.length; i++) h = Math.imul(h ^ slug.charCodeAt(i), 16777619);
    h = Math.imul(h ^ (n + 1), 2246822519);
    return ((h >>> 0) % 10000) / 10000;
}

function makeSettlement(slug) {
    const m = landmarkMaterials();
    const group = new THREE.Group();
    const spinners = [];
    const s = 0.052;

    function box(parent, w, h, d, material, x, y, z) {
        return putPart(parent, new THREE.BoxGeometry(w, h, d), material, x, y + h / 2, z);
    }
    function column(parent, radius, h, material, x, z, sides) {
        return putPart(parent, new THREE.CylinderGeometry(radius, radius * 0.92, h, sides || 8), material, x, h / 2, z);
    }
    function treeAt(x, z, scale) {
        const k = s * scale;
        putPart(group, new THREE.CylinderGeometry(k * 0.07, k * 0.1, k * 0.32, 5), m.wood, x, k * 0.16, z);
        putPart(group, new THREE.ConeGeometry(k * 0.26, k * 0.62, 6), m.green, x, k * 0.55, z);
    }
    function houseAt(x, z, rot, wall, roof) {
        const home = new THREE.Group();
        home.position.set(x, 0, z);
        home.rotation.y = rot;
        box(home, s * 0.95, s * 0.72, s * 0.78, wall, 0, 0, 0);
        putPart(home, new THREE.ConeGeometry(s * 0.68, s * 0.38, 4), roof, 0, s * 0.9, 0);
        group.add(home);
    }
    function peakAt(x, z, scale) {
        const h = s * 2.8 * scale;
        const r = s * 1.15 * scale;
        putPart(group, new THREE.ConeGeometry(r, h, 6), m.rock, x, h * 0.5, z);
        putPart(group, new THREE.ConeGeometry(r * 0.38, h * 0.22, 5), m.marble, x, h * 0.92, z);
    }

    for (let i = 0; i < 6; i++) {
        const angle = settlementUnit(slug, i) * Math.PI * 2;
        const radius = s * (2.4 + settlementUnit(slug, i + 30) * 2.6);
        treeAt(Math.cos(angle) * radius, Math.sin(angle) * radius, 0.75 + settlementUnit(slug, i + 60) * 0.7);
    }
    for (let i = 0; i < 4; i++) {
        const angle = (i / 4) * Math.PI * 2 + 0.5;
        const wall = i % 2 ? m.plaster : m.wood;
        houseAt(Math.cos(angle) * s * 2.15, Math.sin(angle) * s * 2.15, angle, wall, i % 2 ? m.wood : m.rock);
    }

    const highland = { demirci: 1.15, selendi: 1.05, gordes: 0.95, kula: 1.1, koprubasi: 0.8, soma: 0.55 };
    if (highland[slug]) {
        peakAt(-s * 2.6, s * 1.1, highland[slug]);
        peakAt(s * 2.2, -s * 0.6, highland[slug] * 0.72);
    }

    if (slug === "yunusemre") {
        box(group, s * 2.4, s * 0.22, s * 2.4, m.concrete, 0, 0, 0);
        for (let floor = 0; floor < 4; floor++) {
            const w = s * (1.7 - floor * 0.16);
            const y = s * (0.22 + floor * 0.72);
            box(group, w, s * 0.64, w, m.glass, 0, y, 0);
            box(group, w * 1.08, s * 0.06, w * 1.08, m.metal, 0, y + s * 0.64, 0);
        }
        const mast = column(group, s * 0.04, s * 0.55, m.metal, 0, 0, 6);
        mast.position.y = s * 3.15;
        const dish = putPart(group, new THREE.CylinderGeometry(s * 0.36, s * 0.36, s * 0.04, 12), m.metal, 0, s * 3.45, 0);
        dish.rotation.x = 0.6;
    } else if (slug === "sehzadeler") {
        box(group, s * 2.1, s * 0.2, s * 2.1, m.marble, 0, 0, 0);
        putPart(group, new THREE.CylinderGeometry(s * 0.72, s * 0.82, s * 0.9, 12), m.marble, 0, s * 0.65, 0);
        const dome = putPart(group, new THREE.SphereGeometry(s * 0.66, 14, 10), m.marble, 0, s * 1.25, 0);
        dome.scale.y = 0.62;
        [-1, 1].forEach(function (side) {
            column(group, s * 0.07, s * 2.15, m.marble, side * s * 0.95, 0, 8);
            putPart(group, new THREE.ConeGeometry(s * 0.12, s * 0.32, 6), m.gold, side * s * 0.95, s * 2.3, 0);
        });
        box(group, s * 1.1, s * 0.7, s * 0.85, m.concrete, s * 1.7, 0, s * 0.2);
        box(group, s * 0.7, s * 1.15, s * 0.6, m.glass, -s * 1.55, 0, -s * 0.2);
    } else if (slug === "salihli") {
        box(group, s * 2.6, s * 0.16, s * 0.9, m.marble, 0, 0, 0);
        for (let i = 0; i < 6; i++) column(group, s * 0.07, s * 1.25, m.marble, (i - 2.5) * s * 0.4, 0, 8);
        box(group, s * 2.5, s * 0.12, s * 0.82, m.marble, 0, s * 1.4, 0);
        putPart(group, new THREE.CylinderGeometry(s * 0.55, s * 0.55, s * 0.18, 16), m.stone, s * 1.5, s * 0.1, s * 1.1);
    } else if (slug === "soma") {
        box(group, s * 1.3, s * 0.95, s * 0.9, m.dark, -s * 1.2, 0, 0);
        [0.4, 1.35].forEach(function (x) {
            putPart(group, new THREE.CylinderGeometry(s * 0.32, s * 0.46, s * 1.7, 12), m.concrete, s * x, s * 0.85, 0);
        });
    } else if (slug === "akhisar") {
        box(group, s * 1.35, s * 1.55, s * 1.05, m.glass, -s * 0.7, 0, 0);
        box(group, s * 0.85, s * 1.05, s * 0.75, m.concrete, s * 0.85, 0, s * 0.35);
        box(group, s * 0.55, s * 1.9, s * 0.55, m.plaster, s * 1.55, 0, -s * 0.2);
        putPart(group, new THREE.ConeGeometry(s * 0.28, s * 0.4, 4), m.gold, s * 1.55, s * 2.1, -s * 0.2);
    } else if (slug === "turgutlu") {
        box(group, s * 1.6, s * 0.7, s * 0.9, m.wood, -s * 0.5, 0, 0);
        box(group, s * 1.1, s * 0.95, s * 0.75, m.plaster, s * 0.9, 0, s * 0.3);
        column(group, s * 0.08, s * 1.8, m.metal, s * 1.6, -s * 0.4, 6);
    } else if (slug === "alasehir") {
        box(group, s * 1.8, s * 0.35, s * 1.2, m.stone, 0, 0, 0);
        for (let i = 0; i < 5; i++) column(group, s * 0.07, s * (0.7 + (i % 3) * 0.25), m.marble, (i - 2) * s * 0.32, 0, 8);
        box(group, s * 0.9, s * 0.85, s * 0.7, m.rock, s * 1.3, 0, s * 0.4);
    } else if (slug === "kirkagac") {
        box(group, s * 1.15, s * 0.8, s * 0.9, m.plaster, -s * 0.4, 0, 0);
        column(group, s * 0.16, s * 1.7, m.stone, s * 0.85, 0, 8);
        putPart(group, new THREE.ConeGeometry(s * 0.28, s * 0.45, 8), m.wood, s * 0.85, s * 1.95, 0);
    } else if (slug === "demirci") {
        box(group, s * 1.7, s * 0.55, s * 1.25, m.stone, 0, 0, 0);
        box(group, s * 1.15, s * 0.7, s * 0.85, m.plaster, 0, s * 0.55, 0);
        putPart(group, new THREE.CylinderGeometry(s * 0.48, s * 0.55, s * 0.4, 10), m.marble, 0, s * 1.45, 0);
        putPart(group, new THREE.SphereGeometry(s * 0.4, 12, 8), m.marble, 0, s * 1.85, 0).scale.y = 0.55;
        column(group, s * 0.06, s * 1.5, m.stone, -s * 0.7, s * 0.35, 6);
    } else if (slug === "gordes") {
        for (let row = 0; row < 3; row++) {
            box(group, s * (1.5 - row * 0.25), s * 0.42, s * 0.7, row % 2 ? m.plaster : m.stone, 0, row * s * 0.42, row * s * 0.15);
        }
    } else if (slug === "golmarmara") {
        const lake = putPart(group, new THREE.CircleGeometry(s * 1.35, 20), new THREE.MeshStandardMaterial({
            color: 0x3ad4c8,
            emissive: 0x14968c,
            emissiveIntensity: 0.45,
            roughness: 0.2,
            metalness: 0.05,
        }), 0, 0.02, 0);
        lake.rotation.x = -Math.PI / 2;
        houseAt(s * 1.5, s * 0.2, 0.4, m.plaster, m.wood);
    } else if (slug === "koprubasi") {
        box(group, s * 2.4, s * 0.12, s * 0.28, m.stone, 0, s * 0.28, 0);
        column(group, s * 0.08, s * 0.4, m.stone, -s * 0.8, 0, 6);
        column(group, s * 0.08, s * 0.4, m.stone, s * 0.8, 0, 6);
        const water = putPart(group, new THREE.BoxGeometry(s * 2.6, 0.02, s * 0.55), new THREE.MeshStandardMaterial({
            color: 0x3ad4c8,
            emissive: 0x14968c,
            emissiveIntensity: 0.4,
            roughness: 0.22,
        }), 0, 0.02, 0);
        water.position.y = 0.03;
    } else if (slug === "sarigol") {
        for (let row = 0; row < 4; row++) {
            box(group, s * 1.6, s * 0.12, s * 0.18, m.green, 0, 0, (row - 1.5) * s * 0.32);
        }
        houseAt(s * 1.2, 0, 0.2, m.plaster, m.wood);
    } else if (slug === "saruhanli") {
        putPart(group, new THREE.SphereGeometry(s * 0.42, 12, 8), m.marble, -s * 0.45, s * 0.38, 0).scale.y = 0.7;
        putPart(group, new THREE.SphereGeometry(s * 0.32, 12, 8), m.marble, s * 0.4, s * 0.28, s * 0.15).scale.y = 0.7;
        box(group, s * 1.2, s * 0.4, s * 0.8, m.plaster, 0, 0, -s * 0.7);
    } else if (slug === "kula") {
        putPart(group, new THREE.ConeGeometry(s * 0.55, s * 1.05, 7), m.dark, -s * 0.5, s * 0.52, 0);
        putPart(group, new THREE.ConeGeometry(s * 0.35, s * 0.7, 6), m.rock, s * 0.45, s * 0.35, s * 0.2);
        houseAt(s * 1.15, -s * 0.2, 0.6, m.stone, m.rock);
    } else if (slug === "ahmetli") {
        houseAt(0, 0, 0.3, m.plaster, m.wood);
        houseAt(s * 0.9, s * 0.35, 1.1, m.wood, m.rock);
    } else {
        houseAt(0, 0, 0.2, m.plaster, m.wood);
        column(group, s * 0.06, s * 1.4, m.metal, s * 0.8, 0, 6);
    }

    return { group: group, spinners: spinners, height: s * 4.2 };
}

function makeRiverRibbon(lines) {
    const positions = [];
    const indices = [];
    const half = 0.05;
    const y = BLOCK + 0.04;
    lines.forEach(function (line) {
        for (let i = 0; i < line.length - 1; i++) {
            const ax = line[i][0];
            const az = -line[i][1];
            const bx = line[i + 1][0];
            const bz = -line[i + 1][1];
            const dx = bx - ax;
            const dz = bz - az;
            const len = Math.hypot(dx, dz);
            if (len < 1e-5) continue;
            const nx = (-dz / len) * half;
            const nz = (dx / len) * half;
            const base = positions.length / 3;
            positions.push(
                ax + nx, y, az + nz,
                ax - nx, y, az - nz,
                bx + nx, y, bz + nz,
                bx - nx, y, bz - nz
            );
            indices.push(base, base + 2, base + 1, base + 1, base + 2, base + 3);
        }
    });
    if (!positions.length) return null;
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute("position", new THREE.Float32BufferAttribute(positions, 3));
    geometry.setIndex(indices);
    const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({
        color: 0x3ee0d4,
        emissive: 0x14968c,
        emissiveIntensity: 0.7,
        roughness: 0.22,
        metalness: 0.06,
        side: THREE.DoubleSide,
        polygonOffset: true,
        polygonOffsetFactor: -2,
        polygonOffsetUnits: -2,
    }));
    mesh.raycast = function () {};
    mesh.castShadow = false;
    mesh.receiveShadow = true;
    return mesh;
}

function main() {
    const section = document.getElementById("teskilat-map");
    const stage = document.getElementById("teskilat-map-stage");
    const labelsRoot = document.getElementById("teskilat-map-labels");
    if (!section || !stage || !labelsRoot) return;

    document.documentElement.classList.add("teskilat-map-page");
    const dialogs = readDialogs();
    const url = section.getAttribute("data-geojson");
    if (!url) return;

    const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true });
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    renderer.setClearColor(0x000000, 0);
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.shadowMap.enabled = true;
    renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    renderer.domElement.className = "teskilat-map__canvas";
    stage.appendChild(renderer.domElement);

    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(24, 1, 0.1, 80);
    scene.add(new THREE.HemisphereLight(0xfff8ee, 0xd8c4a4, 0.62));
    const sun = new THREE.DirectionalLight(0xffc98a, 1.9);
    sun.castShadow = true;
    sun.shadow.mapSize.set(2048, 2048);
    sun.shadow.bias = -0.0006;
    sun.shadow.normalBias = 0.025;
    sun.shadow.radius = 2.5;
    sun.position.set(-5.5, 8.5, 3.2);
    scene.add(sun);
    scene.add(sun.target);
    let shadowGround = null;
    const rim = new THREE.DirectionalLight(TURQUOISE, 0.22);
    rim.position.set(6, 2.4, -4);
    scene.add(rim);

    const mapGroup = new THREE.Group();
    mapGroup.rotation.y = YAW;
    mapGroup.scale.setScalar(MAP_SCALE);
    scene.add(mapGroup);
    const mapHome = new THREE.Vector3();
    let baseShakeStart = null;
    const soilTexture = makeSoilTexture();
    const soilMaterial = new THREE.MeshStandardMaterial({
        map: soilTexture,
        color: 0xfff8ef,
        roughness: 0.68,
        metalness: 0,
    });

    const districts = [];
    const bySlug = {};
    const pickables = [];
    const particles = createParticles();
    scene.add(particles.mesh);

    fetch(url, { credentials: "same-origin" })
        .then(function (response) {
            if (!response.ok) throw new Error("geojson");
            return response.json();
        })
        .then(function (geo) {
            build(geo);
            resize();
            requestAnimationFrame(tick);
        })
        .catch(function () {});

    const pointer = new THREE.Vector2();
    const raycaster = new THREE.Raycaster();
    let hover = null;
    let down = null;

    renderer.domElement.addEventListener("pointermove", function (event) {
        setHover(pick(event));
    });
    renderer.domElement.addEventListener("pointerleave", function () {
        down = null;
        setHover(null);
    });
    renderer.domElement.addEventListener("pointerdown", function (event) {
        if (event.button !== undefined && event.button !== 0) return;
        const slug = pick(event);
        setHover(slug);
        down = { x: event.clientX, y: event.clientY, slug: slug };
    });
    renderer.domElement.addEventListener("pointerup", function (event) {
        if (!down || (event.button !== undefined && event.button !== 0)) return;
        const slug = pick(event);
        const moved = Math.hypot(event.clientX - down.x, event.clientY - down.y);
        const target = down.slug;
        down = null;
        if (moved > 6 || !target || target !== slug) return;
        openDistrict(target);
    });
    window.addEventListener("resize", resize);
    if (window.ResizeObserver) new ResizeObserver(resize).observe(stage);

    function build(geo) {
        const features = geo.features || [];
        const origin = originOf(features);
        const rivers = riverLines(geo, origin);
        features.forEach(function (feature) {
            const props = feature.properties || {};
            const slug = props.slug;
            const source = ringOf(feature.geometry);
            if (!slug || !source) return;
            const ring = toSceneRing(source, origin);
            if (ring.length < 3) return;
            const holes = holesOf(feature.geometry)
                .map(function (hole) {
                    return toSceneRing(hole, origin);
                })
                .filter(function (hole) {
                    return hole.length >= 3;
                });
            const box = boundsOf(ring);
            const shape = makeShape(ring, holes);
            const geometry = new THREE.ExtrudeGeometry(shape, {
                depth: BLOCK,
                bevelEnabled: false,
                steps: 1,
            });
            splitLidGroups(geometry);
            writeUvs(geometry, box);
            geometry.rotateX(-Math.PI / 2);
            geometry.computeVertexNormals();
            const terrain = makeTerrainTexture(ring, box, rivers);
            const materials = [
                soilMaterial,
                new THREE.MeshStandardMaterial({
                    map: terrain.map,
                    bumpMap: terrain.bump,
                    bumpScale: 0.16,
                    color: 0xffffff,
                    roughness: 0.84,
                    metalness: 0.02,
                }),
            ];
            const mesh = new THREE.Mesh(geometry, materials);
            mesh.castShadow = true;
            mesh.receiveShadow = true;
            mesh.userData.slug = slug;
            const lid = materials[1];
            const root = new THREE.Group();
            const lift = new THREE.Group();
            root.add(lift);
            lift.add(mesh);
            const gold = makeBorderRibbon(ring, BLOCK + 0.02, BORDER_WIDTH);
            lift.add(gold);
            const footprint = new THREE.Mesh(
                new THREE.ShapeGeometry(shape),
                new THREE.MeshBasicMaterial({
                    color: GOLD,
                    transparent: true,
                    opacity: 0,
                    depthWrite: false,
                    polygonOffset: true,
                    polygonOffsetFactor: 1,
                    polygonOffsetUnits: 1,
                })
            );
            footprint.geometry.rotateX(-Math.PI / 2);
            footprint.position.y = 0.01;
            footprint.raycast = function () {};
            const footprintAqua = new THREE.Mesh(
                footprint.geometry,
                new THREE.MeshBasicMaterial({
                    color: TURQUOISE,
                    transparent: true,
                    opacity: 0,
                    depthWrite: false,
                })
            );
            footprintAqua.position.y = 0.008;
            footprintAqua.raycast = function () {};
            root.add(footprintAqua);
            root.add(footprint);
            const ground = makeLines(ring, 0.016, TURQUOISE, 0);
            root.add(ground);
            mapGroup.add(root);
            const centroid = areaCentroid(ring);
            const district = {
                slug: slug,
                name: props.name || slug,
                neighbors: props.neighbors || [],
                root: root,
                lift: lift,
                mesh: mesh,
                lid: lid,
                gold: gold.material,
                footprint: footprint.material,
                footprintAqua: footprintAqua.material,
                ground: ground.material,
                perimeter: ring.map(function (point) {
                    return { x: point[0], z: -point[1] };
                }),
                centroid: { x: centroid[0], z: -centroid[1] },
                spanX: box.maxX - box.minX,
                spanY: box.maxY - box.minY,
                y: 0,
                vy: 0,
                target: 0,
                shakeStart: null,
                spill: null,
            };
            districts.push(district);
            bySlug[slug] = district;
            pickables.push(mesh);
            const settlement = makeSettlement(slug);
            const fit = Math.min(box.maxX - box.minX, box.maxY - box.minY);
            const scale = Math.max(0.62, Math.min(1.35, fit / 1.05));
            settlement.group.scale.setScalar(scale);
            settlement.group.position.set(centroid[0], BLOCK + 0.01, -centroid[1]);
            lift.add(settlement.group);
            settlement.group.traverse(function (obj) {
                if (obj.isMesh) {
                    obj.castShadow = true;
                    obj.receiveShadow = true;
                }
            });
            district.landmark = settlement.group;
            district.spinners = settlement.spinners;
            district.labelY = BLOCK + 0.16 * scale;
            makeDistrictMarks(district);
        });
        addRoads();
        const river = makeRiverRibbon(rivers);
        if (river) mapGroup.add(river);
        centerMapGroup();
    }

    function addRoads() {
        const seen = {};
        districts.forEach(function (district) {
            (district.neighbors || []).forEach(function (id) {
                const other = bySlug[id];
                if (!other) return;
                const key = district.slug < id ? district.slug + "|" + id : id + "|" + district.slug;
                if (seen[key]) return;
                seen[key] = true;
                const road = makeRoad(district.centroid, other.centroid);
                if (road) mapGroup.add(road);
            });
        });
    }

    function centerMapGroup() {
        mapGroup.updateMatrixWorld(true);
        const box = new THREE.Box3().setFromObject(mapGroup);
        if (box.isEmpty()) return;
        const center = box.getCenter(new THREE.Vector3());
        mapGroup.position.x -= center.x;
        mapGroup.position.y -= center.y;
        mapGroup.position.z -= center.z;
        mapGroup.updateMatrixWorld(true);
        mapHome.copy(mapGroup.position);
    }

    function makeDistrictMarks(district) {
        const pin = document.createElement("div");
        pin.className = "teskilat-map__pin";
        const mark = document.createElement("span");
        mark.className = "teskilat-map__pin-mark";
        mark.setAttribute("aria-hidden", "true");
        const name = document.createElement("span");
        name.className = "teskilat-map__pin-name";
        name.textContent = district.name;
        pin.append(mark, name);
        const card = document.createElement("div");
        card.className = "teskilat-map__card";
        card.hidden = true;
        const cardName = document.createElement("p");
        cardName.className = "teskilat-map__card-name";
        cardName.textContent = district.name;
        const state = document.createElement("p");
        state.className = "teskilat-map__card-state";
        card.append(cardName, state);
        labelsRoot.append(pin, card);
        district.pinEl = pin;
        district.cardEl = card;
        district.nameEl = name;
        district.cardNameEl = cardName;
        district.stateEl = state;
    }

    function syncLabel(district) {
        const dialog = dialogs[district.slug];
        const name = (dialog && dialog.name) || district.name;
        if (district.nameEl.textContent !== name) district.nameEl.textContent = name;
        if (district.cardNameEl.textContent !== name) district.cardNameEl.textContent = name;
        const durum = gorevDurum(dialog);
        if (district.stateEl.textContent !== durum) district.stateEl.textContent = durum;
    }

    function placeLabels() {
        const width = stage.clientWidth;
        const height = stage.clientHeight;
        const point = new THREE.Vector3();
        districts.forEach(function (district) {
            syncLabel(district);
            point.set(district.centroid.x, district.labelY, district.centroid.z);
            district.lift.localToWorld(point);
            point.project(camera);
            const off = point.z < -1 || point.z > 1;
            const on = district.slug === hover;
            district.pinEl.hidden = off;
            district.cardEl.hidden = off || !on;
            if (off) return;
            const left = (point.x * 0.5 + 0.5) * width + "px";
            const top = (-point.y * 0.5 + 0.5) * height + "px";
            district.pinEl.style.left = left;
            district.pinEl.style.top = top;
            district.cardEl.style.left = left;
            district.cardEl.style.top = top;
        });
    }

    function fitSun() {
        const box = new THREE.Box3().setFromObject(mapGroup);
        if (box.isEmpty()) return;
        const center = box.getCenter(new THREE.Vector3());
        const size = box.getSize(new THREE.Vector3());
        const span = Math.max(size.x, size.y, size.z) * 0.9;
        sun.position.set(center.x - span * 0.9, center.y + span * 1.25, center.z + span * 0.4);
        sun.target.position.copy(center);
        const shadowCamera = sun.shadow.camera;
        shadowCamera.left = shadowCamera.bottom = -span;
        shadowCamera.right = shadowCamera.top = span;
        shadowCamera.near = 0.2;
        shadowCamera.far = span * 6;
        shadowCamera.updateProjectionMatrix();
        if (!shadowGround) {
            shadowGround = new THREE.Mesh(
                new THREE.PlaneGeometry(1, 1),
                new THREE.ShadowMaterial({ opacity: 0.34, color: 0x1c1814 })
            );
            shadowGround.rotation.x = -Math.PI / 2;
            shadowGround.receiveShadow = true;
            shadowGround.raycast = function () {};
            scene.add(shadowGround);
        }
        shadowGround.scale.set(Math.max(size.x, 1) * 1.8, Math.max(size.z, 1) * 1.8, 1);
        shadowGround.position.set(center.x, box.min.y + 0.006, center.z);
    }

    function frameCamera() {
        const box = new THREE.Box3().setFromObject(mapGroup);
        if (box.isEmpty()) return;
        const size = box.getSize(new THREE.Vector3());
        const radius = 0.5 * Math.hypot(size.x, size.y, size.z);
        const fov = (camera.fov * Math.PI) / 180;
        let dist = radius / Math.sin(fov / 2);
        const dirX = Math.cos(ELEVATION) * Math.sin(AZIMUTH);
        const dirY = Math.sin(ELEVATION);
        const dirZ = Math.cos(ELEVATION) * Math.cos(AZIMUTH);
        const look = new THREE.Vector3();
        const corner = new THREE.Vector3();
        const xs = [box.min.x, box.max.x];
        const ys = [box.min.y, box.max.y];
        const zs = [box.min.z, box.max.z];
        function place(distance) {
            camera.position.set(
                look.x + distance * dirX,
                look.y + distance * dirY,
                look.z + distance * dirZ
            );
            camera.lookAt(look);
            camera.near = Math.max(0.05, distance / 80);
            camera.far = distance * 12;
            camera.updateProjectionMatrix();
            camera.updateMatrixWorld();
        }
        function bounds() {
            let minX = Infinity;
            let maxX = -Infinity;
            let minY = Infinity;
            let maxY = -Infinity;
            xs.forEach(function (x) {
                ys.forEach(function (y) {
                    zs.forEach(function (z) {
                        corner.set(x, y, z).project(camera);
                        if (corner.x < minX) minX = corner.x;
                        if (corner.x > maxX) maxX = corner.x;
                        if (corner.y < minY) minY = corner.y;
                        if (corner.y > maxY) maxY = corner.y;
                    });
                });
            });
            return { minX: minX, maxX: maxX, minY: minY, maxY: maxY };
        }
        place(dist);
        for (let pass = 0; pass < 4; pass++) {
            const span = bounds();
            const covered = Math.max(span.maxX - span.minX, span.maxY - span.minY);
            if (covered < 0.05) break;
            dist *= covered / (VIEW_FILL * 2);
            place(dist);
        }
        const fitted = dist;
        dist = fitted / CAMERA_CLOSER;
        place(dist);
        const tan = Math.tan(fov / 2);
        for (let pass = 0; pass < 8; pass++) {
            const span = bounds();
            const overflow = Math.max(
                span.maxX - LOOK_RIGHT,
                LOOK_LEFT - span.minX,
                span.maxY - LOOK_TOP,
                LOOK_BOTTOM - span.minY,
                0
            );
            if (overflow > 0.02 && dist < fitted) {
                dist = Math.min(fitted, dist * (1 + overflow * 0.85));
                place(dist);
                continue;
            }
            const errorX = (span.minX + span.maxX) / 2 - (LOOK_LEFT + LOOK_RIGHT) / 2;
            const errorY = (span.minY + span.maxY) / 2 - (LOOK_BOTTOM + LOOK_TOP) / 2;
            if (Math.abs(errorX) < 0.02 && Math.abs(errorY) < 0.02) break;
            const right = new THREE.Vector3(1, 0, 0).applyQuaternion(camera.quaternion);
            const up = new THREE.Vector3(0, 1, 0).applyQuaternion(camera.quaternion);
            look.addScaledVector(right, errorX * dist * tan * camera.aspect);
            look.addScaledVector(up, errorY * dist * tan);
            place(dist);
        }
        fitSun();
    }

    function resize() {
        const bar = document.querySelector(".teskilat-board__topbar");
        if (bar) document.documentElement.style.setProperty("--teskilat-nav-h", bar.offsetHeight + "px");
        const w = stage.clientWidth;
        const h = stage.clientHeight;
        if (w < 2 || h < 2) return;
        camera.aspect = w / h;
        camera.updateProjectionMatrix();
        renderer.setSize(w, h, false);
        if (districts.length) frameCamera();
    }

    function pick(event) {
        const rect = renderer.domElement.getBoundingClientRect();
        if (!rect.width || !rect.height) return null;
        pointer.x = ((event.clientX - rect.left) / rect.width) * 2 - 1;
        pointer.y = -((event.clientY - rect.top) / rect.height) * 2 + 1;
        mapGroup.updateMatrixWorld(true);
        raycaster.setFromCamera(pointer, camera);
        const hits = raycaster.intersectObjects(pickables, false);
        return hits.length ? hits[0].object.userData.slug : null;
    }

    function setHover(slug) {
        if (slug === hover) return;
        hover = slug;
        districts.forEach(function (district) {
            const on = district.slug === slug;
            district.target = on ? LIFT : 0;
        });
        renderer.domElement.style.cursor = slug ? "pointer" : "default";
        if (slug) separate(slug);
    }

    function separate(slug) {
        const district = bySlug[slug];
        if (!district || reduced) return;
        if (!district.spill || district.spill.t >= SPILL_TIME) startSpill(district);
        const now = performance.now();
        baseShakeStart = now;
        (district.neighbors || []).forEach(function (id) {
            const other = bySlug[id];
            if (!other || other === district) return;
            other.shakeStart = now;
        });
    }

    function startSpill(district) {
        if (!district.perimeter.length) return;
        const total = 40 + Math.floor(Math.random() * 21);
        const schedule = [];
        for (let i = 0; i < total; i++) {
            schedule.push({
                at: (i / total) * SPILL_TIME,
                index: Math.floor(Math.random() * district.perimeter.length),
                born: false,
            });
        }
        district.spill = { t: 0, schedule: schedule };
    }

    function openDistrict(slug) {
        const api = window.TeskilatMerkez;
        if (!api || !slug) return;
        if (hasLive(dialogs[slug])) api.openLive(slug);
        else api.openArchive(slug);
    }

    function emit(district, item, now) {
        const slot = particles.free();
        if (slot < 0) return;
        const vertex = district.perimeter[item.index];
        const local = new THREE.Vector3(vertex.x, BLOCK + 0.02, vertex.z);
        district.lift.localToWorld(local);
        const ox = vertex.x - district.centroid.x;
        const oz = vertex.z - district.centroid.z;
        const len = Math.hypot(ox, oz) || 1;
        const color = CRUMBS[Math.floor(Math.random() * CRUMBS.length)];
        particles.live[slot] = {
            alive: true,
            x: local.x,
            y: local.y,
            z: local.z,
            vx: (ox / len) * 0.16 + (Math.random() - 0.5) * 0.08,
            vy: 0.04 + Math.random() * 0.1,
            vz: (oz / len) * 0.16 + (Math.random() - 0.5) * 0.08,
            fade: 1,
            grounded: false,
            born: now,
            size: 0.012 + Math.random() * 0.018,
            spin: (Math.random() - 0.5) * 6,
            rx: Math.random() * Math.PI,
            ry: Math.random() * Math.PI,
            color: color,
        };
        particles.mesh.setColorAt(slot, new THREE.Color(color));
        item.born = true;
    }

    function updateSpills(dt, now) {
        districts.forEach(function (district) {
            const spill = district.spill;
            if (!spill || spill.t >= SPILL_TIME) return;
            spill.t += dt;
            spill.schedule.forEach(function (item) {
                if (!item.born && spill.t >= item.at) emit(district, item, now);
            });
        });
    }

    function updateParticles(dt, now) {
        const dummy = particles.dummy;
        let dirty = false;
        for (let i = 0; i < PARTICLE_SLOTS; i++) {
            const crumb = particles.live[i];
            if (!crumb || !crumb.alive) {
                dummy.position.set(0, -10, 0);
                dummy.scale.setScalar(0);
                dummy.updateMatrix();
                particles.mesh.setMatrixAt(i, dummy.matrix);
                particles.alpha.setX(i, 0);
                continue;
            }
            dirty = true;
            if (!crumb.grounded) {
                crumb.vy -= GRAVITY * dt;
                crumb.x += crumb.vx * dt;
                crumb.y += crumb.vy * dt;
                crumb.z += crumb.vz * dt;
                crumb.rx += crumb.spin * dt;
                if (crumb.y <= 0.012) {
                    crumb.y = 0.012;
                    crumb.vy = 0;
                    crumb.vx *= 0.35;
                    crumb.vz *= 0.35;
                    crumb.grounded = true;
                }
            } else {
                crumb.fade -= dt / 0.2;
            }
            if (crumb.fade <= 0 || now - crumb.born > 1600) {
                crumb.alive = false;
                particles.alpha.setX(i, 0);
                dummy.scale.setScalar(0);
                dummy.updateMatrix();
                particles.mesh.setMatrixAt(i, dummy.matrix);
                continue;
            }
            dummy.position.set(crumb.x, crumb.y, crumb.z);
            dummy.rotation.set(crumb.rx, crumb.ry, 0);
            dummy.scale.setScalar(crumb.size * (0.45 + 0.55 * crumb.fade));
            dummy.updateMatrix();
            particles.mesh.setMatrixAt(i, dummy.matrix);
            particles.alpha.setX(i, crumb.fade);
        }
        particles.mesh.instanceMatrix.needsUpdate = true;
        particles.alpha.needsUpdate = true;
        if (dirty && particles.mesh.instanceColor) particles.mesh.instanceColor.needsUpdate = true;
    }

    function tick(now) {
        const dt = Math.min(0.033, (now - (tick.last || now)) / 1000);
        tick.last = now;
        districts.forEach(function (district) {
            stepSpring(district, district.target, dt);
            district.lift.position.y = district.y;
            let shakeX = 0;
            let shakeZ = 0;
            if (district.shakeStart !== null) {
                const elapsed = (now - district.shakeStart) / 1000;
                shakeX = shakeOffset(elapsed, 0);
                shakeZ = shakeOffset(elapsed, 0.6);
                if (elapsed >= SHAKE_TIME) district.shakeStart = null;
            }
            district.root.position.x = shakeX;
            district.root.position.z = shakeZ;
            const glow = Math.max(0, Math.min(1, district.y / LIFT));
            district.gold.emissive.setRGB(0.96, 0.82 - glow * 0.08, 0.54 - glow * 0.22);
            district.gold.emissiveIntensity = 0.35 + glow * 1.65;
            district.lid.emissive.setHex(0xf0c36a);
            district.lid.emissiveIntensity = glow * 0.62;
            district.footprint.opacity = glow * 0.55;
            district.footprintAqua.opacity = glow * 0.28;
            district.ground.opacity = glow * 0.85;
            if (!reduced && district.spinners) {
                district.spinners.forEach(function (part) {
                    part.rotation.y += dt * (part.userData.spin || 1);
                });
            }
        });
        let baseX = 0;
        let baseZ = 0;
        if (baseShakeStart !== null) {
            const elapsed = (now - baseShakeStart) / 1000;
            baseX = shakeOffset(elapsed, 0.4);
            baseZ = shakeOffset(elapsed, 1.2);
            if (elapsed >= SHAKE_TIME) baseShakeStart = null;
        }
        mapGroup.position.x = mapHome.x + baseX;
        mapGroup.position.z = mapHome.z + baseZ;
        updateSpills(dt, now);
        updateParticles(dt, now);
        placeLabels();
        renderer.render(scene, camera);
        requestAnimationFrame(tick);
    }

    function createParticles() {
        const geometry = new THREE.BoxGeometry(1, 0.72, 1);
        const alpha = new THREE.InstancedBufferAttribute(new Float32Array(PARTICLE_SLOTS), 1);
        geometry.setAttribute("particleAlpha", alpha);
        const material = new THREE.MeshBasicMaterial({
            color: 0xffffff,
            transparent: true,
            depthWrite: false,
            vertexColors: true,
        });
        material.customProgramCacheKey = function () {
            return "teskilat-soil-particle";
        };
        material.onBeforeCompile = function (shader) {
            shader.vertexShader = shader.vertexShader
                .replace("#include <common>", "#include <common>\nattribute float particleAlpha;\nvarying float vParticleAlpha;\n")
                .replace("#include <begin_vertex>", "#include <begin_vertex>\nvParticleAlpha = particleAlpha;\n");
            shader.fragmentShader = shader.fragmentShader
                .replace("#include <common>", "#include <common>\nvarying float vParticleAlpha;\n")
                .replace("#include <opaque_fragment>", "diffuseColor.a *= vParticleAlpha;\n#include <opaque_fragment>\n");
        };
        const mesh = new THREE.InstancedMesh(geometry, material, PARTICLE_SLOTS);
        mesh.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(PARTICLE_SLOTS * 3), 3);
        mesh.frustumCulled = false;
        mesh.raycast = function () {};
        const dummy = new THREE.Object3D();
        dummy.scale.setScalar(0);
        dummy.updateMatrix();
        for (let i = 0; i < PARTICLE_SLOTS; i++) mesh.setMatrixAt(i, dummy.matrix);
        return {
            mesh: mesh,
            alpha: alpha,
            dummy: new THREE.Object3D(),
            live: new Array(PARTICLE_SLOTS),
            free: function () {
                for (let i = 0; i < PARTICLE_SLOTS; i++) {
                    if (!this.live[i] || !this.live[i].alive) return i;
                }
                return -1;
            },
        };
    }
}

main();
