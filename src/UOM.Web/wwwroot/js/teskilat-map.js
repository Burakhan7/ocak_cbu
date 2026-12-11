import * as THREE from "three";

// Parent Teşkilat alanı welcome only. Isometric-ish view: 42° elevation (about 45°),
// 45° azimuth, slight perspective. The group yaws +90° so the province lies with
// Yunusemre and Şehzadeler at the bottom-left and Demirci and Selendi at the top-right.
// Box3 recenters the group on the origin. The camera stays locked (no orbit),
// closer to (0,0,0), with the province under the HUD and out to the right and bottom.
// Hover lifts a district by 0.4. Click calls TeskilatMerkez.

const GOLD = 0xc4a574;
const TURQUOISE = 0x5f948f;
const BLOCK = 0.28;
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
const VIEW_FILL = 0.84;
const CAMERA_CLOSER = 1.7;
const BORDER = 0xf5d08a;
const BORDER_WIDTH = 0.012;
const LOOK_LEFT = -0.9;
const LOOK_RIGHT = 0.9;
const LOOK_TOP = 0.56;
const LOOK_BOTTOM = -0.9;
const DIORAMA_SLUGS = [
    "yunusemre", "sehzadeler", "salihli", "soma", "akhisar", "alasehir", "kula",
    "demirci", "turgutlu", "kirkagac", "gordes", "golmarmara", "koprubasi",
    "selendi", "ahmetli", "saruhanli", "sarigol",
];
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
    const water = [38, 198, 190];
    const olive = [98, 106, 54];
    const soil = [158, 114, 70];
    const rock = [128, 130, 126];
    const peak = [176, 178, 172];
    let r;
    let g;
    let b;
    if (h < 0.2) {
        const t = h / 0.2;
        r = mixChannel(water[0], olive[0], t);
        g = mixChannel(water[1], olive[1], t);
        b = mixChannel(water[2], olive[2], t);
    } else if (h < 0.48) {
        const t = (h - 0.2) / 0.28;
        r = mixChannel(olive[0], soil[0], t);
        g = mixChannel(olive[1], soil[1], t);
        b = mixChannel(olive[2], soil[2], t);
    } else if (h < 0.76) {
        const t = (h - 0.48) / 0.28;
        r = mixChannel(soil[0], rock[0], t);
        g = mixChannel(soil[1], rock[1], t);
        b = mixChannel(soil[2], rock[2], t);
    } else {
        const t = Math.min(1, (h - 0.76) / 0.24);
        r = mixChannel(rock[0], peak[0], t);
        g = mixChannel(rock[1], peak[1], t);
        b = mixChannel(rock[2], peak[2], t);
    }
    const contour = (h * 8) % 1;
    if (contour < 0.07) {
        r *= 0.78;
        g *= 0.78;
        b *= 0.8;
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
        new THREE.BoxGeometry(0.012, 0.006, len),
        new THREE.MeshStandardMaterial({
            color: 0xfff4e4,
            emissive: 0xc4a574,
            emissiveIntensity: 0.28,
            roughness: 0.55,
            metalness: 0.04,
        })
    );
    mesh.position.set((a.x + b.x) / 2, BLOCK + 0.02, (a.z + b.z) / 2);
    mesh.rotation.y = Math.atan2(dx, dz);
    mesh.raycast = function () {};
    return mesh;
}

