#!/usr/bin/env python3
"""GlobalFire VFX flipbook / sprite generator (procedural, project-owned, no third-party inputs).

Writes premultiplied-alpha RGBA PNGs to Assets/Art/VFX/Resources/VFX/ :
  rgb = emitted/lit colour already multiplied by coverage, a = occlusion.
The runtime shader GlobalFire/VFX/Particle blends with (One, OneMinusSrcAlpha), so one texture can hold
both glowing fire (high rgb, low a) and occluding smoke (dark rgb, high a). Deterministic: fixed seeds.

    python3 -B tools/art/vfx/gen_vfx_textures.py [--preview out.png]
"""
import argparse
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[3]
OUT = ROOT / "Assets/Art/VFX/Resources/VFX"


# ----------------------------------------------------------------------------- noise
def _smooth(t):
    return t * t * (3.0 - 2.0 * t)


class Noise3:
    """Periodic 3D value noise lattice (seeded). Sample with fbm(x, y, z)."""

    def __init__(self, seed, size=32):
        self.size = size
        self.lat = np.random.default_rng(seed).random((size, size, size)).astype(np.float32)

    def value(self, x, y, z):
        s = self.size
        xi = np.floor(x).astype(np.int64)
        yi = np.floor(y).astype(np.int64)
        zi = np.floor(z).astype(np.int64)
        xf, yf, zf = _smooth(x - xi), _smooth(y - yi), _smooth(z - zi)
        x0, y0, z0 = xi % s, yi % s, zi % s
        x1, y1, z1 = (x0 + 1) % s, (y0 + 1) % s, (z0 + 1) % s
        L = self.lat
        c00 = L[x0, y0, z0] * (1 - xf) + L[x1, y0, z0] * xf
        c10 = L[x0, y1, z0] * (1 - xf) + L[x1, y1, z0] * xf
        c01 = L[x0, y0, z1] * (1 - xf) + L[x1, y0, z1] * xf
        c11 = L[x0, y1, z1] * (1 - xf) + L[x1, y1, z1] * xf
        c0 = c00 * (1 - yf) + c10 * yf
        c1 = c01 * (1 - yf) + c11 * yf
        return c0 * (1 - zf) + c1 * zf

    def fbm(self, x, y, z, octaves=5, lac=2.03, gain=0.5):
        amp, tot, norm = 1.0, 0.0, 0.0
        for o in range(octaves):
            tot = tot + amp * self.value(x + o * 7.31, y + o * 3.17, z + o * 5.53)
            norm += amp
            amp *= gain
            x, y, z = x * lac, y * lac, z * lac
        return tot / norm


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def ramp(v, stops):
    """Piecewise-linear colour ramp; stops = [(pos, (r,g,b)), ...]."""
    v = np.clip(v, 0.0, 1.0)
    out = np.zeros(v.shape + (3,), np.float32)
    for (p0, c0), (p1, c1) in zip(stops[:-1], stops[1:]):
        m = (v >= p0) & (v <= p1)
        t = ((v - p0) / max(p1 - p0, 1e-6))[..., None]
        out[m] = (np.array(c0) * (1 - t) + np.array(c1) * t)[m]
    out[v > stops[-1][0]] = stops[-1][1]
    return out


FIRE = [(0.00, (0.00, 0.00, 0.00)), (0.18, (0.42, 0.05, 0.02)), (0.38, (0.95, 0.26, 0.04)),
        (0.60, (1.00, 0.58, 0.12)), (0.80, (1.00, 0.86, 0.42)), (1.00, (1.00, 0.98, 0.86))]


def grid(n):
    c = (np.arange(n, dtype=np.float32) + 0.5) / n * 2.0 - 1.0
    x, y = np.meshgrid(c, -c)  # y up
    return x, y


def posterize(v, bands, softness=0.35):
    """Hand-painted banding: quantise lighting into soft steps."""
    s = v * bands
    f = np.floor(s)
    fr = s - f
    return (f + smoothstep(0.5 - softness * 0.5, 0.5 + softness * 0.5, fr)) / bands


