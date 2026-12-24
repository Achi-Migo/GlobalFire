#!/usr/bin/env python3
"""GlobalFire 经典侧边栏 / HUD 皮肤贴图生成器（原创程序化美术）。

全部贴图由本脚本以 numpy 高度场 + 布林-冯光照程序化生成（左上主光，与单位烘焙光向一致），
另以 Poly Haven CC0「metal_plate_02」(art/materials/cc0/worn_steel) 的明度高频细节作为磨损/污渍层。
不使用、不描摹任何红警 2 / Westwood / EA 原版 UI 素材、字体或标志。

输出：Assets/Art/UI/Resources/HudSkin/*.png（2 的幂尺寸，2x 超采样后缩小，运行时以 9 宫格 Sprite 使用，
pixelsPerUnitMultiplier=2）。同一种子重复运行输出逐字节一致。

用法：python3 -B tools/art/ui/gen_hud_skin.py [--out DIR] [--preview PNG]
"""
from __future__ import annotations

import argparse
import json
import math
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[3]
OUT = ROOT / "Assets/Art/UI/Resources/HudSkin"
CC0_GRIME = ROOT / "art/materials/cc0/worn_steel/worn_steel_color_1k.jpg"
SEED = 20261224
SS = 2  # 超采样倍数

LIGHT = np.array([-0.55, -0.75, 1.0]); LIGHT /= np.linalg.norm(LIGHT)
HALF = LIGHT + np.array([0.0, 0.0, 1.0]); HALF /= np.linalg.norm(HALF)


# ----------------------------------------------------------------------------- 基础工具
def grid(w, h):
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float64)
    return xx + 0.5, yy + 0.5


def rrect(w, h, x0, y0, x1, y1, r):
    """圆角矩形有符号距离（内部为负），像素坐标。"""
    xx, yy = grid(w, h)
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    hx, hy = (x1 - x0) / 2 - r, (y1 - y0) / 2 - r
    qx, qy = np.abs(xx - cx) - hx, np.abs(yy - cy) - hy
    return np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r


def circle(w, h, cx, cy, r):
    xx, yy = grid(w, h)
    return np.hypot(xx - cx, yy - cy) - r


def plateau(d, bevel, power=1.0):
    """距离场 -> 倒角平台高度（0 外 ~ 1 内），线性倒角模拟机加工斜面。"""
    return np.clip(-d / bevel, 0.0, 1.0) ** power


def cover(d, aa=1.0):
    return np.clip(0.5 - d / aa, 0.0, 1.0)


def gblur(a, sx, sy=None, wrap=False):
    """可分离高斯模糊；wrap=True 时为循环卷积（无缝贴图）。"""
    sy = sx if sy is None else sy
    out = a.astype(np.float64)
    for axis, s in ((1, sx), (0, sy)):
        if s <= 0:
            continue
        rad = max(1, int(s * 3))
        k = np.exp(-0.5 * (np.arange(-rad, rad + 1) / s) ** 2)
        k /= k.sum()
        if wrap:
            acc = np.zeros_like(out)
            for i, kv in enumerate(k):
                acc += kv * np.roll(out, i - rad, axis=axis)
            out = acc
        else:
            pad = [(0, 0), (0, 0)] + [(0, 0)] * (out.ndim - 2)
            pad[axis] = (rad, rad)
            p = np.pad(out, pad, mode="edge")
            acc = np.zeros_like(out)
            n = out.shape[axis]
            for i, kv in enumerate(k):
                sl = [slice(None)] * out.ndim
                sl[axis] = slice(i, i + n)
                acc += kv * p[tuple(sl)]
            out = acc
    return out