function makeContactShadow(x, z, width) {
    if (!makeContactShadow.material) {
        const canvas = document.createElement("canvas");
        canvas.width = 128;
        canvas.height = 128;
        const ctx = canvas.getContext("2d");
        const glow = ctx.createRadialGradient(64, 64, 6, 64, 64, 62);
        glow.addColorStop(0, "rgba(28, 24, 20, 0.42)");
        glow.addColorStop(0.42, "rgba(28, 24, 20, 0.2)");
        glow.addColorStop(1, "rgba(28, 24, 20, 0)");
        ctx.fillStyle = glow;
        ctx.fillRect(0, 0, 128, 128);
        const texture = new THREE.CanvasTexture(canvas);
        texture.colorSpace = THREE.SRGBColorSpace;
        makeContactShadow.material = new THREE.MeshBasicMaterial({
            map: texture,
            transparent: true,
            depthWrite: false,
            polygonOffset: true,
            polygonOffsetFactor: -1,
            polygonOffsetUnits: -1,
        });
        makeContactShadow.geometry = new THREE.CircleGeometry(0.5, 28);
    }
    const mesh = new THREE.Mesh(makeContactShadow.geometry, makeContactShadow.material);
    mesh.rotation.x = -Math.PI / 2;
    mesh.scale.set(width * 0.62, width * 0.3, 1);
    mesh.position.set(x, BLOCK + 0.02, z);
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

function makeLandmark(slug) {
    const m = landmarkMaterials();
    const u = 0.072;
    const group = new THREE.Group();
    const spinners = [];
    let height = u * 3;

    function box(parent, w, h, d, material, x, y, z) {
        return putPart(parent, new THREE.BoxGeometry(w, h, d), material, x, y + h / 2, z);
    }
    function column(parent, radius, h, material, x, z, sides) {
        return putPart(parent, new THREE.CylinderGeometry(radius, radius, h, sides || 8), material, x, h / 2, z);
    }

    if (slug === "yunusemre") {
        box(group, u * 3.4, u * 0.35, u * 3.4, m.metal, 0, 0, 0);
        for (let floor = 0; floor < 4; floor++) {
            const w = u * (2.5 - floor * 0.22);
            const y = u * (0.35 + floor * 0.95);
            box(group, w, u * 0.82, w, m.glass, 0, y, 0);
            box(group, w * 1.08, u * 0.08, w * 1.08, m.metal, 0, y + u * 0.82, 0);
        }
        const ring = putPart(group, new THREE.TorusGeometry(u * 1.65, u * 0.055, 8, 24), m.neon, 0, u * 2.3, 0);
        ring.rotation.x = Math.PI / 2;
        const radar = new THREE.Group();
        radar.position.y = u * 4.55;
        radar.userData.spin = 0.9;
        column(radar, u * 0.07, u * 0.55, m.metal, 0, 0, 6);
        const dish = putPart(radar, new THREE.CylinderGeometry(u * 0.72, u * 0.72, u * 0.07, 12), m.metal, 0, u * 0.62, 0);
        dish.rotation.x = 0.55;
        putPart(radar, new THREE.BoxGeometry(u * 1.15, u * 0.045, u * 0.1), m.gold, 0, u * 0.78, 0);
        group.add(radar);
        spinners.push(radar);
        height = u * 5.4;
    } else if (slug === "sehzadeler") {
        box(group, u * 2.4, u * 0.28, u * 2.4, m.marble, 0, 0, 0);
        putPart(group, new THREE.CylinderGeometry(u * 0.85, u * 0.95, u * 1.15, 10), m.marble, 0, u * 0.86, 0);
        putPart(group, new THREE.SphereGeometry(u * 0.78, 12, 8), m.marble, 0, u * 1.7, 0).scale.y = 0.62;
        [-1, 1].forEach(function (side) {
            column(group, u * 0.09, u * 2.7, m.marble, side * u * 1.15, 0, 6);
            putPart(group, new THREE.ConeGeometry(u * 0.16, u * 0.42, 6), m.gold, side * u * 1.15, u * 2.9, 0);
        });
        putPart(group, new THREE.ConeGeometry(u * 1.15, u * 2.5, 7), m.green, u * 2.7, u * 1.25, u * 0.35);
        height = u * 3.3;
    } else if (slug === "salihli") {
        box(group, u * 3.6, u * 0.22, u * 1.15, m.marble, 0, 0, 0);
        for (let i = 0; i < 6; i++) {
            column(group, u * 0.11, u * 1.85, m.marble, (i - 2.5) * u * 0.55, 0, 8);
        }
        box(group, u * 3.5, u * 0.18, u * 1.05, m.marble, 0, u * 2.07, 0);
        height = u * 2.3;
    } else if (slug === "soma") {
        box(group, u * 1.55, u * 1.25, u * 1.1, m.dark, -u * 1.45, 0, 0);
        box(group, u * 1.55, u * 0.1, u * 0.16, m.gold, -u * 1.45, u * 0.62, u * 0.56);
        [0.55, 1.7].forEach(function (x) {
            putPart(group, new THREE.CylinderGeometry(u * 0.38, u * 0.55, u * 2.2, 10), m.concrete, u * x, u * 1.1, 0);
            putPart(group, new THREE.TorusGeometry(u * 0.42, u * 0.045, 6, 12), m.metal, u * x, u * 2.05, 0).rotation.x = Math.PI / 2;
        });
        height = u * 2.6;
    } else if (slug === "kula") {
        putPart(group, new THREE.ConeGeometry(u * 0.7, u * 1.35, 7), m.rock, -u * 0.85, u * 0.68, u * 0.15);
        putPart(group, new THREE.ConeGeometry(u * 0.48, u * 0.95, 6), m.dark, u * 0.15, u * 0.48, -u * 0.55);
        putPart(group, new THREE.ConeGeometry(u * 0.32, u * 0.6, 6), m.stone, -u * 0.2, u * 0.3, u * 0.7);
        box(group, u * 1.15, u * 0.85, u * 0.95, m.plaster, u * 1.45, 0, u * 0.25);
        putPart(group, new THREE.ConeGeometry(u * 0.85, u * 0.55, 4), m.wood, u * 1.45, u * 1.12, u * 0.25);
        height = u * 1.7;
    } else if (slug === "demirci" || slug === "gordes") {
        if (slug === "gordes") group.rotation.y = 0.7;
        box(group, u * 0.16, u * 2.15, u * 0.16, m.wood, -u * 0.85, 0, 0);
        box(group, u * 0.16, u * 2.15, u * 0.16, m.wood, u * 0.85, 0, 0);
        box(group, u * 2.05, u * 0.14, u * 0.16, m.wood, 0, u * 2.15, 0);
        box(group, u * 1.7, u * 0.1, u * 0.1, m.gold, 0, u * 1.55, 0);
        for (let i = 0; i < 4; i++) {
            box(group, u * 0.04, u * 1.35, u * 0.04, i % 2 ? m.neon : m.gold, (i - 1.5) * u * 0.38, u * 0.15, 0);
        }
        box(group, u * 1.05, u * 0.48, u * 0.8, m.rock, u * 1.7, 0, u * 0.35);
        putPart(group, new THREE.ConeGeometry(u * 0.55, u * 0.95, 5), m.stone, u * 2.15, u * 0.48, -u * 0.25);
        box(group, u * 0.7, u * 0.32, u * 0.85, m.rock, -u * 1.7, 0, u * 0.45);
        height = u * 2.4;
    } else if (slug === "akhisar" || slug === "turgutlu" || slug === "alasehir" || slug === "kirkagac") {
        const turn = { akhisar: 0.35, turgutlu: 1.15, alasehir: 2.05, kirkagac: -0.55 };
        group.rotation.y = turn[slug] || 0;
        box(group, u * 1.55, u * 1.7, u * 1.15, m.glass, -u * 0.95, 0, 0);
        box(group, u * 1.62, u * 0.08, u * 1.22, m.metal, -u * 0.95, u * 1.7, 0);
        box(group, u * 0.42, u * 2.7, u * 0.42, m.plaster, u * 0.85, 0, u * 0.15);
        putPart(group, new THREE.ConeGeometry(u * 0.32, u * 0.48, 4), m.gold, u * 0.85, u * 2.94, u * 0.15);
        putPart(group, new THREE.CylinderGeometry(u * 0.16, u * 0.16, u * 0.04, 10), m.gold, u * 0.85, u * 1.7, u * 0.37);
        putPart(group, new THREE.TorusGeometry(u * 0.48, u * 0.07, 6, 14, Math.PI), m.marble, u * 0.15, u * 0.48, u * 1.05);
        column(group, u * 0.045, u * 3.15, m.metal, u * 1.85, -u * 0.2, 6);
        putPart(group, new THREE.BoxGeometry(u * 0.22, u * 0.08, u * 0.22), m.gold, u * 1.85, u * 3.2, -u * 0.2);
        height = u * 3.5;
    } else {
        const turn = { ahmetli: 0.2, golmarmara: 0.8, koprubasi: 1.4, sarigol: 2.1, saruhanli: 2.7, selendi: -0.4 };
        group.rotation.y = turn[slug] || 0;
        box(group, u * 0.34, u * 2.15, u * 0.34, m.metal, 0, 0, 0);
        box(group, u * 0.5, u * 0.08, u * 0.5, m.gold, 0, u * 2.15, 0);
        const crystal = putPart(group, new THREE.OctahedronGeometry(u * 0.32, 0), m.crystal, 0, u * 2.62, 0);
        crystal.userData.spin = 0.7;
        spinners.push(crystal);
        height = u * 3.05;
    }

    return { group: group, spinners: spinners, height: height };
}

function maskDiorama(image) {
    const canvas = document.createElement("canvas");
    canvas.width = image.width;
    canvas.height = image.height;
    const ctx = canvas.getContext("2d");
    ctx.drawImage(image, 0, 0);
    ctx.globalCompositeOperation = "destination-in";
    const cx = image.width * 0.5;
    const cy = image.height * 0.48;
    const radius = Math.min(image.width, image.height) * 0.5;
    const gradient = ctx.createRadialGradient(cx, cy, radius * 0.2, cx, cy, radius);
    gradient.addColorStop(0, "rgba(0,0,0,1)");
    gradient.addColorStop(0.46, "rgba(0,0,0,1)");
    gradient.addColorStop(1, "rgba(0,0,0,0)");
    ctx.fillStyle = gradient;
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    const map = new THREE.CanvasTexture(canvas);
    map.colorSpace = THREE.SRGBColorSpace;
    map.anisotropy = 4;
    return map;
}

function attachDiorama(district, lift) {
    if (DIORAMA_SLUGS.indexOf(district.slug) < 0) return;
    const loader = new THREE.TextureLoader();
    loader.load(
        "/images/manisa/" + district.slug + ".png",
        function (texture) {
            const image = texture.image;
            if (!image || !image.width || !image.height) {
                texture.dispose();
                return;
            }
            texture.dispose();
            const material = new THREE.SpriteMaterial({
                map: maskDiorama(image),
                transparent: true,
                depthWrite: false,
            });
            const sprite = new THREE.Sprite(material);
            const aspect = image.width / image.height;
            const footprint = Math.min(district.spanX || 0.6, district.spanY || 0.6);
            const longSide = Math.max(0.2, footprint * 0.68);
            const width = aspect >= 1 ? longSide : longSide * aspect;
            const height = aspect >= 1 ? longSide / aspect : longSide;
            sprite.scale.set(width, height, 1);
            sprite.center.set(0.5, 0.15);
            sprite.position.set(district.centroid.x, BLOCK + height * 0.15, district.centroid.z);
            sprite.raycast = function () {};
            lift.add(makeContactShadow(district.centroid.x, district.centroid.z, width));
            lift.add(sprite);
            if (district.landmark) district.landmark.visible = false;
        },
        undefined,
        function () {}
    );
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
            const landmark = makeLandmark(slug);
            landmark.group.position.set(centroid[0], BLOCK + 0.012, -centroid[1]);
            lift.add(landmark.group);
            landmark.group.traverse(function (obj) {
                if (obj.isMesh) {
                    obj.castShadow = true;
                    obj.receiveShadow = true;
                }
            });
            district.landmark = landmark.group;
            district.spinners = landmark.spinners;
            district.labelY = BLOCK * 0.55;
            district.pillEl = makeDistrictPill(district);
            attachDiorama(district, lift);
        });
        addRoads();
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

    function makeDistrictPill(district) {
        const el = document.createElement("div");
        el.className = "teskilat-map__pill";
        const name = document.createElement("p");
        name.className = "teskilat-map__pill-name";
        name.textContent = district.name;
        const state = document.createElement("p");
        state.className = "teskilat-map__pill-state";
        el.append(name, state);
        labelsRoot.appendChild(el);
        district.nameEl = name;
        district.stateEl = state;
        return el;
    }

    function syncLabel(district) {
        const dialog = dialogs[district.slug];
        const name = (dialog && dialog.name) || district.name;
        if (district.nameEl.textContent !== name) district.nameEl.textContent = name;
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
            const el = district.pillEl;
            const off = point.z < -1 || point.z > 1;
            el.hidden = off;
            if (off) return;
            el.style.left = (point.x * 0.5 + 0.5) * width + "px";
            el.style.top = (-point.y * 0.5 + 0.5) * height + "px";
            el.classList.toggle("is-open", district.slug === hover);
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
            district.gold.emissive.setHex(BORDER);
            district.gold.emissiveIntensity = 0.4 + glow * 0.7;
            district.footprint.opacity = glow * 0.5;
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