def lit_shading(d, x, y, light=(-0.62, 0.62), bump=None):
    """Fake volumetric lighting from a coverage field: normal ~ -grad(d) plus a dome term."""
    gy, gx = np.gradient(d)
    nx, ny = -gx * 18.0, gy * 18.0  # image rows go down; y is up
    if bump is not None:
        by, bx = np.gradient(bump)
        nx, ny = nx - bx * 6.0, ny + by * 6.0
    nz = np.ones_like(d) * 0.9
    ln = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-6
    L = np.array([light[0], light[1], 0.55]); L = L / np.linalg.norm(L)
    return np.clip((nx * L[0] + ny * L[1] + nz * L[2]) / ln, 0.0, 1.0)


def cell_window(x, y, inner=0.84, outer=0.98):
    r = np.maximum(np.abs(x), np.abs(y))
    return 1.0 - smoothstep(inner, outer, r)


def to_png(rgb_premul, a, path):
    rgb = np.clip(rgb_premul, 0, 1)
    a = np.clip(a, 0, 1)
    img = np.concatenate([rgb, a[..., None]], axis=-1)
    Image.fromarray((img * 255.0 + 0.5).astype(np.uint8), "RGBA").save(path, optimize=True)
    return path


def sheet(frames, cols, rows):
    n = frames[0].shape[0]
    out = np.zeros((rows * n, cols * n, frames[0].shape[2]), np.float32)
    for i, f in enumerate(frames):
        r, c = divmod(i, cols)
        out[r * n:(r + 1) * n, c * n:(c + 1) * n] = f
    return out


# ----------------------------------------------------------------------------- flipbooks
def billow_field(x, y, blobs, nz, t, detail=0.10, seed_off=0.0):
    """Union of spheres -> height map h (cauliflower billows) with fbm surface detail.
    blobs: list of (cx, cy, r). Returns (coverage, light, h)."""
    h = np.zeros_like(x)
    for cx, cy, r in blobs:
        d2 = (x - cx) ** 2 + (y - cy) ** 2
        h = np.maximum(h, np.sqrt(np.clip(r * r - d2, 0, None)))
    n1 = nz.fbm(x * 5.0 + seed_off, y * 5.0, t * 1.3, 4)
    h = h + (n1 - 0.5) * detail * smoothstep(0.0, 0.06, h)
    h = np.clip(h, 0, None)
    cov = smoothstep(0.0, 0.035, h)
    gy, gx = np.gradient(h)
    nx, ny = -gx * x.shape[1] / 2.0, gy * x.shape[0] / 2.0
    nzv = np.ones_like(h) * 1.0
    ln = np.sqrt(nx * nx + ny * ny + nzv * nzv) + 1e-6
    L = np.array([-0.55, 0.62, 0.56]); L = L / np.linalg.norm(L)
    light = np.clip((nx * L[0] + ny * L[1] + nzv * L[2]) / ln, 0, 1)
    return cov, light, h, n1


def blob_layout(rng, count, spread):
    out = []
    for j in range(count):
        a = rng.random() * 6.283
        rad = spread * (0.25 + 0.75 * np.sqrt(rng.random())) if j else 0.0
        out.append((np.cos(a) * rad, np.sin(a) * rad * 0.85 + 0.05, 0.42 + 0.28 * rng.random()))
    return out