def shade(height, scale=1.0, rough=24.0, spec=0.55):
    """高度场 -> (漫反射, 高光)。"""
    gy, gx = np.gradient(height * scale)
    n = np.dstack([-gx, -gy, np.ones_like(gx)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    diff = np.clip(n @ LIGHT, 0, 1)
    sp = np.clip(n @ HALF, 0, 1) ** rough * spec
    return diff, sp


def to_img(rgb, alpha=None):
    rgb = np.clip(rgb, 0, 1)
    if alpha is None:
        alpha = np.ones(rgb.shape[:2])
    arr = np.dstack([rgb, np.clip(alpha, 0, 1)[..., None]])
    return Image.fromarray((arr * 255 + 0.5).astype(np.uint8), "RGBA")


def down(img, w, h):
    # 预乘 alpha 下采样，避免透明边缘发黑
    a = np.asarray(img).astype(np.float64) / 255.0
    a[..., :3] *= a[..., 3:4]
    im = Image.fromarray((a * 255 + 0.5).astype(np.uint8), "RGBA").resize((w, h), Image.LANCZOS)
    b = np.asarray(im).astype(np.float64) / 255.0
    al = b[..., 3:4]
    b[..., :3] = np.where(al > 1e-4, b[..., :3] / np.maximum(al, 1e-4), 0)
    return Image.fromarray((np.clip(b, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA")


_GRIME = None


def grime_tile():
    """Poly Haven CC0 metal_plate_02 明度高频（贴图本身可平铺），归一到 [-1,1]。"""
    global _GRIME
    if _GRIME is None:
        g = np.asarray(Image.open(CC0_GRIME).convert("L").resize((512, 512), Image.LANCZOS)).astype(np.float64) / 255
        hp = g - gblur(g, 10, wrap=True)
        _GRIME = np.clip(hp / (hp.std() * 3 + 1e-6), -1, 1)
    return _GRIME


def grime(w, h, ox=0, oy=0):
    t = grime_tile()
    ys = (np.arange(h) + oy) % t.shape[0]
    xs = (np.arange(w) + ox) % t.shape[1]
    return t[np.ix_(ys, xs)]


def brushed(w, h, rng, wrap=False, streak=26.0):
    n = rng.normal(size=(h, w))
    b = gblur(n, streak, 0.45, wrap=wrap)
    b /= b.std() + 1e-9
    c = gblur(rng.normal(size=(h, w)), streak * 3, 2.5, wrap=wrap)
    c /= c.std() + 1e-9
    return b * 0.75 + c * 0.35


STEEL = np.array([0.60, 0.64, 0.69])
STEEL_DARK = np.array([0.30, 0.33, 0.37])
NAVY = np.array([0.02, 0.06, 0.16])
BLUE = np.array([0.22, 0.62, 1.00])
CYAN = np.array([0.45, 0.90, 1.00])


def metal(height, base, rng, w, h, brush=True, bump=1.0, rough=22.0, spec=0.55, grime_amt=0.08, ox=0, oy=0, scale=6.0):
    diff, sp = shade(height * bump, scale=scale, rough=rough, spec=spec)
    tone = np.ones((h, w))
    if brush:
        tone = tone + brushed(w, h, rng) * 0.045
    tone = tone + grime(w, h, ox, oy) * grime_amt
    # 拉丝金属的环境反射：上亮下暗的天空渐变
    _, yy = grid(w, h)
    env = 1.04 - 0.10 * (yy / h)
    lit = 0.38 + 0.80 * diff
    rgb = base[None, None, :] * (tone * env * lit)[..., None] + sp[..., None] * np.array([1.0, 0.98, 0.95])
    return rgb


def scratches(w, h, rng, count, length=(6, 30), alpha=0.18, wrap=False):
    """细划痕：亮线 + 下方暗边。返回加性亮度图。"""
    im = Image.new("F", (w, h), 0.0)
    d = ImageDraw.Draw(im)
    for _ in range(count):
        x, y = rng.uniform(0, w), rng.uniform(0, h)
        ang = rng.normal(0, 0.35) + (math.pi if rng.random() < 0.5 else 0)
        L = rng.uniform(*length)
        x2, y2 = x + math.cos(ang) * L, y + math.sin(ang) * L
        v = rng.uniform(0.4, 1.0) * alpha
        offs = [(0, 0)]
        if wrap:
            offs = [(dx, dy) for dx in (-w, 0, w) for dy in (-h, 0, h)]
        for dx, dy in offs:
            d.line([(x + dx, y + dy), (x2 + dx, y2 + dy)], fill=v, width=1)
            d.line([(x + dx, y + dy + 1), (x2 + dx, y2 + dy + 1)], fill=-v * 0.6, width=1)
    return np.asarray(im, dtype=np.float64)


def glow(mask, sigma, strength):
    return gblur(mask, sigma) * strength


def screw(h_map, cx, cy, r, slot_angle):
    """在高度场上加一个圆头螺钉（带一字槽）。"""
    hgt, wid = h_map.shape
    d = circle(wid, hgt, cx, cy, r)
    dome = np.sqrt(np.clip(1 - ((d + r) / r) ** 2, 0, 1))
    xx, yy = grid(wid, hgt)
    ca, sa = math.cos(slot_angle), math.sin(slot_angle)
    u = (xx - cx) * ca + (yy - cy) * sa
    v = -(xx - cx) * sa + (yy - cy) * ca
    slot = (np.abs(v) < r * 0.16) & (np.abs(u) < r * 0.78)
    cup = np.clip(-d / 1.5, 0, 1)
    h_map += cup * (0.55 + 0.45 * dome) - slot * 0.5 * cup
    return d


# ----------------------------------------------------------------------------- 各部件
def gen_steel_tile(rng):
    """无缝拉丝钢底板（Repeat 平铺），256²。"""
    w = h = 256
    b = brushed(w, h, rng, wrap=True)
    s = scratches(w, h, rng, 140, (8, 46), 0.10, wrap=True)
    g = grime(w, h, 37, 91)
    tone = 1.0 + b * 0.05 + g * 0.07 + s
    _, yy = grid(w, h)
    rgb = STEEL[None, None, :] * 0.86 * tone[..., None]
    return to_img(rgb)


def gen_frame(rng):
    """侧边栏外框（9 宫格，中心透明），256²，边距 40。"""
    S = 256 * SS
    w = h = S
    k = SS
    d_out = rrect(w, h, 1 * k, 1 * k, w - 1 * k, h - 1 * k, 22 * k)
    d_in = rrect(w, h, 22 * k, 22 * k, w - 22 * k, h - 22 * k, 10 * k)
    hgt = plateau(d_out, 7 * k) * 0.7
    # 外框内侧凸起的加强筋
    rib = rrect(w, h, 16 * k, 16 * k, w - 16 * k, h - 16 * k, 14 * k)
    hgt += np.clip(1 - np.abs(rib) / (3.2 * k), 0, 1) * 0.35
    # 内缘向内倒角下沉（显示下方底板）
    hgt *= np.clip(d_in / (6 * k), 0, 1) * 0.6 + 0.4
    alpha = cover(d_out, k) * cover(-d_in + 0.0, k)
    for (cx, cy) in ((10, 10), (246, 10), (10, 246), (246, 246)):
        screw(hgt, cx * k, cy * k, 4.4 * k, rng.uniform(0, math.pi))
    rgb = metal(hgt, STEEL * 1.05, rng, w, h, brush=False, scale=10 * k, rough=30, spec=0.6, grime_amt=0.06)
    rgb *= 1 + scratches(w, h, rng, 60, (6 * k, 24 * k), 0.12)[..., None]
    # 最外圈深色描边
    edge = np.clip(1 - np.abs(d_out + 0.8 * k) / (1.2 * k), 0, 1)
    rgb = rgb * (1 - edge[..., None] * 0.75)
    return down(to_img(rgb, alpha), 256, 256)


def gen_well(rng, variant):
    """凹陷玻璃/CRT 面板（9 宫格，不透明），128²，边距 28。variant: blue | dark | lcd"""
    S = 128 * SS
    w = h = S
    k = SS
    d_out = rrect(w, h, 0, 0, w, h, 14 * k)
    d_lip = rrect(w, h, 3 * k, 3 * k, w - 3 * k, h - 3 * k, 12 * k)
    d_glass = rrect(w, h, 10 * k, 10 * k, w - 10 * k, h - 10 * k, 7 * k)
    hgt = plateau(d_lip, 3 * k) * 0.8 - plateau(d_glass, 4 * k) * 0.9
    rgb = metal(hgt, STEEL * 0.95, rng, w, h, brush=True, scale=9 * k, rough=26, spec=0.5, grime_amt=0.08, ox=13, oy=7)
    _, yy = grid(w, h)
    gmask = cover(d_glass, k)
    if variant == "blue":
        glass = NAVY[None, None, :] * (1.25 - 0.55 * yy[..., None] / h) + np.array([0.0, 0.02, 0.06])
        rim_col, rim_str, rim_sig = BLUE, 1.15, 2.6 * k
    elif variant == "lcd":
        glass = np.array([0.015, 0.035, 0.07])[None, None, :] * (1.2 - 0.4 * yy[..., None] / h)
        rim_col, rim_str, rim_sig = BLUE, 0.85, 2.0 * k
    else:
        glass = np.array([0.05, 0.07, 0.10])[None, None, :] * (1.2 - 0.45 * yy[..., None] / h)
        rim_col, rim_str, rim_sig = np.array([0.25, 0.45, 0.75]), 0.35, 1.6 * k
    # 玻璃内阴影（上沿更深）
    inner = np.clip(1 - (-d_glass) / (6 * k), 0, 1)
    glass = glass * (1 - 0.55 * inner[..., None])
    # 玻璃上半部弱反光
    sheen = np.clip(1 - (yy / h - 0.08) / 0.30, 0, 1) * np.clip((yy / h - 0.06) / 0.05, 0, 1)
    glass = glass + sheen[..., None] * 0.035
    out = rgb * (1 - gmask[..., None]) + glass * gmask[..., None]
    # 电光蓝细边：贴着玻璃边缘
    line = np.clip(1 - np.abs(d_glass + 1.0 * k) / (0.9 * k), 0, 1)
    out += line[..., None] * rim_col * rim_str * 0.9
    out += glow(line, rim_sig, rim_str * 1.4)[..., None] * rim_col * (0.6 + 0.4 * gmask[..., None])
    # 外缘暗线
    edge = np.clip(1 - np.abs(d_out + 0.6 * k) / (1.0 * k), 0, 1)
    out *= 1 - edge[..., None] * 0.7
    return down(to_img(out), 128, 128)


def gen_button(rng, state):
    """厚重金属按键（9 宫格），128x64，边距 (24,20)。state: normal|hover|pressed|disabled"""
    W, H = 128 * SS, 64 * SS
    k = SS
    d = rrect(W, H, 1 * k, 1 * k, W - 1 * k, H - 1 * k, 12 * k)
    d_face = rrect(W, H, 6 * k, 6 * k, W - 6 * k, H - 6 * k, 8 * k)
    pressed = state == "pressed"
    hgt = plateau(d, 5 * k) * 0.6 + plateau(d_face, 2.5 * k) * (0.25 if not pressed else -0.25)
    if pressed:
        hgt = -hgt
    base = STEEL * {"normal": 0.92, "hover": 1.04, "pressed": 0.70, "disabled": 0.52}[state]
    rgb = metal(hgt, base, rng, W, H, brush=True, scale=9 * k, rough=28, spec=0.55 if state != "disabled" else 0.2,
                grime_amt=0.07, ox=51, oy=23)
    if state == "disabled":
        lum = rgb.mean(axis=2, keepdims=True)
        rgb = lum * 0.9 + rgb * 0.1
    edge = np.clip(1 - np.abs(d + 0.7 * k) / (1.1 * k), 0, 1)
    rgb *= 1 - edge[..., None] * 0.8
    if state in ("hover", "pressed"):
        line = np.clip(1 - np.abs(d_face + 0.5 * k) / (0.9 * k), 0, 1)
        col = CYAN if state == "hover" else BLUE
        rgb += line[..., None] * col * 0.75 + glow(line, 2.2 * k, 0.8)[..., None] * col * 0.5
    alpha = cover(d, k)
    return down(to_img(rgb, alpha), 128, 64)


def gen_tab(rng, state):
    """蓝光分类页签（9 宫格），128x64，边距 (20,18)。state: normal|hover|active|disabled"""
    W, H = 128 * SS, 64 * SS
    k = SS
    d = rrect(W, H, 1 * k, 1 * k, W - 1 * k, H - 1 * k, 10 * k)
    d_glass = rrect(W, H, 7 * k, 7 * k, W - 7 * k, H - 7 * k, 5 * k)
    hgt = plateau(d, 4 * k) * 0.7 - plateau(d_glass, 2 * k) * 0.35
    rgb = metal(hgt, STEEL * 0.9, rng, W, H, brush=True, scale=8 * k, rough=26, spec=0.5, grime_amt=0.06, ox=77, oy=5)
    _, yy = grid(W, H)
    t = yy / H
    lvl = {"normal": 0.55, "hover": 0.78, "active": 1.0, "disabled": 0.22}[state]
    glass_top = np.array([0.10, 0.34, 0.78]) * lvl
    glass_bot = np.array([0.02, 0.10, 0.34]) * lvl
    glass = glass_top * (1 - t[..., None]) + glass_bot * t[..., None]
    if state == "active":
        # 中心辉光 + 顶部高光
        xx, _ = grid(W, H)
        c = np.exp(-(((xx - W / 2) / (W * 0.42)) ** 2 + ((yy - H * 0.55) / (H * 0.5)) ** 2))
        glass += c[..., None] * np.array([0.10, 0.45, 0.70])
    if state == "disabled":
        glass = glass.mean(axis=2, keepdims=True) * 0.8 + glass * 0.2
    sheen = np.clip(1 - (t - 0.12) / 0.22, 0, 1) * np.clip((t - 0.1) / 0.04, 0, 1)
    glass += sheen[..., None] * (0.10 if state != "disabled" else 0.03)
    gm = cover(d_glass, k)
    inner = np.clip(1 - (-d_glass) / (3.5 * k), 0, 1)
    glass *= 1 - 0.45 * inner[..., None]
    out = rgb * (1 - gm[..., None]) + glass * gm[..., None]
    line = np.clip(1 - np.abs(d_glass + 0.6 * k) / (0.8 * k), 0, 1)
    rim = {"normal": 0.45, "hover": 0.8, "active": 1.25, "disabled": 0.1}[state]
    col = CYAN if state == "active" else BLUE
    out += line[..., None] * col * rim + glow(line, 2.0 * k, rim)[..., None] * col * 0.45
    edge = np.clip(1 - np.abs(d + 0.7 * k) / (1.1 * k), 0, 1)
    out *= 1 - edge[..., None] * 0.8
    return down(to_img(out, cover(d, k)), 128, 64)


def gen_cameo_bezel(rng, variant):
    """建造格钢框（中心透明，9 宫格），128²，边距 18。variant: normal|armed|ready"""
    S = 128 * SS
    k = SS
    d = rrect(S, S, 1 * k, 1 * k, S - 1 * k, S - 1 * k, 9 * k)
    d_in = rrect(S, S, 9 * k, 9 * k, S - 9 * k, S - 9 * k, 4 * k)
    hgt = plateau(d, 3.5 * k) * 0.8
    hgt *= np.clip(d_in / (4 * k), 0, 1) * 0.7 + 0.3
    for (cx, cy) in ((5.5, 5.5), (122.5, 5.5), (5.5, 122.5), (122.5, 122.5)):
        screw(hgt, cx * k, cy * k, 2.6 * k, rng.uniform(0, math.pi))
    rgb = metal(hgt, STEEL * 0.96, rng, S, S, brush=True, scale=9 * k, rough=28, spec=0.55, grime_amt=0.07, ox=3, oy=61)
    edge = np.clip(1 - np.abs(d + 0.7 * k) / (1.1 * k), 0, 1)
    rgb *= 1 - edge[..., None] * 0.8
    # 内缘深色压线（让 cameo 像嵌进去）
    ie = np.clip(1 - np.abs(d_in - 0.6 * k) / (1.0 * k), 0, 1)
    rgb *= 1 - ie[..., None] * 0.7
    if variant != "normal":
        col = CYAN if variant == "armed" else np.array([1.0, 0.82, 0.30])
        line = np.clip(1 - np.abs(d_in - 2.2 * k) / (1.0 * k), 0, 1)
        rgb += line[..., None] * col * 1.1 + glow(line, 2.0 * k, 0.9)[..., None] * col * 0.6
    alpha = cover(d, k) * cover(-d_in, k)
    # 中心保留极淡 alpha，避免过多纯透明（纹理门禁），不影响观感
    alpha = np.maximum(alpha, (d < 0) * 0.0)
    return down(to_img(rgb, alpha), 128, 128)


def gen_led(rng):
    """电力条 LED 灯格（白色底，运行时按颜色着色），32²，边距 8。"""
    S = 32 * SS
    k = SS
    d = rrect(S, S, 1 * k, 1 * k, S - 1 * k, S - 1 * k, 4 * k)
    d_l = rrect(S, S, 3 * k, 3 * k, S - 3 * k, S - 3 * k, 2.5 * k)
    _, yy = grid(S, S)
    t = yy / S
    body = 0.78 + 0.22 * (1 - t)
    lens = cover(d_l, k)
    rgb = np.ones((S, S, 3)) * (body * (0.55 + 0.45 * lens))[..., None]
    hl = np.clip(1 - (t - 0.14) / 0.16, 0, 1) * np.clip((t - 0.1) / 0.04, 0, 1) * lens
    rgb = rgb * (1 - hl[..., None] * 0.0) + hl[..., None] * 0.0
    edge = np.clip(1 - np.abs(d + 0.6 * k) / (1.0 * k), 0, 1)
    rgb *= 1 - edge[..., None] * 0.65
    a = cover(d, k)
    img = down(to_img(rgb, a), 32, 32)
    return img


def gen_led_gloss():
    """LED 高光覆盖（白色半透明，叠在着色 LED 上），32²，边距 8。"""
    S = 32 * SS
    k = SS
    d_l = rrect(S, S, 3 * k, 3 * k, S - 3 * k, S - 3 * k, 2.5 * k)
    _, yy = grid(S, S)
    t = yy / S
    hl = np.clip(1 - (t - 0.12) / 0.2, 0, 1) * np.clip((t - 0.08) / 0.04, 0, 1) * cover(d_l, k)
    a = 0.06 + hl * 0.45
    return down(to_img(np.ones((S, S, 3)), a), 32, 32)


def gen_white():
    return to_img(np.ones((32, 32, 3)))


def gen_scanlines():
    """CRT 扫描线（Repeat 平铺），8²：明暗写在 RGB，alpha 恒定（透明度由运行时着色控制）。"""
    rgb = np.ones((8, 8, 3))
    rgb[1::2, :, :] = 0.0
    return to_img(rgb)


def gen_hazard():
    """科技锁定斜纹（Repeat 平铺），64²，深色半透明。"""
    S = 64 * SS
    xx, yy = grid(S, S)
    u = ((xx + yy) / (16 * SS)) % 1.0
    stripe = np.clip((np.abs(u - 0.5) - 0.25) * 16 * SS / 2, 0, 1)
    a = np.full((S, S), 0.62)
    rgb = np.ones((S, S, 3)) * np.array([0.02, 0.03, 0.05]) * (1 - stripe[..., None]) + \
        np.array([0.20, 0.17, 0.06]) * stripe[..., None]
    return down(to_img(rgb, a), 64, 64)


def gen_lock(rng):
    """挂锁图标（科技锁定），64²。"""
    S = 64 * SS
    k = SS
    body = rrect(S, S, 18 * k, 30 * k, 46 * k, 52 * k, 4 * k)
    xx, yy = grid(S, S)
    ring = np.hypot(xx - 32 * k, yy - 30 * k)
    shackle = (np.abs(ring - 9 * k) - 2.6 * k)
    shackle = np.where(yy > 30 * k, np.minimum(np.abs(xx - 23 * k), np.abs(xx - 41 * k)) - 2.6 * k, shackle)
    shackle = np.where(yy > 34 * k, 99.0, shackle)
    hgt = plateau(body, 2.5 * k) + plateau(shackle, 1.6 * k) * 0.8
    key = circle(S, S, 32 * k, 39 * k, 3 * k)
    hgt -= cover(key, k) * 0.6
    rgb = metal(hgt, np.array([0.85, 0.80, 0.62]), rng, S, S, brush=False, scale=7 * k, rough=20, spec=0.7, grime_amt=0.04)
    a = np.maximum(cover(body, k), cover(shackle, k))
    # 深色投影底（便于在亮 cameo 上识别，也让透明像素比例低于门禁阈值）
    plate = circle(S, S, 32 * k, 36 * k, 26 * k)
    pa = cover(plate, 3 * k) * 0.55
    rgb = rgb * a[..., None] + np.array([0.02, 0.03, 0.05]) * (1 - a[..., None])
    return down(to_img(rgb, np.maximum(a, pa)), 64, 64)


def gen_screw(rng):
    """独立螺钉贴片，32²（散布在面板接缝处）。"""
    S = 32 * SS
    k = SS
    hgt = np.zeros((S, S))
    d = screw(hgt, 16 * k, 16 * k, 9 * k, rng.uniform(0, math.pi))
    sock = circle(S, S, 16 * k, 16 * k, 11.5 * k)
    rgb = metal(hgt, STEEL * 1.02, rng, S, S, brush=False, scale=6 * k, rough=26, spec=0.7, grime_amt=0.05)
    ring = np.clip(1 - np.abs(sock) / (2.2 * k), 0, 1)
    shadow = np.array([0.05, 0.06, 0.08])
    a = np.maximum(cover(d, k), ring * 0.65)
    rgb = rgb * cover(d, k)[..., None] + shadow * (1 - cover(d, k))[..., None]
    return down(to_img(rgb, a), 32, 32)


def gen_seam(rng):
    """横向面板接缝槽（9 宫格横向拉伸），64x16，边距 (8,0)。"""
    W, H = 64 * SS, 16 * SS
    k = SS
    d = rrect(W, H, 2 * k, 5 * k, W - 2 * k, H - 5 * k, 3 * k)
    hgt = -plateau(d, 2 * k)
    rgb = metal(hgt, STEEL * 0.8, rng, W, H, brush=True, scale=6 * k, rough=26, spec=0.5)
    a = np.clip(cover(d - 2.5 * k, 2 * k) * 1.0, 0.0, 1.0)
    a = np.maximum(a, 0.0)
    rgb *= (1 - 0.5 * cover(d, k))[..., None]
    img = down(to_img(rgb, np.maximum(a, 0.30)), 64, 16)
    arr = np.asarray(img).copy()
    for sl in ((0, slice(None)), (-1, slice(None)), (slice(None), 0), (slice(None), -1)):
        arr[sl[0], sl[1], 3] = 77
    return Image.fromarray(arr, "RGBA")


def gen_vent(rng):
    """散热格栅（Repeat 平铺），64²：横向长孔 + 孔内暗部 + 孔上沿高光。"""
    S = 64 * SS
    k = SS
    xx, yy = grid(S, S)
    hgt = np.zeros((S, S))
    # 交错圆孔冲孔板（行距 8、列距 8，奇数行错半格；64 可整除，无缝）
    for row in range(9):
        cy = row * 8 * k
        off = 4 * k if row % 2 else 0
        for col in range(-1, 10):
            cx = col * 8 * k + off
            d = circle(S, S, cx, cy, 2.5 * k)
            hgt = np.minimum(hgt, -plateau(d, 0.9 * k))
    rgb = metal(hgt, STEEL * 0.42, rng, S, S, brush=True, scale=4 * k, rough=24, spec=0.30, grime_amt=0.05, ox=300, oy=40)
    hole = np.clip(-hgt, 0, 1)
    rgb = rgb * (1 - 0.9 * hole[..., None]) + np.array([0.005, 0.01, 0.025]) * hole[..., None]
    return down(to_img(rgb), 64, 64)


def gen_marquee():
    """框选框（9 宫格，角括号 + 细边，中心极淡填充），64²，边距 16。"""
    S = 64 * SS
    k = SS
    xx, yy = grid(S, S)
    a = np.full((S, S), 0.10)
    # 外 1px 均匀细边
    d = rrect(S, S, 1 * k, 1 * k, S - 1 * k, S - 1 * k, 2 * k)
    thin = np.clip(1 - np.abs(d + 0.8 * k) / (0.8 * k), 0, 1)
    a = np.maximum(a, thin * 0.55)
    # 四角加粗括号
    L = 14 * k
    th = 2.2 * k
    corner = np.zeros((S, S))
    for cx in (0, 1):
        for cy in (0, 1):
            xd = xx if cx == 0 else S - xx
            yd = yy if cy == 0 else S - yy
            arm = ((xd < L) & (yd > 1 * k) & (yd < 1 * k + th)) | ((yd < L) & (xd > 1 * k) & (xd < 1 * k + th))
            corner = np.maximum(corner, arm.astype(float))
    a = np.maximum(a, corner)
    rgb = np.ones((S, S, 3)) * np.array([0.80, 1.0, 0.95])
    img = down(to_img(rgb, a), 64, 64)
    arr = np.asarray(img).copy()
    # 最外 1px 统一 alpha，避免纹理门禁的边缘抖动误报
    for sl in ((0, slice(None)), (-1, slice(None)), (slice(None), 0), (slice(None), -1)):
        arr[sl[0], sl[1], 3] = 120
    return Image.fromarray(arr, "RGBA")


def gen_nameplate(rng):
    """小铭牌（资金栏上方标题条），128x32，边距 (16,10)。"""
    W, H = 128 * SS, 32 * SS
    k = SS
    d = rrect(W, H, 1 * k, 1 * k, W - 1 * k, H - 1 * k, 6 * k)
    hgt = plateau(d, 3 * k) * 0.7
    for cx in (8, 120):
        screw(hgt, cx * k, 16 * k, 3.2 * k, rng.uniform(0, math.pi))
    rgb = metal(hgt, STEEL * 0.78, rng, W, H, brush=True, scale=8 * k, rough=26, spec=0.5, grime_amt=0.08, ox=11, oy=200)
    edge = np.clip(1 - np.abs(d + 0.7 * k) / (1.1 * k), 0, 1)
    rgb *= 1 - edge[..., None] * 0.8
    return down(to_img(rgb, cover(d, k)), 128, 32)


# Sprite 9 宫格边距（像素，左 下 右 上；与 Unity Sprite.border 顺序一致）。运行时由 HudSkin.cs 读取同名常量。
BORDERS = {
    "frame_outer": (32, 32, 32, 32),
    "well_blue": (28, 28, 28, 28),
    "well_dark": (28, 28, 28, 28),
    "well_lcd": (28, 28, 28, 28),
    "btn_normal": (24, 20, 24, 20), "btn_hover": (24, 20, 24, 20),
    "btn_pressed": (24, 20, 24, 20), "btn_disabled": (24, 20, 24, 20),
    "tab_normal": (20, 18, 20, 18), "tab_hover": (20, 18, 20, 18),
    "tab_active": (20, 18, 20, 18), "tab_disabled": (20, 18, 20, 18),
    "cameo_bezel": (18, 18, 18, 18), "cameo_bezel_armed": (18, 18, 18, 18), "cameo_bezel_ready": (18, 18, 18, 18),
    "led": (8, 8, 8, 8), "led_gloss": (8, 8, 8, 8),
    "seam": (8, 0, 8, 0),
    "marquee": (16, 16, 16, 16),
    "nameplate": (16, 10, 16, 10),
}


def build():
    rng = np.random.default_rng(SEED)
    out = {}
    out["steel_tile"] = gen_steel_tile(rng)
    out["frame_outer"] = gen_frame(rng)
    for v in ("blue", "dark", "lcd"):
        out[f"well_{v}"] = gen_well(rng, v)
    for s in ("normal", "hover", "pressed", "disabled"):
        out[f"btn_{s}"] = gen_button(rng, s)
    for s in ("normal", "hover", "active", "disabled"):
        out[f"tab_{s}"] = gen_tab(rng, s)
    out["cameo_bezel"] = gen_cameo_bezel(rng, "normal")
    out["cameo_bezel_armed"] = gen_cameo_bezel(rng, "armed")
    out["cameo_bezel_ready"] = gen_cameo_bezel(rng, "ready")
    out["led"] = gen_led(rng)
    out["led_gloss"] = gen_led_gloss()
    out["white"] = gen_white()
    out["scanlines"] = gen_scanlines()
    out["hazard"] = gen_hazard()
    out["lock"] = gen_lock(rng)
    out["screw"] = gen_screw(rng)
    out["seam"] = gen_seam(rng)
    out["marquee"] = gen_marquee()
    out["nameplate"] = gen_nameplate(rng)
    out["vent"] = gen_vent(rng)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(OUT))
    ap.add_argument("--preview", default="")
    a = ap.parse_args()
    out_dir = Path(a.out)
    out_dir.mkdir(parents=True, exist_ok=True)
    imgs = build()
    for name, img in imgs.items():
        img.save(out_dir / f"hud_{name}.png", optimize=False, compress_level=9)
    if a.preview:
        cols = 6
        cell = 260
        rows = (len(imgs) + cols - 1) // cols
        sheet = Image.new("RGBA", (cols * cell, rows * cell), (40, 44, 50, 255))
        for i, (name, img) in enumerate(imgs.items()):
            im = img if max(img.size) <= 256 else img.resize((256, 256))
            if max(im.size) < 128:
                f = 128 // max(im.size)
                im = im.resize((im.size[0] * f, im.size[1] * f), Image.NEAREST)
            sheet.alpha_composite(im, ((i % cols) * cell + 2, (i // cols) * cell + 2))
        sheet.save(a.preview)
    print(f"wrote {len(imgs)} textures -> {out_dir}")


if __name__ == "__main__":
    main()
