"""Phase A2 红警2式“厚重手绘预渲染”烘焙后处理（纯 numpy/PIL，确定性）。

在 compose_frames 里对每个单帧执行，输入 Blender AOV（albedo / 视空间 normal / gf_ao / alpha / MSTE），输出交付通道：
  1. 体积 AO：gf_ao（0.45 m 环境光遮蔽）压暗凹处、底部和部件夹缝（手绘的“厚重暗部”）。
  2. 手绘主光：按视空间法线加暖色左上主光 + 冷色右下补光的明暗（form shading），强度 FORM。
     主光方向 KEY_VIEW 与游戏里斜视角太阳（CameraProjection.Ra2Dimetric：Euler(48,132,0)，西北高空来光）换算到视空间一致，
     引擎实时光照在同一方向再叠一层，所以两者不会打架，只会加强体积感。
  3. 凹凸线（cavity）：法线散度，凸边提亮、凹缝压暗，模拟手绘描边高光。
  4. 饱和度微增 + 分级（posterize，PALETTE_LEVELS 级）+ 轻度锐化：预渲染精灵那种干脆的色块感。
  5. 深色描边：alpha 外扩 OUTLINE_PX 像素，颜色取邻近像素的暗化色（不是纯黑），保证斜视角小尺寸下轮廓清楚。
  6. MSTE：金属度 / 光滑度按 METAL_SCALE / SMOOTH_SCALE 压低，避免引擎 PBR 把手绘面刷成塑料 CG 高光。
参数集中在 STYLE，改动需同步 docs/art/art-bible.md §5/§6。
"""
from __future__ import annotations

import numpy as np
from PIL import Image, ImageFilter

STYLE = {
    "id": "ra2-painted-a2",
    "AO_STRENGTH": 0.80,      # gf_ao 压暗强度（0 = 不用）
    "AO_GAMMA": 1.35,
    "FORM": 0.90,             # 手绘明暗强度（0 = 关闭，1 = 完全按主光着色）
    "KEY_VIEW": (-0.67, 0.63, 0.40),   # 视空间：x 右，y 上，z 朝向观察者
    "KEY_COLOR": (1.06, 1.00, 0.88),
    "FILL_VIEW": (0.75, -0.10, 0.65),
    "FILL_COLOR": (0.70, 0.80, 1.00),
    "FILL": 0.16,
    "AMBIENT": 0.32,
    "CAVITY": 1.6,
    "SATURATION": 1.18,
    "PALETTE_LEVELS": 28,
    "SHARPEN": (1.0, 110, 1),  # UnsharpMask(radius, percent, threshold)
    "OUTLINE_PX_PER_40PXM": 1,  # 描边宽度 = round(烘焙密度 px/m / 40)，至少 1
    "OUTLINE_DARKEN": 0.28,
    "METAL_SCALE": 0.45,
    "SMOOTH_SCALE": 0.62,
}


# Phase A3：AI 图生3D 母版（TRELLIS 贴图里已经带了概念图的手绘明暗与笔触），只做轻量后处理：
# 弱化主光/缝隙/锐化与色阶（避免把 AI 贴图噪点放大成白斑），保留 AO、描边和金属/光滑度压低。
STYLE_AI3D = dict(STYLE, id="ai3d-light-a3", AO_STRENGTH=0.55, FORM=0.35, CAVITY=0.5, SATURATION=1.08,
                  PALETTE_LEVELS=0, SHARPEN=(1.0, 50, 2))
STYLES = {STYLE["id"]: STYLE, "a2": STYLE, STYLE_AI3D["id"]: STYLE_AI3D, "ai3d": STYLE_AI3D}


