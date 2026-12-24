#!/usr/bin/env python3
"""GlobalFire 红警2 经典模式 HD-2D 原创程序化代理资源生成器（GF-P1-17）。

按 tools/art/hd2d_ra2_asset_manifest.json 的规格，用纯 numpy 正交光线投射渲染程序化几何体
（盒体 / 竖直圆柱 / 椭球），输出与 blender_hd2d_baker.py 相同约定的 Albedo / Normal / MSTE 序列帧
（56° 俯角、方向 0 = 北、顺时针；法线为视空间；MSTE.B = 阵营色遮罩），再用 atlas_packer.pack_sequence_atlas 打包。

- 资源 100% 由本脚本数学生成，不读取任何外部图像，确定性（无随机数）。
- 这是“可替换的原创代理美术”：可直接商用授权，但美术质量需人工签收（见 BLOCKERS.md GF-P1-17）。
- 每个定义生成一段主动画：步兵 walk/fly（移动时播放）、载具 hull move（移动时播放）+ turret idle、建筑 idle（循环）。

用法：
    python3 -B tools/art/gen_ra2_procedural_sprites.py --out Assets/Art/Units/HD2D_RA2 [--only ra2_gi,ra2_rhino] [--scale 1.0]
"""
from __future__ import annotations

import argparse
import json
import math
import sys
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import atlas_packer  # noqa: E402

MANIFEST = ROOT / "tools/art/hd2d_ra2_asset_manifest.json"
PITCH = math.radians(56.0)
SS = 2  # 超采样倍数
WORLD_UNITS_PER_METER = 12.0  # 与 buildings.json cellWorldSize 对齐：1 格 = 1 m = 12 世界单位

STEEL = (0.56, 0.58, 0.60)
DARK = (0.22, 0.23, 0.24)
TRACK = (0.16, 0.16, 0.17)
SKIN = (0.80, 0.62, 0.48)
GLASS = (0.30, 0.55, 0.70)
SIDE_BASE = {"allies": (0.60, 0.64, 0.68), "soviets": (0.55, 0.48, 0.40), "both": (0.58, 0.58, 0.56)}


def prim(kind, c, h, color, part, metal=0.3, smooth=0.5, team=False, emit=0.0, striped=False):
    return {"kind": kind, "c": np.array(c, float), "h": np.array(h, float), "color": np.array(color, float),
            "part": part, "metal": metal, "smooth": smooth, "team": team, "emit": emit, "striped": striped}


# ---------------------------------------------------------------- 几何体定义

def infantry_prims(defid: str, side: str, frame: int, frames: int):
    ph = 2.0 * math.pi * frame / max(1, frames)
    swing = 0.10 * math.sin(ph)
    bob = 0.025 * abs(math.sin(ph))
    base = SIDE_BASE.get(side, STEEL)
    fly = defid == "ra2_rocketeer"
    z0 = 0.25 if fly else 0.0
    p = []
    if not fly:
        p.append(prim("box", (-0.07, swing, 0.17), (0.045, 0.05, 0.17), DARK, "body"))
        p.append(prim("box", (0.07, -swing, 0.17), (0.045, 0.05, 0.17), DARK, "body"))
    else:
        p.append(prim("box", (0.0, -0.02, 0.10 + z0), (0.09, 0.05, 0.12), DARK, "body"))
        p.append(prim("cyl", (0.0, 0.0, -0.05 + z0), (0.06, 0.0, 0.05), (0.95, 0.6, 0.2), "body", emit=1.0))
    p.append(prim("box", (0.0, 0.0, 0.48 + bob + z0), (0.12, 0.08, 0.16), base, "body", team=True))
    p.append(prim("sph", (0.0, 0.0, 0.73 + bob + z0), (0.075, 0.075, 0.085), SKIN, "body", metal=0.0, smooth=0.3))
    p.append(prim("sph", (0.0, 0.0, 0.78 + bob + z0), (0.085, 0.085, 0.045), base, "body", team=True))
    if defid in ("ra2_allied_engineer", "ra2_soviet_engineer"):
        p.append(prim("box", (0.0, -0.11, 0.48 + bob + z0), (0.09, 0.05, 0.10), (0.85, 0.7, 0.2), "body"))
    elif defid == "ra2_rocketeer":
        p.append(prim("box", (0.0, -0.12, 0.50 + bob + z0), (0.10, 0.05, 0.14), STEEL, "body", metal=0.7))
        p.append(prim("box", (0.10, 0.18, 0.45 + bob + z0), (0.025, 0.16, 0.025), DARK, "body", metal=0.8))
    else:
        if defid == "ra2_flak_trooper":
            # 防空炮兵：粗短的肩扛式发射筒
            p.append(prim("box", (0.11, 0.06, 0.55 + bob + z0), (0.05, 0.20, 0.05), DARK, "body", metal=0.8, smooth=0.6))
        else:
            p.append(prim("box", (0.10, 0.12, 0.45 + bob + z0), (0.025, 0.20, 0.03), DARK, "body", metal=0.8, smooth=0.6))
    return p