def explosion(n=128, cols=8, rows=8, seed=11):
    nz = Noise3(seed)
    base = blob_layout(np.random.default_rng(seed), 11, 0.55)
    x, y = grid(n)
    frames = []
    count = cols * rows
    for i in range(count):
        t = i / (count - 1)
        grow = 1 - (1 - t) ** 3            # fast expansion
        S = 0.30 + 0.58 * grow              # overall size
        blobs = [(cx * S * (0.7 + 0.5 * grow), cy * S * (0.7 + 0.5 * grow) + 0.10 * t, r * S) for cx, cy, r in base]
        cov, light, h, n1 = billow_field(x, y, blobs, nz, t, detail=0.10 * S)
        hn = np.clip(h / (0.7 * S + 1e-3), 0, 1)         # 1 = thick centre of billow
        # dissipation: billows thin out from the edges + noise erosion
        erode = smoothstep(0.50, 1.0, t)
        cov = np.clip(cov * (1.0 + 0.6 * (n1 - 0.5)) - erode * (1.15 - hn) * 1.2, 0, 1)
        cov *= cell_window(x, y)
        # temperature: hot in thick cores early, cooling to smoke
        heat = np.clip(hn * 1.25 + (n1 - 0.5) * 0.6, 0, 1.2) * (1 - t) ** 1.6 * 1.35
        T = np.clip(heat, 0, 1)
        fire_col = ramp(T, FIRE)
        fire_w = smoothstep(0.10, 0.40, T)
        lp = posterize(light, 4, 0.45)
        smoke_dark, smoke_lit = np.array([0.07, 0.06, 0.06]), np.array([0.42, 0.36, 0.30])
        smoke_col = smoke_dark * (1 - lp[..., None]) + smoke_lit * lp[..., None]
        # fire glowing through the smoke from below/inside
        inner = np.clip(hn * (1 - t) ** 1.2, 0, 1)
        smoke_col = smoke_col + np.array([0.75, 0.25, 0.04]) * (inner ** 1.5 * (1 - lp) * 0.9)[..., None]
        a = cov * (0.62 + 0.38 * smoothstep(0.05, 0.45, t)) * (1 - fire_w * 0.5)
        rgb = fire_col * (fire_w * cov)[..., None] * (0.80 + 0.35 * lp[..., None]) + smoke_col * (a * (1 - fire_w))[..., None]
        fade = 1 - smoothstep(0.80, 1.0, t)
        frames.append(np.concatenate([rgb * fade, (a * fade)[..., None]], -1))
    s = sheet(frames, cols, rows)
    return s[..., :3], s[..., 3]


def smoke(n=128, cols=8, rows=8, seed=23):
    """Neutral light-grey painted puff (tinted at runtime: dark soot, dirt brown, dust)."""
    nz = Noise3(seed)
    base = blob_layout(np.random.default_rng(seed), 8, 0.45)
    x, y = grid(n)
    frames = []
    count = cols * rows
    for i in range(count):
        t = i / (count - 1)
        grow = 1 - (1 - t) ** 2
        S = 0.40 + 0.50 * grow
        blobs = [(cx * S * (0.8 + 0.4 * grow), cy * S * (0.8 + 0.4 * grow), r * S) for cx, cy, r in base]
        cov, light, h, n1 = billow_field(x, y, blobs, nz, t, detail=0.12 * S, seed_off=3.0)
        hn = np.clip(h / (0.7 * S + 1e-3), 0, 1)
        erode = smoothstep(0.25, 1.0, t)
        cov = np.clip(cov * (1.0 + 0.6 * (n1 - 0.5)) - erode * (1.2 - hn) * 1.1, 0, 1)
        cov *= cell_window(x, y)
        lp = posterize(light, 4, 0.5)
        col = np.array([0.30, 0.30, 0.33]) * (1 - lp[..., None]) + np.array([0.95, 0.92, 0.86]) * lp[..., None]
        a = np.clip(cov * 0.95, 0, 1) * smoothstep(0.0, 0.05, t + 0.015)
        frames.append(np.concatenate([col * a[..., None], a[..., None]], -1))
    s = sheet(frames, cols, rows)
    return s[..., :3], s[..., 3]