def _srgb2lin(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def _lin2srgb(c):
    c = np.clip(c, 0.0, 1.0)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def _norm(v):
    v = np.asarray(v, np.float32)
    return v / np.linalg.norm(v)


def _shade(n, st):
    key = _norm(st["KEY_VIEW"])
    fill = _norm(st["FILL_VIEW"])
    kc = np.asarray(st["KEY_COLOR"], np.float32)
    fc = np.asarray(st["FILL_COLOR"], np.float32)
    ndl = np.clip((n * key).sum(-1, keepdims=True), 0, 1)
    ndf = np.clip((n * fill).sum(-1, keepdims=True), 0, 1)
    sky = 0.85 + 0.15 * np.clip(n[..., 1:2], -1, 1)
    s = st["AMBIENT"] * sky + (1 - st["AMBIENT"]) * ndl * kc + st["FILL"] * ndf * fc
    # 归一：斜视角下水平顶面（视空间法线 (0, cos30, sin30)）= 1.08，侧面/背光面依次变暗
    top = np.array([0.0, 0.866, 0.5], np.float32)
    s0 = (st["AMBIENT"] * (0.85 + 0.15 * 0.866) + (1 - st["AMBIENT"]) * max(0.0, float(key @ top))
          + st["FILL"] * max(0.0, float(fill @ top)))
    return s / s0 * 1.08


def _dilate(mask, r):
    out = mask.copy()
    for _ in range(r):
        m = out
        g = m.copy()
        g[1:, :] |= m[:-1, :]
        g[:-1, :] |= m[1:, :]
        g[:, 1:] |= m[:, :-1]
        g[:, :-1] |= m[:, 1:]
        out = g
    return out


def _neighbor_mean(rgb, solid, r):
    """描边颜色：邻近实心像素颜色的均值（逐步扩散）。"""
    acc = rgb * solid[..., None]
    cnt = solid.astype(np.float32)
    for _ in range(r + 1):
        a2 = acc.copy(); c2 = cnt.copy()
        for sl_d, sl_s in (((slice(1, None), slice(None)), (slice(None, -1), slice(None))),
                           ((slice(None, -1), slice(None)), (slice(1, None), slice(None))),
                           ((slice(None), slice(1, None)), (slice(None), slice(None, -1))),
                           ((slice(None), slice(None, -1)), (slice(None), slice(1, None)))):
            a2[sl_d] += acc[sl_s]
            c2[sl_d] += cnt[sl_s]
        acc, cnt = a2, c2
    return acc / np.maximum(cnt, 1e-4)[..., None]


def paint(alb, nrm, ao, alpha, mste, px_per_m, st=STYLE):
    """alb RGBA uint8（直通 alpha）、nrm RGB uint8、ao L uint8 或 None、alpha L uint8、mste RGBA uint8。
    返回 (alb, nrm, mste)，同尺寸 uint8。"""
    a = alpha.astype(np.float32) / 255.0
    solid = alpha >= 128
    rgb = _srgb2lin(alb[..., :3].astype(np.float32) / 255.0)
    n = nrm.astype(np.float32) / 255.0 * 2.0 - 1.0
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-4)
    # 1) 体积 AO
    if ao is not None and st["AO_STRENGTH"] > 0 and ao[solid].size and ao[solid].mean() > 8:
        o = np.clip(ao.astype(np.float32) / 255.0, 0, 1) ** st["AO_GAMMA"]
        rgb *= (1 - st["AO_STRENGTH"] * (1 - o))[..., None]
    # 2) 手绘主光
    if st["FORM"] > 0:
        rgb *= 1 + st["FORM"] * (_shade(n, st) - 1)
    # 3) cavity：法线散度（图像 y 向下，法线 y 向上）
    if st["CAVITY"] > 0:
        nx, ny = n[..., 0], n[..., 1]
        div = np.zeros_like(nx)
        div[:, 1:-1] += (nx[:, 2:] - nx[:, :-2]) * 0.5
        div[1:-1, :] += (ny[:-2, :] - ny[2:, :]) * 0.5
        div *= solid
        cav = np.clip(div * 2.2, -1, 1)
        rgb *= (1 + st["CAVITY"] * 0.35 * cav)[..., None]
    out = _lin2srgb(rgb)
    # 4) 饱和度 + 分级
    lum = (out * np.array([0.299, 0.587, 0.114], np.float32)).sum(-1, keepdims=True)
    out = np.clip(lum + (out - lum) * st["SATURATION"], 0, 1)
    lv = st["PALETTE_LEVELS"]
    if lv:
        out = np.round(out * (lv - 1)) / (lv - 1)
    o8 = (out * 255 + 0.5).astype(np.uint8)
    if st["SHARPEN"]:
        r_, p_, t_ = st["SHARPEN"]
        # 只在实心区域锐化（背景先用邻近色填充，避免描边被锐化成光晕）
        fillc = _neighbor_mean(o8.astype(np.float32), solid, 2)
        base = np.where(solid[..., None], o8.astype(np.float32), fillc)
        sh = np.asarray(Image.fromarray(np.clip(base, 0, 255).astype(np.uint8), "RGB").filter(
            ImageFilter.UnsharpMask(radius=r_, percent=p_, threshold=t_)))
        o8 = np.where(solid[..., None], sh, o8)
    # 5) 描边
    w = max(1, int(round(px_per_m / 40.0 * st["OUTLINE_PX_PER_40PXM"])))
    ring = _dilate(solid, w) & ~solid
    res_alb = np.zeros_like(alb)
    res_alb[..., :3] = np.where(solid[..., None], o8, 0)
    res_alb[..., 3] = np.where(solid, 255, 0)
    if ring.any():
        near = _neighbor_mean(o8.astype(np.float32), solid, w)
        oc = np.clip(near * st["OUTLINE_DARKEN"], 0, 255).astype(np.uint8)
        res_alb[ring, :3] = oc[ring]
        res_alb[ring, 3] = 255
    # 抗锯齿：保留 Blender 的软边信息给实心外缘（描边外再留一圈半透明，减轻锯齿）
    soft = _dilate(solid | ring, 1) & ~(solid | ring)
    if soft.any():
        near = _neighbor_mean(res_alb[..., :3].astype(np.float32), solid | ring, 1)
        res_alb[soft, :3] = np.clip(near[soft], 0, 255).astype(np.uint8)
        res_alb[soft, 3] = 96
    keep = solid | ring | soft
    res_n = nrm.copy()
    res_n[~solid] = (128, 128, 255)
    res_m = mste.copy()
    res_m[..., 0] = (res_m[..., 0].astype(np.float32) * st["METAL_SCALE"]).astype(np.uint8)
    res_m[..., 1] = (res_m[..., 1].astype(np.float32) * st["SMOOTH_SCALE"]).astype(np.uint8)
    res_m[~solid] = (0, 0, 0, 1)
    res_alb[~keep] = 0
    return res_alb, res_n, res_m