TURRET_UNITS = {"ra2_grizzly", "ra2_rhino", "ra2_apocalypse", "ra2_mirage", "ra2_ifv"}


def vehicle_prims(defid: str, side: str, frame: int, frames: int):
    base = SIDE_BASE.get(side, STEEL)
    big = {"ra2_apocalypse": 1.25, "ra2_mcv": 1.3, "ra2_war_miner": 1.15, "ra2_chrono_miner": 1.1}.get(defid, 1.0)
    L, W = 1.15 * big, 0.62 * big
    p = [
        prim("box", (-W + 0.12, 0.0, 0.18), (0.13, L, 0.18), TRACK, "hull", metal=0.6, striped=True),
        prim("box", (W - 0.12, 0.0, 0.18), (0.13, L, 0.18), TRACK, "hull", metal=0.6, striped=True),
        prim("box", (0.0, 0.0, 0.34), (W - 0.2, L * 0.92, 0.16), base, "hull", metal=0.55, smooth=0.55),
        prim("box", (0.0, L * 0.55, 0.46), (W - 0.32, L * 0.25, 0.04), base, "hull", team=True),
    ]
    if defid == "ra2_mcv":
        p.append(prim("box", (0.0, -0.25, 0.80), (W - 0.25, 0.75, 0.32), base, "hull", team=True))
        p.append(prim("box", (0.0, 0.95, 0.66), (W - 0.3, 0.22, 0.18), GLASS, "hull", metal=0.1, smooth=0.9))
    elif defid in ("ra2_war_miner", "ra2_chrono_miner"):
        p.append(prim("box", (0.0, -0.35, 0.78), (W - 0.22, 0.65, 0.28), (0.62, 0.52, 0.28), "hull"))
        p.append(prim("box", (0.0, 0.85, 0.62), (W - 0.3, 0.2, 0.14), base, "hull", team=True))
        if defid == "ra2_chrono_miner":
            p.append(prim("cyl", (0.0, -0.35, 1.12), (0.18, 0.0, 0.06), (0.3, 0.7, 1.0), "hull", emit=0.8))
    elif defid == "ra2_v3":
        p.append(prim("box", (0.0, -0.1, 0.62), (0.16, 0.85, 0.10), STEEL, "hull", metal=0.7))
        p.append(prim("cyl", (0.0, 0.55, 0.78), (0.10, 0.0, 0.10), (0.75, 0.2, 0.15), "hull"))
    if defid in TURRET_UNITS:
        # 炮塔绕单位原点旋转；炮管只略伸出炮塔外沿，使 16 方向并集包围盒紧凑（满足 texture_gate 透明占比）
        tr = 0.46 * big
        reach = 0.70 * big
        p.append(prim("cyl", (0.0, 0.0, 0.62), (tr, 0.0, 0.14), base, "turret", metal=0.55, team=True))
        p.append(prim("box", (0.0, tr * 0.35, 0.78), (tr * 0.45, tr * 0.35, 0.04), base, "turret", metal=0.5))
        if defid == "ra2_apocalypse":
            p.append(prim("box", (-0.13, reach * 0.75, 0.66), (0.05, reach * 0.25, 0.05), DARK, "turret", metal=0.9))
            p.append(prim("box", (0.13, reach * 0.75, 0.66), (0.05, reach * 0.25, 0.05), DARK, "turret", metal=0.9))
        elif defid == "ra2_ifv":
            p.append(prim("box", (0.0, 0.20, 0.82), (0.22, 0.18, 0.08), STEEL, "turret", metal=0.7))
        elif defid == "ra2_mirage":
            p.append(prim("box", (0.0, reach * 0.72, 0.66), (0.06, reach * 0.28, 0.06), GLASS, "turret", metal=0.3, smooth=0.9, emit=0.3))
        else:
            p.append(prim("box", (0.0, reach * 0.72, 0.66), (0.05, reach * 0.28, 0.05), DARK, "turret", metal=0.9))
    return p