def fire(n=128, cols=8, rows=8, seed=37):
    nz = Noise3(seed)
    x, y = grid(n)
    frames = []
    count = cols * rows
    for i in range(count):
        t = i / (count - 1)
        yy = (y + 1) * 0.5  # 0 bottom .. 1 top
        n1 = nz.fbm(x * 3.0 + 1, y * 2.2 - t * 5.0, t * 1.5, 5)
        n2 = nz.fbm(x * 6.0 + 7, y * 4.0 - t * 8.0, t * 2.0 + 3, 3)
        width = (0.55 - 0.42 * yy) * (0.75 + 0.5 * n1)
        width *= 0.6 + 0.4 * smoothstep(0.0, 0.25, t) * (1 - smoothstep(0.7, 1.0, t))
        body = smoothstep(width + 0.05, width - 0.12, np.abs(x + (n2 - 0.5) * 0.35 * yy))
        hmax = 0.35 + 0.6 * np.sin(np.pi * min(1.0, t * 1.2)) * (0.6 + 0.4 * n1)
        body *= smoothstep(hmax + 0.1, hmax - 0.25, yy) * smoothstep(-0.02, 0.10, yy)
        T = np.clip(body * (1.15 - yy * 0.9) * (0.55 + 0.8 * n2), 0, 1)
        T *= (1 - smoothstep(0.75, 1.0, t))
        T *= cell_window(x, y)
        col = ramp(T, FIRE)
        a = np.clip(T * 0.35, 0, 1)
        frames.append(np.concatenate([col * smoothstep(0.02, 0.3, T)[..., None], a[..., None]], -1))
    s = sheet(frames, cols, rows)
    return s[..., :3], s[..., 3]


# ----------------------------------------------------------------------------- single sprites
def glow(n=128):
    x, y = grid(n)
    r = np.sqrt(x * x + y * y)
    g = np.clip(1 - r, 0, 1) ** 2.2 + 0.6 * np.exp(-(r / 0.16) ** 2)
    g = np.clip(g, 0, 1) * cell_window(x, y, 0.9, 1.0)
    return np.stack([g, g, g], -1), g * 0.0


def spark(n=64):
    """Round hot dot; Unity stretched billboards elongate it along velocity into a streak."""
    x, y = grid(n)
    r = np.sqrt(x * x + y * y)
    g = np.clip(np.exp(-(r / 0.22) ** 2) + 0.35 * np.clip(1 - r, 0, 1) ** 3, 0, 1) * cell_window(x, y, 0.9, 1.0)
    return np.stack([g, g, g], -1), g * 0.0


def star(n=128, seed=5):
    """Four-point glint (ore sparkle / muzzle core)."""
    x, y = grid(n)
    r = np.sqrt(x * x + y * y)
    rays = np.exp(-(np.abs(x) / 0.035)) * np.clip(1 - np.abs(y), 0, 1) ** 2 + \
        np.exp(-(np.abs(y) / 0.035)) * np.clip(1 - np.abs(x), 0, 1) ** 2
    d = 0.7071
    u, v = (x + y) * d, (x - y) * d
    rays += 0.45 * (np.exp(-(np.abs(u) / 0.03)) * np.clip(1 - np.abs(v) * 1.6, 0, 1) ** 2 +
                    np.exp(-(np.abs(v) / 0.03)) * np.clip(1 - np.abs(u) * 1.6, 0, 1) ** 2)
    g = np.clip(rays + np.exp(-(r / 0.12) ** 2), 0, 1) * cell_window(x, y, 0.88, 1.0)
    return np.stack([g, g, g], -1), g * 0.0


def muzzle(n=128, frames=4, seed=41):
    """4 muzzle-flash frames side by side (512x128): petal star, hot core, slight smoke edge."""
    nz = Noise3(seed)
    x, y = grid(n)
    out = []
    for i in range(frames):
        ang = np.arctan2(y, x)
        r = np.sqrt(x * x + y * y)
        k = 5 + i
        petals = 0.5 + 0.5 * np.cos(ang * k + i * 1.3)
        n1 = nz.fbm(x * 4 + i * 3.3, y * 4, i * 0.7, 4)
        reach = 0.32 + 0.55 * petals ** 3 * (0.6 + 0.6 * n1)
        d = smoothstep(reach, reach - 0.25, r)
        T = np.clip(d * (1.2 - r * 0.9), 0, 1)
        col = ramp(np.clip(T * 1.1, 0, 1), FIRE)
        col = col * smoothstep(0.02, 0.25, T)[..., None]
        a = np.clip(d * 0.25, 0, 1) * cell_window(x, y, 0.85, 1.0)
        out.append(np.concatenate([col * cell_window(x, y, 0.85, 1.0)[..., None], a[..., None]], -1))
    s = sheet(out, frames, 1)
    return s[..., :3], s[..., 3]