def building_prims(defid: str, side: str, foot, frame: int, frames: int):
    fw, fh = foot
    base = SIDE_BASE.get(side, STEEL)
    hx, hy = fw * 0.5 * 0.95, fh * 0.5 * 0.95
    pulse = 0.5 + 0.5 * math.cos(2.0 * math.pi * frame / max(1, frames))
    civ = defid == "ra2_civilian_building"
    p = [prim("box", (0.0, 0.0, 0.08), (hx, hy, 0.08), DARK if not civ else (0.5, 0.48, 0.42), "building", metal=0.2)]
    if civ:
        p.append(prim("box", (0.0, 0.0, 0.55), (hx * 0.85, hy * 0.8, 0.45), (0.78, 0.72, 0.62), "building", metal=0.0))
        p.append(prim("box", (0.0, 0.0, 1.05), (hx * 0.9, hy * 0.85, 0.06), (0.55, 0.25, 0.18), "building", metal=0.0))
        for sx in (-0.45, 0.0, 0.45):
            p.append(prim("box", (sx * hx, -hy * 0.8 - 0.01, 0.6), (0.12, 0.02, 0.12), GLASS, "building",
                          emit=0.2 + 0.6 * pulse * (frame % 2), smooth=0.9))
        return p
    body_h = 0.55 if "barracks" not in defid else 0.4
    p.append(prim("box", (0.0, 0.0, 0.16 + body_h), (hx * 0.82, hy * 0.82, body_h), base, "building", metal=0.45))
    p.append(prim("box", (0.0, 0.0, 0.16 + 2 * body_h + 0.04), (hx * 0.86, hy * 0.86, 0.04), base, "building", team=True))
    top = 0.16 + 2 * body_h + 0.08
    if "power_plant" in defid or "tesla_reactor" in defid:
        for sx in (-0.45, 0.45):
            p.append(prim("cyl", (sx * hx, 0.1, top + 0.35), (0.32, 0.0, 0.35), STEEL, "building", metal=0.6))
        color = (0.4, 0.75, 1.0) if "tesla" in defid else (1.0, 0.75, 0.3)
        p.append(prim("cyl", (0.0, -0.3 * hy, top + 0.12), (0.12, 0.0, 0.12), color, "building", emit=0.4 + 0.6 * pulse))
    elif "refinery" in defid:
        p.append(prim("cyl", (-0.4 * hx, 0.3 * hy, top + 0.4), (0.35, 0.0, 0.4), STEEL, "building", metal=0.7))
        p.append(prim("box", (0.35 * hx, -0.2 * hy, top + 0.15), (0.3, 0.4, 0.15), (0.62, 0.52, 0.28), "building"))
    elif "radar" in defid:
        p.append(prim("cyl", (0.0, 0.0, top + 0.3), (0.06, 0.0, 0.3), DARK, "building", metal=0.8))
        dx = 0.08 * math.cos(2.0 * math.pi * frame / max(1, frames))
        p.append(prim("sph", (dx, 0.0, top + 0.68), (0.45, 0.45, 0.1), STEEL, "building", metal=0.7, smooth=0.7))
    elif "battle_lab" in defid:
        p.append(prim("sph", (0.0, 0.0, top), (hx * 0.6, hy * 0.6, 0.6), (0.7, 0.75, 0.8), "building", metal=0.5,
                      smooth=0.8, emit=0.15 * pulse))
    elif "war_factory" in defid:
        p.append(prim("box", (0.0, -hy * 0.82 - 0.01, 0.5), (hx * 0.45, 0.02, 0.36), DARK, "building", metal=0.7))
        p.append(prim("box", (0.0, 0.3 * hy, top + 0.2), (hx * 0.4, hy * 0.25, 0.2), base, "building", team=True))
    elif "construction_yard" in defid:
        p.append(prim("box", (0.25 * hx, 0.0, top + 0.5), (0.08, 0.08, 0.5), (0.85, 0.7, 0.2), "building", metal=0.6))
        p.append(prim("box", (0.25 * hx, -0.4, top + 0.98), (0.06, 0.6, 0.05), (0.85, 0.7, 0.2), "building", metal=0.6))
    elif "service_depot" in defid:
        p.append(prim("box", (0.0, 0.0, top + 0.02), (hx * 0.5, hy * 0.5, 0.02), (0.35, 0.6, 0.35), "building",
                      emit=0.3 * pulse))
    elif defid == "ra2_pillbox":
        p[1] = prim("cyl", (0.0, 0.0, 0.4), (hx * 0.75, 0.0, 0.32), (0.55, 0.55, 0.5), "building", metal=0.1)
        p[2] = prim("box", (0.0, -hx * 0.7, 0.45), (0.3, 0.08, 0.06), DARK, "building")
    elif defid == "ra2_prism_tower":
        p.append(prim("box", (0.0, 0.0, top + 0.8), (0.18, 0.18, 0.8), STEEL, "building", metal=0.7))
        p.append(prim("sph", (0.0, 0.0, top + 1.75), (0.28, 0.28, 0.28), (0.6, 0.85, 1.0), "building", metal=0.2,
                      smooth=0.95, emit=0.4 + 0.6 * pulse))
    elif defid == "ra2_tesla_coil":
        p.append(prim("cyl", (0.0, 0.0, top + 0.7), (0.18, 0.0, 0.7), DARK, "building", metal=0.8))
        p.append(prim("sph", (0.0, 0.0, top + 1.55), (0.3, 0.3, 0.22), (0.45, 0.75, 1.0), "building", metal=0.6,
                      emit=0.4 + 0.6 * pulse))
    elif defid == "ra2_sentry_gun":
        p[1] = prim("cyl", (0.0, 0.0, 0.3), (hx * 0.6, 0.0, 0.22), (0.5, 0.45, 0.4), "building", metal=0.3)
        p[2] = prim("cyl", (0.0, 0.0, 0.55), (hx * 0.62, 0.0, 0.03), base, "building", team=True)
    return p