def debris(n=128, cols=4, rows=4, seed=53):
    """16 chunky debris silhouettes: dark metal/rock with warm rim light (painted)."""
    rng = np.random.default_rng(seed)
    nz = Noise3(seed)
    x, y = grid(n)
    out = []
    for i in range(cols * rows):
        ang = np.arctan2(y, x)
        r = np.sqrt(x * x + y * y)
        k = rng.integers(4, 8)
        ph = rng.random() * 6.28
        jag = 0.42 + 0.05 * np.cos(ang * k + ph) + 0.10 * (nz.fbm(np.cos(ang) * 1.5 + i, np.sin(ang) * 1.5, i * 0.37, 2) - 0.5) * 2
        ang_q = np.round(ang / (6.283 / k)) * (6.283 / k)
        jag = jag * (0.9 + 0.1 * np.cos(ang - ang_q))
        jag *= 0.75 + 0.25 * rng.random()
        sx, sy = 1 + rng.random() * 0.6, 1 + rng.random() * 0.4
        rr = np.sqrt((x * sx) ** 2 + (y * sy) ** 2)
        d = smoothstep(jag, jag - 0.05, rr)
        light = posterize(lit_shading(smoothstep(jag, jag - 0.35, rr), x, y), 3, 0.3)
        base = np.array([0.16, 0.14, 0.13]) if i % 3 else np.array([0.24, 0.20, 0.15])
        col = base * (0.55 + 1.1 * light[..., None]) + np.array([0.35, 0.16, 0.05]) * (1 - light[..., None]) * 0.25
        col = col * d[..., None]
        out.append(np.concatenate([col, d[..., None]], -1))
    s = sheet(out, cols, rows)
    return s[..., :3], s[..., 3]


def scorch(n=256, seed=61):
    nz = Noise3(seed)
    x, y = grid(n)
    r = np.sqrt(x * x + y * y)
    ang = np.arctan2(y, x)
    n1 = nz.fbm(x * 3, y * 3, 0.5, 5)
    streak = nz.fbm(np.cos(ang) * 3, np.sin(ang) * 3, 1.7, 3)
    reach = 0.58 + 0.16 * (streak - 0.5) * 2.0 + 0.35 * (n1 - 0.5)
    d = smoothstep(reach, reach - 0.45, r) * (0.75 + 0.35 * n1)
    d = np.clip(d, 0, 1) * cell_window(x, y, 0.85, 1.0)
    col = np.array([0.05, 0.04, 0.035]) + np.array([0.10, 0.07, 0.05]) * (1 - n1)[..., None]
    a = np.clip(d * 0.9, 0, 1)
    return col * a[..., None], a


def shockwave(n=256, seed=67):
    nz = Noise3(seed)
    x, y = grid(n)
    r = np.sqrt(x * x + y * y)
    n1 = nz.fbm(x * 5, y * 5, 0.2, 3)
    w = 0.08 + 0.05 * n1
    ring = np.exp(-((r - 0.80) / w) ** 2) + 0.35 * np.exp(-((r - 0.70) / 0.12) ** 2) * (r < 0.8)
    g = np.clip(ring * (0.7 + 0.6 * n1), 0, 1) * cell_window(x, y, 0.92, 1.0)
    return np.stack([g, g * 0.92, g * 0.78], -1), g * 0.12