def sentry_turret_prims(side):
    base = SIDE_BASE.get(side, STEEL)
    return [prim("cyl", (0.0, 0.0, 0.68), (0.24, 0.0, 0.1), base, "turret", team=True, metal=0.5),
            prim("box", (0.0, 0.27, 0.72), (0.04, 0.1, 0.04), DARK, "turret", metal=0.9)]


# ---------------------------------------------------------------- 光线投射

def rotz(v, ang):
    c, s = math.cos(ang), math.sin(ang)
    x, y = v[..., 0], v[..., 1]
    out = v.copy()
    out[..., 0] = x * c - y * s
    out[..., 1] = x * s + y * c
    return out


def render(prims, size, ortho, dir_idx, dirs, frame, frames):
    """返回 (albedo RGBA, normal RGB, mste RGBA) uint8 数组，尺寸 size×size（内部 SS 倍超采样）。"""
    n = size * SS
    f = np.array([0.0, math.cos(PITCH), -math.sin(PITCH)])
    r = np.array([1.0, 0.0, 0.0])
    u = np.array([0.0, math.sin(PITCH), math.cos(PITCH)])
    js, is_ = np.meshgrid(np.arange(n), np.arange(n))
    x = ((js + 0.5) / n - 0.5) * ortho
    y = (0.5 - (is_ + 0.5) / n) * ortho
    o = x[..., None] * r + y[..., None] * u - 50.0 * f + np.array([0.0, 0.0, 0.35 * ortho * 0.0])
    angle = 2.0 * math.pi * dir_idx / max(1, dirs)
    # 世界 -> 模型：模型绕 z 顺时针旋转 angle，因此射线绕 z 逆向（+angle）旋转
    om = rotz(o, angle)
    dm = rotz(f[None, :], angle)[0]
    tbest = np.full((n, n), np.inf)
    nbest = np.zeros((n, n, 3))
    pid = np.full((n, n), -1, int)
    hitm = np.zeros((n, n, 3))
    for k, p in enumerate(prims):
        t, nm = intersect(p, om, dm)
        better = t < tbest
        tbest = np.where(better, t, tbest)
        nbest = np.where(better[..., None], nm, nbest)
        pid = np.where(better, k, pid)
    hit = np.isfinite(tbest)
    hitm = om + tbest[..., None] * dm
    hitm = np.where(hit[..., None], hitm, 0.0)
    # 法线：模型 -> 世界（-angle），再投到视空间
    nw = rotz(nbest, -angle)
    nv = np.stack([nw @ r, nw @ u, -(nw @ f)], axis=-1)
    alb = np.zeros((n, n, 4))
    mst = np.zeros((n, n, 4))
    for k, p in enumerate(prims):
        m = pid == k
        if not m.any():
            continue
        col = np.broadcast_to(p["color"], (n, n, 3)).copy()
        if p["striped"]:
            stripe = (np.floor(hitm[..., 1] * 7.0 + frame * 0.5) % 2) == 0
            col = np.where(stripe[..., None], col * 0.55, col)
        # 轻微面板描边：法线朝上的面稍亮，侧面稍暗（非烘焙光照，仅提升材质可读性）
        col = col * (0.92 + 0.08 * np.clip(nbest[..., 2], 0, 1))[..., None]
        alb[m, :3] = col[m]
        alb[m, 3] = 1.0
        mst[m, 0] = p["metal"]
        mst[m, 1] = p["smooth"]
        mst[m, 2] = 1.0 if p["team"] else 0.0
        mst[m, 3] = p["emit"]
    nv = np.where(hit[..., None], nv, np.array([0.0, 0.0, 1.0]))
    nrm = np.clip(nv * 0.5 + 0.5, 0, 1)
    def down(a, mode):
        img = Image.fromarray(np.clip(a * 255.0 + 0.5, 0, 255).astype(np.uint8), mode)
        return img.resize((size, size), Image.Resampling.LANCZOS if mode == "RGBA" else Image.Resampling.BILINEAR)
    a_img = down(alb, "RGBA")
    n_img = down(nrm, "RGB")
    m_img = down(mst, "RGBA")
    # MSTE.A = 自发光；背景保持 alpha=1（与 atlas_packer 底色约定一致，非颜色通道不参与透明裁切）
    m_arr = np.asarray(m_img).copy()
    m_arr[..., 3] = np.maximum(m_arr[..., 3], 1)
    m_img = Image.fromarray(m_arr, "RGBA")
    return a_img, n_img, m_img