def arc(w=256, h=64, seed=71):
    """Tileable (along U) electric arc strip: hot core line + soft glow; brightness knots along U."""
    nz = Noise3(seed)
    u = (np.arange(w) + 0.5) / w
    v = (np.arange(h) + 0.5) / h * 2 - 1
    U, V = np.meshgrid(u, v)
    knots = 0.65 + 0.35 * np.sin(U * np.pi * 2 * 3) * np.sin(U * np.pi * 2 * 5 + 1.0)
    glowv = np.exp(-(V / 0.42) ** 2) * 0.55 + np.exp(-(V / 0.12) ** 2) * 0.9
    core = np.exp(-(V / 0.05) ** 2)
    g = np.clip(glowv * knots, 0, 1)
    rgb = np.stack([np.clip(g * 0.55 + core, 0, 1), np.clip(g * 0.85 + core, 0, 1), np.clip(g + core, 0, 1)], -1)
    return rgb, np.zeros_like(g)


def marker(n=256):
    """Move-order ground marker: ring + four inward chevrons (white, tinted at runtime)."""
    x, y = grid(n)
    r = np.sqrt(x * x + y * y)
    ring = np.exp(-((r - 0.62) / 0.035) ** 2)
    ch = np.zeros_like(r)
    for ax, ay in [(1, 0), (-1, 0), (0, 1), (0, -1)]:
        along = x * ax + y * ay  # radial distance along this arm
        side = np.abs(x * ay - y * ax)
        tip = 0.70 + side * 0.9  # chevron: V pointing inward
        band = np.exp(-((along - tip) / 0.045) ** 2) * (side < 0.20)
        ch = np.maximum(ch, band)
    g = np.clip(ring * 0.8 + ch, 0, 1) * cell_window(x, y, 0.94, 1.0)
    return np.stack([g, g, g], -1), g * 0.35


def beam(w=64, h=64):
    """Uniform-along-U beam profile (prism / tracer core): white core + soft halo across V."""
    v = (np.arange(h) + 0.5) / h * 2 - 1
    prof = np.exp(-(v / 0.38) ** 2) * 0.55 + np.exp(-(v / 0.10) ** 2)
    g = np.clip(np.tile(prof[:, None], (1, w)), 0, 1)
    return np.stack([g, g, g], -1), np.zeros_like(g)


TEXTURES = {
    "vfx_beam": beam,
    "vfx_explosion_8x8": explosion,
    "vfx_smoke_8x8": smoke,
    "vfx_fire_8x8": fire,
    "vfx_glow": glow,
    "vfx_spark": spark,
    "vfx_star": star,
    "vfx_muzzle_4x1": muzzle,
    "vfx_debris_4x4": debris,
    "vfx_scorch": scorch,
    "vfx_shockwave": shockwave,
    "vfx_arc": arc,
    "vfx_marker": marker,
}


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default="")
    ap.add_argument("--preview", default="")
    a = ap.parse_args(argv)
    OUT.mkdir(parents=True, exist_ok=True)
    names = [s for s in a.only.split(",") if s] or list(TEXTURES)
    prev = []
    for name in names:
        rgb, alpha = TEXTURES[name]()
        p = to_png(rgb, alpha, OUT / f"{name}.png")
        print(f"VFX_TEX {p.relative_to(ROOT)} {rgb.shape[1]}x{rgb.shape[0]}")
        prev.append((name, rgb, alpha))
    if a.preview:
        # Composite each texture over a mid-grey ground (premultiplied over) for review.
        tiles = []
        for name, rgb, alpha in prev:
            bg = np.ones_like(rgb) * np.array([0.36, 0.33, 0.27])
            comp = rgb + bg * (1 - alpha[..., None])
            im = Image.fromarray((np.clip(comp, 0, 1) * 255).astype(np.uint8)).resize((512, int(512 * rgb.shape[0] / rgb.shape[1])))
            tiles.append(im)
        W = 512 * 3
        rows = [tiles[i:i + 3] for i in range(0, len(tiles), 3)]
        H = sum(max(t.size[1] for t in r) for r in rows)
        sheet_im = Image.new("RGB", (W, H), (20, 20, 20))
        yy = 0
        for r in rows:
            for j, t in enumerate(r):
                sheet_im.paste(t, (j * 512, yy))
            yy += max(t.size[1] for t in r)
        sheet_im.save(a.preview)
        print("preview", a.preview)
    return 0


if __name__ == "__main__":
    sys.exit(main())