def tight_bbox(frames, alpha_thresh=8, margin=2):
    """所有帧并集的非对称紧致包围盒（像素，x0,y0,x1,y1）。枢轴（地面原点）固定在帧中心，由 pivotShift 补偿。"""
    w, h = frames[0].size
    x0, y0, x1, y1 = w, h, 0, 0
    for img in frames:
        a = np.asarray(img)[:, :, 3]
        ys, xs = np.where(a > alpha_thresh)
        if xs.size == 0:
            continue
        x0, y0 = min(x0, int(xs.min())), min(y0, int(ys.min()))
        x1, y1 = max(x1, int(xs.max()) + 1), max(y1, int(ys.max()) + 1)
    if x1 <= x0 or y1 <= y0:
        return (0, 0, w, h)
    return (max(0, x0 - margin), max(0, y0 - margin), min(w, x1 + margin), min(h, y1 + margin))


def intersect(p, o, d):
    c, h = p["c"], p["h"]
    n = o.shape[:2]
    oc = o - c
    if p["kind"] == "box":
        with np.errstate(divide="ignore", invalid="ignore"):
            inv = np.where(np.abs(d) > 1e-12, 1.0 / d, 1e12)
            t1 = (-h - oc) * inv
            t2 = (h - oc) * inv
        tmin = np.minimum(t1, t2)
        tmax = np.maximum(t1, t2)
        tn = tmin.max(axis=-1)
        tf = tmax.min(axis=-1)
        ok = (tn <= tf) & (tf > 0)
        ax = tmin.argmax(axis=-1)
        nm = np.zeros(n + (3,))
        for a in range(3):
            sel = ax == a
            nm[..., a] = np.where(sel, -np.sign(d[a]) if abs(d[a]) > 1e-12 else 1.0, 0.0)
        return np.where(ok, tn, np.inf), nm
    if p["kind"] == "cyl":
        rad, hz = h[0], h[2]
        a = d[0] ** 2 + d[1] ** 2
        b = 2.0 * (oc[..., 0] * d[0] + oc[..., 1] * d[1])
        cc = oc[..., 0] ** 2 + oc[..., 1] ** 2 - rad * rad
        disc = b * b - 4 * a * cc
        t_side = np.full(n, np.inf)
        if a > 1e-12:
            sq = np.sqrt(np.maximum(disc, 0))
            t0 = (-b - sq) / (2 * a)
            z0 = oc[..., 2] + t0 * d[2]
            okside = (disc >= 0) & (np.abs(z0) <= hz) & (t0 > 0)
            t_side = np.where(okside, t0, np.inf)
        t_cap = np.full(n, np.inf)
        if abs(d[2]) > 1e-12:
            for zc in (hz, -hz):
                tc = (zc - oc[..., 2]) / d[2]
                px = oc[..., 0] + tc * d[0]
                py = oc[..., 1] + tc * d[1]
                okc = (px * px + py * py <= rad * rad) & (tc > 0)
                t_cap = np.where(okc & (tc < t_cap), tc, t_cap)
        t = np.minimum(t_side, t_cap)
        hp = oc + t[..., None] * d
        side = t_side <= t_cap
        nm = np.zeros(n + (3,))
        lr = np.sqrt(hp[..., 0] ** 2 + hp[..., 1] ** 2) + 1e-9
        nm[..., 0] = np.where(side, hp[..., 0] / lr, 0.0)
        nm[..., 1] = np.where(side, hp[..., 1] / lr, 0.0)
        nm[..., 2] = np.where(side, 0.0, np.sign(hp[..., 2]))
        return np.where(np.isfinite(t), t, np.inf), nm
    # 椭球
    s = h
    oo = oc / s
    dd = d / s
    a = dd @ dd
    b = 2.0 * (oo @ dd)
    cc = (oo * oo).sum(-1) - 1.0
    disc = b * b - 4 * a * cc
    sq = np.sqrt(np.maximum(disc, 0))
    t0 = (-b - sq) / (2 * a)
    ok = (disc >= 0) & (t0 > 0)
    hp = oc + t0[..., None] * d
    nm = hp / (s * s)
    nm = nm / (np.linalg.norm(nm, axis=-1, keepdims=True) + 1e-9)
    return np.where(ok, t0, np.inf), nm


# ---------------------------------------------------------------- 生成与打包

def primary_anim(asset, part):
    names = [a["name"] for a in part["anims"]]
    if asset["kind"] == "infantry":
        want = "fly" if "fly" in names else "walk"
    elif part["part"] == "hull":
        want = "move"
    else:
        want = "idle"
    return next(a for a in part["anims"] if a["name"] == want)


def build_prims(asset, part_name, frame, frames):
    did, side, kind = asset["defId"], asset["side"], asset["kind"]
    if kind == "infantry":
        return infantry_prims(did, side, frame, frames)
    if kind == "vehicle":
        return vehicle_prims(did, side, frame, frames)
    if part_name == "turret":
        return building_prims(did, side, asset["footprint"], 0, 1) + sentry_turret_prims(side)
    return building_prims(did, side, asset["footprint"], frame, frames)


def generate_asset(asset, out_root: Path, scale: float = 1.0):
    did = asset["defId"]
    out_dir = out_root / did
    parts = asset["parts"]
    hull_part = parts[0]
    with tempfile.TemporaryDirectory(prefix=f"gf_{did}_") as tmp:
        tmp = Path(tmp)
        rendered = {}
        for part in parts:
            anim = primary_anim(asset, part)
            size = max(32, int(part["frameSize"] * scale))
            ortho = float(hull_part["orthoScale"])  # 炮塔与车身共用相机，保证裁切一致
            pdir = tmp / part["part"]
            pdir.mkdir()
            part_albedo = []
            for f in range(anim["frames"]):
                prims = build_prims(asset, part["part"], f, anim["frames"])
                mine = [p for p in prims if p["part"] == part["part"]]
                for d in range(part["dirs"]):
                    a, nimg, m = render(mine, size, ortho, d, part["dirs"], f, anim["frames"])
                    a.save(pdir / atlas_packer.sequence_frame_name("albedo", anim["name"], d, f))
                    nimg.save(pdir / atlas_packer.sequence_frame_name("normal", anim["name"], d, f))
                    m.save(pdir / atlas_packer.sequence_frame_name("mste", anim["name"], d, f))
                    part_albedo.append(a)
            rendered[part["part"]] = (anim, size, pdir, tight_bbox(part_albedo))
        metas = {}
        ortho = float(hull_part["orthoScale"])
        for part in parts:
            anim, size, pdir, bbox = rendered[part["part"]]
            meta = atlas_packer.pack_sequence_atlas(
                pdir, out_dir, did, part["part"], anim["name"], part["dirs"], anim["frames"],
                cell_size=size, bbox=bbox)
            meta["fps"] = anim["fps"]
            k = ortho / float(size) * WORLD_UNITS_PER_METER  # 像素 -> 世界单位
            c = size * 0.5
            meta["worldSize"] = [round((bbox[2] - bbox[0]) * k, 3), round((bbox[3] - bbox[1]) * k, 3)]
            # 精灵平面内把地面枢轴（帧中心）对齐到单位原点所需的四边形中心偏移（x 右, y 上）
            meta["pivotShift"] = [round(((bbox[0] + bbox[2]) * 0.5 - c) * k, 3),
                                  round((c - (bbox[1] + bbox[3]) * 0.5) * k, 3)]
            metas[part["part"]] = meta
    hull_ws = metas[hull_part["part"]]["worldSize"]
    return {"defId": did, "worldSize": hull_ws, "parts": metas}


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--out", type=Path, default=ROOT / "Assets/Art/Units/HD2D_RA2")
    ap.add_argument("--only", default="", help="逗号分隔的 defId 子集")
    ap.add_argument("--scale", type=float, default=1.0, help="单帧尺寸缩放（冒烟用）")
    ap.add_argument("--report", type=Path, default=None, help="写出生成报告 JSON（世界尺寸、图集布局）")
    args = ap.parse_args(argv)
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    only = {s for s in args.only.split(",") if s}
    report = []
    for asset in manifest["assets"]:
        if only and asset["defId"] not in only:
            continue
        info = generate_asset(asset, args.out, args.scale)
        report.append(info)
        parts = ", ".join(f"{k}:{v['anim']} {v['directions']}x{v['frames']} {v['atlasWidth']}x{v['atlasHeight']}"
                          for k, v in info["parts"].items())
        print(f"[GF RA2 Sprites] {info['defId']}: {parts} world={info['worldSize']}")
    if args.report:
        args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[GF RA2 Sprites] 完成 {len(report)} 个定义 -> {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
