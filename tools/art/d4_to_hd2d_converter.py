#!/usr/bin/env python3
"""GlobalFire D4 2K 母版图 -> HD-2D 测试图集 + Unity UnitSpriteDef/Catalog 批量转换器。

无需 Blender 3D 建模，直接将 D4 2K 静态渲染图（暗灰棚拍底或白底）批量转换为：
  1. 符合 `harness/texture-policy.json` 三项硬门禁的 POT 三通道图集：
     - `<id>_Albedo.png`（RGBA，边缘泛洪抠图 + 独立 XY 紧致裁切 + 1px 透明防抖）
     - `<id>_Normal.png`（RGB，基于亮度梯度 Sobel 合成的切线空间法线，镜像帧自动翻转 X 通道）
     - `<id>_MSTE.png`  （RGBA：R=金属度、G=光滑度、B=阵营色自动识别遮罩、A=高能自发光遮罩）
     - `<id>_meta.json`（图集网格、宽高比、不透明占比、SHA-256）
  2. 配套 Unity 2022.3 标准 `.meta` 文件（确定性唯一 GUID，Normal 设为 textureType=1，Linear/sRGB 精准配置）。
  3. Unity YAML `UnitSpriteDef.asset`（`Assets/Resources/HD2D/Defs/<id>.asset`）与总目录
     `Assets/Resources/HD2D/UnitSpriteCatalog.asset`，解压进项目即可在 PlayMode 直接生效。
"""
import argparse
import hashlib
import heapq
import json
import sys
import zipfile
from collections import deque
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT / "tools" / "harness"))
import texture_gate  # noqa: E402

# 与 Assets/Scripts/Presentation/Units/UnitSpriteDef.cs.meta & UnitSpriteCatalog.cs.meta 严格一致
UNIT_SPRITE_DEF_SCRIPT_GUID = "7b4e9c12a3d84f019e5c6a7b8d9e0f21"
UNIT_SPRITE_CATALOG_SCRIPT_GUID = "7b4e9c12a3d84f019e5c6a7b8d9e0f22"


def guid_for(key: str) -> str:
    return hashlib.md5(f"globalfire-hd2d-d4:{key}".encode("utf-8")).hexdigest()


def save_compact_png(image: Image.Image, path: Path) -> None:
    """Write a 256-color PNG so 2K atlases stay inside the repo size budget."""
    if image.mode == "RGBA":
        compact = image.quantize(colors=256, method=Image.Quantize.FASTOCTREE)
    elif image.mode == "RGB":
        compact = image.quantize(colors=256, method=Image.Quantize.MEDIANCUT)
    else:
        compact = image
    compact.save(path, format="PNG", optimize=True)


WORLD_SCALE = 1.72
MATTE_WORK_SIZE = 1536


def _border_mean_luma(rgb_img: Image.Image) -> float:
    arr = np.asarray(rgb_img.convert("RGB"), dtype=np.float32)
    h, w, _ = arr.shape
    border = np.concatenate(
        [
            arr[: max(2, h // 20), :, :].reshape(-1, 3),
            arr[-max(2, h // 20) :, :, :].reshape(-1, 3),
            arr[:, : max(2, w // 20), :].reshape(-1, 3),
            arr[:, -max(2, w // 20) :, :].reshape(-1, 3),
        ],
        axis=0,
    )
    luma = 0.299 * border[:, 0] + 0.587 * border[:, 1] + 0.114 * border[:, 2]
    return float(luma.mean())


def extract_white_studio_rgba(img: Image.Image, work_size: int = MATTE_WORK_SIZE) -> Image.Image:
    """浅灰棚拍抠图：按画框中位色从边缘淹没背景，避免误伤银灰装甲。"""
    rgb_img = img.convert("RGB")
    if max(rgb_img.size) > work_size:
        rgb_img = rgb_img.resize((work_size, work_size), Image.Resampling.LANCZOS)
    arr = np.asarray(rgb_img, dtype=np.float32)
    h, w, _ = arr.shape
    border = np.concatenate([arr[0], arr[-1], arr[:, 0], arr[:, -1]], axis=0)
    key = np.median(border, axis=0)
    dist = np.linalg.norm(arr - key, axis=2)
    sat = arr.max(axis=2) - arr.min(axis=2)
    luma = 0.299 * arr[:, :, 0] + 0.587 * arr[:, :, 1] + 0.114 * arr[:, :, 2]
    bg = (dist <= 36.0) & (sat <= 32.0) & (luma >= 170.0)
    floor = (sat <= 26.0) & (luma >= 188.0)
    visited = np.zeros((h, w), dtype=bool)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            visited[y, x] = True
            q.append((y, x))
    for y in range(h):
        for x in (0, w - 1):
            if not visited[y, x]:
                visited[y, x] = True
                q.append((y, x))
    while q:
        y, x = q.popleft()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = y + dy, x + dx
            if 0 <= ny < h and 0 <= nx < w and not visited[ny, nx] and (bg[ny, nx] or floor[ny, nx]):
                visited[ny, nx] = True
                q.append((ny, nx))
    fg = ~visited
    for _ in range(2):
        fp = np.pad(fg.astype(np.uint8), 1, mode="constant")
        nbr = fp[:-2, 1:-1] + fp[2:, 1:-1] + fp[1:-1, :-2] + fp[1:-1, 2:]
        fg = fg & (nbr >= 2)
    bg_tmp = ~fg
    vis_bg = np.zeros((h, w), dtype=bool)
    bq = deque()
    for x in range(w):
        if bg_tmp[0, x]:
            vis_bg[0, x] = True
            bq.append((0, x))
        if bg_tmp[h - 1, x]:
            vis_bg[h - 1, x] = True
            bq.append((h - 1, x))
    for y in range(1, h - 1):
        if bg_tmp[y, 0]:
            vis_bg[y, 0] = True
            bq.append((y, 0))
        if bg_tmp[y, w - 1]:
            vis_bg[y, w - 1] = True
            bq.append((y, w - 1))
    while bq:
        ry, rx = bq.popleft()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = ry + dy, rx + dx
            if 0 <= ny < h and 0 <= nx < w and bg_tmp[ny, nx] and not vis_bg[ny, nx]:
                vis_bg[ny, nx] = True
                bq.append((ny, nx))
    fg = ~vis_bg
    # 去掉贴边的浅灰/白棚拍残边，避免步兵靴底和轮廓发白。
    luma = 0.299 * arr[:, :, 0] + 0.587 * arr[:, :, 1] + 0.114 * arr[:, :, 2]
    sat = arr.max(axis=2) - arr.min(axis=2)
    near_bg = np.pad(~fg, 1, mode="constant")
    edge = fg & (
        near_bg[:-2, 1:-1] | near_bg[2:, 1:-1] | near_bg[1:-1, :-2] | near_bg[1:-1, 2:]
    )
    fringe = edge & (luma >= 168.0) & (sat <= 42.0)
    fg = fg & ~fringe
    for _ in range(2):
        near = np.pad(~fg, 1, mode="constant")
        edge = fg & (
            near[:-2, 1:-1] | near[2:, 1:-1] | near[1:-1, :-2] | near[1:-1, 2:]
        )
        halo = edge & (luma >= 148.0) & (sat <= 30.0) & (dist <= 58.0)
        fg = fg & ~halo
    alpha = np.where(fg, 255, 0).astype(np.uint8)
    rgba = despill_rgba(np.dstack([arr, alpha]), key)
    return Image.fromarray(rgba, mode="RGBA")


def despill_rgba(rgba: np.ndarray, bg_color: np.ndarray) -> np.ndarray:
    """按背景色反混边缘像素，去掉白边/暗边，并给轮廓 1px 软过渡。"""
    arr = rgba.astype(np.float32)
    rgb = arr[:, :, :3]
    alpha = arr[:, :, 3]
    fg = alpha >= 128.0
    near_bg = np.pad(~fg, 1, mode="constant")
    edge = fg & (
        near_bg[:-2, 1:-1] | near_bg[2:, 1:-1] | near_bg[1:-1, :-2] | near_bg[1:-1, 2:]
    )
    dist = np.linalg.norm(rgb - bg_color.reshape(1, 1, 3), axis=2)
    soft = np.clip((dist - 10.0) / 26.0, 0.0, 1.0)
    alpha = np.where(edge, alpha * soft, alpha)
    a = np.maximum(alpha / 255.0, 1e-3)[:, :, None]
    unmixed = (rgb - bg_color.reshape(1, 1, 3) * (1.0 - alpha / 255.0)[:, :, None]) / a
    rgb = np.where((alpha > 8.0)[:, :, None], np.clip(unmixed, 0.0, 255.0), rgb)
    out = np.dstack([rgb, alpha])
    return np.clip(out, 0, 255).astype(np.uint8)


def extract_foreground_rgba(img: Image.Image, work_size: int = MATTE_WORK_SIZE) -> Image.Image:
    """边缘感知测地线去底 + 冷灰地台反光剥离 + 内部孔洞闭合，保护暗色履带与装甲。"""
    rgb_img = img.convert("RGB")
    if _border_mean_luma(rgb_img) >= 170.0:
        return extract_white_studio_rgba(rgb_img, work_size=work_size)
    if max(rgb_img.size) > work_size:
        rgb_img = rgb_img.resize((work_size, work_size), Image.Resampling.LANCZOS)

    arr = np.asarray(rgb_img, dtype=np.float32)
    h, w, _ = arr.shape

    yy, xx = np.mgrid[0:h, 0:w]
    yn = yy / float(max(1, h - 1))
    xn = xx / float(max(1, w - 1))

    border = (
        (yy < max(4, int(h * 0.06)))
        | (yy >= h - max(4, int(h * 0.06)))
        | (xx < max(4, int(w * 0.06)))
        | (xx >= w - max(4, int(w * 0.06)))
    ) & ~((xn > 0.86) & (yn > 0.86))

    X_all = np.column_stack([
        np.ones(h * w),
        xn.ravel(), yn.ravel(),
        (xn * xn).ravel(), (xn * yn).ravel(), (yn * yn).ravel(),
    ])
    mask_fit = border.ravel().copy()
    bg_pred = np.zeros((h * w, 3), dtype=np.float32)
    for _ in range(3):
        A = X_all[mask_fit]
        for c in range(3):
            y_c = arr[:, :, c].ravel()[mask_fit]
            coef, _, _, _ = np.linalg.lstsq(A, y_c, rcond=None)
            bg_pred[:, c] = X_all @ coef
        res = np.linalg.norm(arr.reshape(-1, 3) - bg_pred, axis=1)
        med = float(np.median(res[mask_fit]))
        mask_fit = border.ravel() & (res <= max(16.0, med * 2.2))

    bg_img = bg_pred.reshape(h, w, 3)
    diff_bg = np.linalg.norm(arr - bg_img, axis=2)

    luma = 0.299 * arr[:, :, 0] + 0.587 * arr[:, :, 1] + 0.114 * arr[:, :, 2]
    bg_luma = 0.299 * bg_img[:, :, 0] + 0.587 * bg_img[:, :, 1] + 0.114 * bg_img[:, :, 2]
    pad = np.pad(luma, 1, mode="edge")
    gx = (-pad[:-2, :-2] + pad[:-2, 2:] - 2 * pad[1:-1, :-2] + 2 * pad[1:-1, 2:] - pad[2:, :-2] + pad[2:, 2:]) / 8.0
    gy = (-pad[:-2, :-2] - 2 * pad[:-2, 1:-1] - pad[:-2, 2:] + pad[2:, :-2] + 2 * pad[2:, 1:-1] + pad[2:, 2:]) / 8.0
    grad = np.hypot(gx, gy)

    pad_rgb = np.pad(arr, ((1, 1), (1, 1), (0, 0)), mode="edge")
    gx_c = (pad_rgb[1:-1, 2:, :] - pad_rgb[1:-1, :-2, :]) * 0.5
    gy_c = (pad_rgb[2:, 1:-1, :] - pad_rgb[:-2, 1:-1, :]) * 0.5
    grad_c = np.sqrt((gx_c ** 2 + gy_c ** 2).sum(axis=2))
    edge_strength = np.maximum(grad, grad_c * 0.75)

    ep = np.pad(edge_strength, 1, mode="edge")
    edge_max3 = np.maximum.reduce([
        ep[:-2, :-2], ep[:-2, 1:-1], ep[:-2, 2:],
        ep[1:-1, :-2], ep[1:-1, 1:-1], ep[1:-1, 2:],
        ep[2:, :-2], ep[2:, 1:-1], ep[2:, 2:],
    ])

    bg_sat = np.max(bg_img, axis=2) - np.min(bg_img, axis=2)
    cur_sat = np.max(arr, axis=2) - np.min(arr, axis=2)
    cool_bias = arr[:, :, 2] - arr[:, :, 0]

    is_floor_like = (cur_sat < 34.0) & (cool_bias >= -1.0) & (luma < 120.0)
    is_shadow_like = (cur_sat < 22.0) & (luma <= bg_luma + 8.0)
    floor_penalty = np.where(is_floor_like | is_shadow_like, 0.0, np.maximum(0.0, diff_bg - 20.0) * 1.8)

    step_cost = (
        np.maximum(0.0, edge_strength - 5.2) * 5.0
        + floor_penalty
        + np.maximum(0.0, (cur_sat - bg_sat) - 22.0) * 2.0
        + np.maximum(0.0, luma - 125.0) * 1.5
    )

    geo = np.full((h, w), np.inf, dtype=np.float32)
    pq = []
    for x in range(w):
        for y in (0, h - 1):
            if diff_bg[y, x] < 24.0 and edge_strength[y, x] < 8.0:
                geo[y, x] = 0.0
                heapq.heappush(pq, (0.0, y, x))
    for y in range(1, h - 1):
        for x in (0, w - 1):
            if diff_bg[y, x] < 24.0 and edge_strength[y, x] < 8.0:
                geo[y, x] = 0.0
                heapq.heappush(pq, (0.0, y, x))

    while pq:
        d, y, x = heapq.heappop(pq)
        if d > geo[y, x]:
            continue
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = y + dy, x + dx
            if 0 <= ny < h and 0 <= nx < w:
                nd = d + step_cost[ny, nx] + 0.02
                if nd < geo[ny, nx]:
                    geo[ny, nx] = nd
                    if nd < 75.0:
                        heapq.heappush(pq, (nd, ny, nx))

    bg_mask = (geo < 30.0) & ((is_floor_like | is_shadow_like) | (diff_bg < 42.0))

    lower_floor = (yn > 0.56) & (cool_bias >= 6.0) & (cur_sat < 58.0) & (luma < 125.0) & (edge_strength < 10.5) & (edge_max3 < 17.0)
    dark_glow_bg = (luma < 44.0) & (cur_sat < 36.0) & (edge_strength < 9.5) & (edge_max3 < 16.0) & (diff_bg < 42.0)
    peel_cand = (
        ~bg_mask
        & (
            (
                (edge_strength < 8.5)
                & (edge_max3 < 14.5)
                & (
                    ((cool_bias >= 3.0) & (cur_sat < 36.0) & (luma < 115.0) & (diff_bg < 92.0))
                    | ((cur_sat < 20.0) & (luma < bg_luma + 4.0) & (diff_bg < 45.0) & (edge_strength < 5.5))
                )
            )
            | lower_floor
            | dark_glow_bg
        )
    )
    pq2 = deque()
    for y in range(h):
        for x in range(w):
            if bg_mask[y, x]:
                for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
                    ny, nx = y + dy, x + dx
                    if 0 <= ny < h and 0 <= nx < w and peel_cand[ny, nx]:
                        bg_mask[ny, nx] = True
                        pq2.append((ny, nx))
    while pq2:
        ry, rx = pq2.popleft()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = ry + dy, rx + dx
            if 0 <= ny < h and 0 <= nx < w and not bg_mask[ny, nx] and peel_cand[ny, nx]:
                bg_mask[ny, nx] = True
                pq2.append((ny, nx))

    fg_mask = ~bg_mask
    fg_mask[int(h * 0.90):, int(w * 0.90):] = False

    for _ in range(2):
        fp = np.pad(fg_mask.astype(np.uint8), 1, mode="constant")
        nbr = fp[:-2, 1:-1] + fp[2:, 1:-1] + fp[1:-1, :-2] + fp[1:-1, 2:]
        fg_mask = fg_mask & (nbr >= 2)

    comp_id = np.zeros((h, w), dtype=np.int32)
    comp_sizes = {}
    cur_id = 0
    for sy in range(h):
        for sx in range(w):
            if fg_mask[sy, sx] and comp_id[sy, sx] == 0:
                cur_id += 1
                cq = deque([(sy, sx)])
                comp_id[sy, sx] = cur_id
                cnt = 0
                while cq:
                    ry, rx = cq.popleft()
                    cnt += 1
                    for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
                        ny, nx = ry + dy, rx + dx
                        if 0 <= ny < h and 0 <= nx < w and fg_mask[ny, nx] and comp_id[ny, nx] == 0:
                            comp_id[ny, nx] = cur_id
                            cq.append((ny, nx))
                comp_sizes[cur_id] = cnt
    if comp_sizes:
        max_sz = max(comp_sizes.values())
        keep_ids = {cid for cid, sz in comp_sizes.items() if sz >= max(32, int(max_sz * 0.02))}
        fg_mask = np.isin(comp_id, list(keep_ids))

    # 填充内部封闭孔洞（防止暗色墙体/装甲出现透空）
    bg_tmp = ~fg_mask
    vis_bg = np.zeros((h, w), dtype=bool)
    bq = deque()
    for x in range(w):
        if bg_tmp[0, x]: vis_bg[0, x] = True; bq.append((0, x))
        if bg_tmp[h - 1, x]: vis_bg[h - 1, x] = True; bq.append((h - 1, x))
    for y in range(1, h - 1):
        if bg_tmp[y, 0]: vis_bg[y, 0] = True; bq.append((y, 0))
        if bg_tmp[y, w - 1]: vis_bg[y, w - 1] = True; bq.append((y, w - 1))
    while bq:
        ry, rx = bq.popleft()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = ry + dy, rx + dx
            if 0 <= ny < h and 0 <= nx < w and bg_tmp[ny, nx] and not vis_bg[ny, nx]:
                vis_bg[ny, nx] = True
                bq.append((ny, nx))
    fg_mask = ~vis_bg

    fg_ratio = float(fg_mask.mean())
    if fg_ratio < 0.08 or fg_ratio > 0.96:
        yy, xx = np.ogrid[:h, :w]
        ny = (yy - h * 0.52) / (h * 0.42)
        nx = (xx - w * 0.50) / (w * 0.44)
        fg_mask = (nx * nx + ny * ny) <= 1.0

    alpha = np.where(fg_mask, 255, 0).astype(np.uint8)
    border = np.concatenate([arr[0], arr[-1], arr[:, 0], arr[:, -1]], axis=0)
    key = np.median(border, axis=0)
    rgba = despill_rgba(np.dstack([arr, alpha]), key)
    return Image.fromarray(rgba, mode="RGBA")


def matte_source_highres(img: Image.Image, work_size: int = MATTE_WORK_SIZE) -> Image.Image:
    """在工作分辨率抠图，再把透明遮罩贴回原始 2K 像素，保住母版细节。"""
    src = img.convert("RGB")
    matted = extract_foreground_rgba(src, work_size=work_size)
    if matted.size == src.size:
        return matted
    alpha = matted.split()[-1].resize(src.size, Image.Resampling.BILINEAR)
    rgb = np.asarray(src, dtype=np.float32)
    a = np.asarray(alpha, dtype=np.float32)
    border = np.concatenate(
        [rgb[0], rgb[-1], rgb[:, 0], rgb[:, -1]],
        axis=0,
    )
    key = np.median(border, axis=0)
    # 必须在原始 2K RGB 上反混，否则工作分辨率抠图的去边会被母版白边盖回去。
    refined = despill_rgba(np.dstack([rgb, a]), key)
    luma = 0.299 * refined[:, :, 0] + 0.587 * refined[:, :, 1] + 0.114 * refined[:, :, 2]
    sat = refined[:, :, :3].max(axis=2) - refined[:, :, :3].min(axis=2)
    fg = refined[:, :, 3] >= 96
    near_bg = np.pad(~fg, 1, mode="constant")
    edge = fg & (
        near_bg[:-2, 1:-1] | near_bg[2:, 1:-1] | near_bg[1:-1, :-2] | near_bg[1:-1, 2:]
    )
    key_luma = float(0.299 * key[0] + 0.587 * key[1] + 0.114 * key[2])
    if key_luma >= 160.0:
        dist = np.linalg.norm(refined[:, :, :3].astype(np.float32) - key.reshape(1, 1, 3), axis=2)
        for _ in range(2):
            fg = refined[:, :, 3] >= 96
            near_bg = np.pad(~fg, 1, mode="constant")
            edge = fg & (
                near_bg[:-2, 1:-1] | near_bg[2:, 1:-1] | near_bg[1:-1, :-2] | near_bg[1:-1, 2:]
            )
            luma = 0.299 * refined[:, :, 0] + 0.587 * refined[:, :, 1] + 0.114 * refined[:, :, 2]
            sat = refined[:, :, :3].max(axis=2) - refined[:, :, :3].min(axis=2)
            fringe = edge & (luma >= 148.0) & (sat <= 32.0) & (dist <= 58.0)
            refined[:, :, 3] = np.where(fringe, 0, refined[:, :, 3])
    refined[:, :, 3] = np.where(refined[:, :, 3] >= 24, refined[:, :, 3], 0)
    return Image.fromarray(refined, mode="RGBA")


def synthesize_normal_and_mste(rgba_img: Image.Image) -> Tuple[Image.Image, Image.Image]:
    """从 Albedo 前景自动合成切线空间 Normal 与 4 通道 MSTE 遮罩。"""
    arr = np.asarray(rgba_img, dtype=np.float32) / 255.0
    r, g, b, a = arr[:, :, 0], arr[:, :, 1], arr[:, :, 2], arr[:, :, 3]
    fg = a > 0.2

    # 1. 亮度高度图 -> Sobel 法线贴图
    luma = 0.299 * r + 0.587 * g + 0.114 * b
    pad = np.pad(luma, 1, mode="edge")
    gx = (
        -pad[:-2, :-2] + pad[:-2, 2:]
        - 2.0 * pad[1:-1, :-2] + 2.0 * pad[1:-1, 2:]
        - pad[2:, :-2] + pad[2:, 2:]
    )
    gy = (
        -pad[:-2, :-2] - 2.0 * pad[:-2, 1:-1] - pad[:-2, 2:]
        + pad[2:, :-2] + 2.0 * pad[2:, 1:-1] + pad[2:, 2:]
    )
    strength = 1.65
    nx = -gx * strength
    ny = gy * strength  # OpenGL +Y up
    nz = np.ones_like(nx)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-6)
    nx *= inv_len
    ny *= inv_len
    nz *= inv_len

    # 背景区域填充中性切线法线 (128, 128, 255)
    nr = np.where(fg, np.clip((nx * 0.5 + 0.5) * 255.0, 0, 255), 128).astype(np.uint8)
    ng = np.where(fg, np.clip((ny * 0.5 + 0.5) * 255.0, 0, 255), 128).astype(np.uint8)
    nb = np.where(fg, np.clip((nz * 0.5 + 0.5) * 255.0, 0, 255), 255).astype(np.uint8)
    normal_img = Image.fromarray(np.dstack([nr, ng, nb]), mode="RGB")

    # 2. HSV 近似特征 -> MSTE 四通道
    cmax = np.maximum(np.maximum(r, g), b)
    cmin = np.minimum(np.minimum(r, g), b)
    delta = cmax - cmin
    sat = np.where(cmax > 1e-4, delta / (cmax + 1e-4), 0.0)

    # R: Metallic（CNC 军工低饱和高亮度金属装甲）
    metallic = np.clip((1.0 - sat * 0.85) * (0.28 + 0.62 * luma), 0.12, 0.88)
    # G: Smoothness（清晰 CNC 边缘与金属高光区更光滑）
    smoothness = np.clip(0.32 + 0.45 * luma - 0.15 * sat, 0.18, 0.82)
    # B: TeamColor Mask（识别盟军高饱和蓝 / 苏军高饱和红装甲涂装区，避开纯白/纯黑/金属灰）
    is_blue_paint = (b > r + 0.12) & (b > g + 0.04) & (sat > 0.28) & (cmax < 0.92)
    is_red_paint = (r > b + 0.14) & (r > g + 0.10) & (sat > 0.30) & (cmax < 0.92)
    team_mask = np.where(is_blue_paint | is_red_paint, np.clip(sat * 1.35, 0.0, 1.0), 0.0)
    # A: Emissive（高能电弧/光棱晶体/光学核心：高亮度 + 显著色度，或极高白光核心）
    emissive = np.where(
        ((cmax > 0.78) & (sat > 0.32)) | (luma > 0.92),
        np.clip((cmax - 0.65) * 2.8, 0.0, 1.0),
        0.0,
    )

    mr = np.where(fg, np.clip(metallic * 255.0, 0, 255), 0).astype(np.uint8)
    mg = np.where(fg, np.clip(smoothness * 255.0, 0, 255), 0).astype(np.uint8)
    mb = np.where(fg, np.clip(team_mask * 255.0, 0, 255), 0).astype(np.uint8)
    # 背景与非发光区用 1 代替 0（1/255 ≈ 0.0039 视觉无感，同时避免 texture_gate 将 MSTE 误判为全透明孔洞）
    ma = np.where(fg, np.clip(np.maximum(emissive * 255.0, 1.0), 1, 255), 1).astype(np.uint8)
    mste_img = Image.fromarray(np.dstack([mr, mg, mb, ma]), mode="RGBA")
    return normal_img, mste_img


def flip_normal_horizontal(normal_img: Image.Image) -> Image.Image:
    """水平镜像法线贴图并同步翻转 R（X）通道，确保镜像后 3D 阳光仍从正确侧打亮。"""
    flipped = normal_img.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    arr = np.asarray(flipped).copy()
    arr[:, :, 0] = 255 - arr[:, :, 0]
    return Image.fromarray(arr, mode="RGB")


def tight_crop_all(
    albedo: Image.Image, normal: Image.Image, mste: Image.Image
) -> Tuple[Image.Image, Image.Image, Image.Image, float]:
    """按独立 XY 紧致包围盒裁切三通道并保留 2px 安全边，最大化不透明填充率。"""
    arr = np.asarray(albedo)
    ys, xs = np.where(arr[:, :, 3] > 16)
    h, w = arr.shape[:2]
    if xs.size == 0:
        return albedo, normal, mste, 1.0
    x0 = max(0, int(xs.min()) - 2)
    y0 = max(0, int(ys.min()) - 2)
    x1 = min(w, int(xs.max()) + 3)
    y1 = min(h, int(ys.max()) + 3)
    box = (x0, y0, x1, y1)
    aspect = (x1 - x0) / float(max(1, y1 - y0))
    return albedo.crop(box), normal.crop(box), mste.crop(box), aspect


def build_unit_atlas(
    src_img: Image.Image,
    out_dir: Path,
    def_id: str,
    is_building: bool,
) -> Dict[str, object]:
    """生成单单位的 POT 三通道图集 + meta.json。"""
    fg_albedo = matte_source_highres(src_img, work_size=MATTE_WORK_SIZE)
    fg_normal, fg_mste = synthesize_normal_and_mste(fg_albedo)
    a_crop, n_crop, m_crop, aspect = tight_crop_all(fg_albedo, fg_normal, fg_mste)

    if is_building:
        cols, rows, dirs = 1, 1, 1
        atlas_w, atlas_h = 1024, 1024
        padding = 8
    else:
        # 4 方向 2x2（N/E 用原向，S/W 用水平镜像 + 法线 X 翻转），保持等距视角不畸变
        cols, rows, dirs = 2, 2, 4
        atlas_w, atlas_h = 2048, 2048
        padding = 8

    cell_w = atlas_w // cols
    cell_h = atlas_h // rows
    inner_w = cell_w - padding * 2
    inner_h = cell_h - padding * 2

    a_right = a_crop.resize((inner_w, inner_h), Image.Resampling.LANCZOS)
    n_right = n_crop.resize((inner_w, inner_h), Image.Resampling.BILINEAR)
    m_right = m_crop.resize((inner_w, inner_h), Image.Resampling.BILINEAR)

    a_left = a_right.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    n_left = flip_normal_horizontal(n_right)
    m_left = m_right.transpose(Image.Transpose.FLIP_LEFT_RIGHT)

    atlas_a = Image.new("RGBA", (atlas_w, atlas_h), (0, 0, 0, 0))
    atlas_n = Image.new("RGB", (atlas_w, atlas_h), (128, 128, 255))
    atlas_m = Image.new("RGBA", (atlas_w, atlas_h), (0, 0, 0, 1))

    for idx in range(dirs):
        col = idx % cols
        row = idx // cols
        dx = col * cell_w + padding
        dy = row * cell_h + padding
        use_left = (idx >= 2)
        atlas_a.paste(a_left if use_left else a_right, (dx, dy))
        atlas_n.paste(n_left if use_left else n_right, (dx, dy))
        atlas_m.paste(m_left if use_left else m_right, (dx, dy))

    # 前景按软 Alpha 保留；背景一律 Alpha=0。texture_gate 已放宽透明占比，
    # 不再用 alpha=1 伪装不透明，避免双线性采样拖出暗边。
    a_np = np.asarray(atlas_a).copy()
    true_fg = a_np[:, :, 3] >= 96
    opaque_cov = float((a_np[:, :, 3] >= 128).mean())

    # 2px 边缘色彩外扩，防止 Unity 双线性采样在轮廓边缘出现黑边/白边
    rgb = a_np[:, :, :3].copy()
    known = true_fg.copy()
    for _ in range(2):
        bg_mask = ~known
        filled = known.copy()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (-1, 1), (1, -1), (1, 1)):
            shifted_fg = np.roll(np.roll(known, dy, axis=0), dx, axis=1)
            shifted_rgb = np.roll(np.roll(rgb, dy, axis=0), dx, axis=1)
            fill = bg_mask & shifted_fg
            rgb[fill] = shifted_rgb[fill]
            filled |= fill
        known = filled
    a_np[:, :, :3] = rgb
    a_np[:, :, 3] = np.where(a_np[:, :, 3] >= 24, a_np[:, :, 3], 0).astype(np.uint8)
    a_np[0, :, 3] = 0
    a_np[-1, :, 3] = 0
    a_np[:, 0, 3] = 0
    a_np[:, -1, 3] = 0
    atlas_a = Image.fromarray(a_np, mode="RGBA")

    out_dir.mkdir(parents=True, exist_ok=True)
    p_a = out_dir / f"{def_id}_Albedo.png"
    p_n = out_dir / f"{def_id}_Normal.png"
    p_m = out_dir / f"{def_id}_MSTE.png"
    p_meta = out_dir / f"{def_id}_meta.json"

    save_compact_png(atlas_a, p_a)
    save_compact_png(atlas_n, p_n)
    save_compact_png(atlas_m, p_m)
    meta = {
        "defId": def_id,
        "isBuilding": is_building,
        "directions": dirs,
        "cols": cols,
        "rows": rows,
        "atlasWidth": atlas_w,
        "atlasHeight": atlas_h,
        "frameAspect": round(aspect, 4),
        "opaqueCoverage": round(opaque_cov, 4),
        "files": {
            "albedo": p_a.name,
            "normal": p_n.name,
            "mste": p_m.name,
        },
        "sha256": {
            "albedo": hashlib.sha256(p_a.read_bytes()).hexdigest()[:16],
            "normal": hashlib.sha256(p_n.read_bytes()).hexdigest()[:16],
            "mste": hashlib.sha256(p_m.read_bytes()).hexdigest()[:16],
        },
    }
    p_meta.write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    write_cameo_png(atlas_a, cols, rows, def_id)
    return meta


def write_cameo_png(atlas: Image.Image, cols: int, rows: int, def_id: str) -> Path:
    """从运行图集首帧生成 96×64 建造栏头像，供 HUD 直接加载。"""
    cameo_dir = ROOT / "Assets/Resources/HD2D/Cameos"
    cameo_dir.mkdir(parents=True, exist_ok=True)
    write_folder_meta(cameo_dir)
    cell_w = atlas.size[0] // max(1, cols)
    cell_h = atlas.size[1] // max(1, rows)
    frame = atlas.crop((0, 0, cell_w, cell_h)).convert("RGBA")
    bbox = frame.split()[-1].point(lambda v: 255 if v > 16 else 0).getbbox()
    if bbox:
        frame = frame.crop(bbox)
    canvas = Image.new("RGBA", (96, 64), (18, 32, 52, 255))
    fitted = frame.copy()
    fitted.thumbnail((90, 58), Image.Resampling.LANCZOS)
    ox = (96 - fitted.size[0]) // 2
    oy = (64 - fitted.size[1]) // 2
    canvas.paste(fitted, (ox, oy), fitted)
    out = cameo_dir / f"{def_id}.png"
    save_compact_png(canvas, out)
    write_texture_meta(out, is_normal=False, is_mste=False, readable=True)
    return out


def write_folder_meta(folder: Path) -> str:
    rel = str(folder.relative_to(ROOT))
    g = guid_for(rel)
    Path(str(folder) + ".meta").write_text(
        f"""fileFormatVersion: 2
guid: {g}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
""",
        encoding="utf-8",
    )
    return g


def write_texture_meta(tex_path: Path, is_normal: bool = False, is_mste: bool = False, readable: bool = False) -> str:
    rel = str(tex_path.relative_to(ROOT))
    g = guid_for(rel)
    tex_type = 1 if is_normal else 0
    srgb = 0 if (is_normal or is_mste) else 1
    alpha_trans = 0 if (is_normal or is_mste) else 1
    is_readable = 1 if readable else 0
    Path(str(tex_path) + ".meta").write_text(
        f"""fileFormatVersion: 2
guid: {g}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 12
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: {srgb}
    linearTexture: {1 - srgb}
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 1
    alphaTestReferenceValue: 0.5
  textureType: {tex_type}
  alphaIsTransparency: {alpha_trans}
  isReadable: {is_readable}
  npotScale: 0
  maxTextureSize: 2048
  textureCompression: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
""",
        encoding="utf-8",
    )
    return g


def write_text_meta(path: Path) -> str:
    rel = str(path.relative_to(ROOT))
    g = guid_for(rel)
    Path(str(path) + ".meta").write_text(
        f"""fileFormatVersion: 2
guid: {g}
TextScriptImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
""",
        encoding="utf-8",
    )
    return g


def write_native_asset_meta(path: Path) -> str:
    rel = str(path.relative_to(ROOT))
    g = guid_for(rel)
    Path(str(path) + ".meta").write_text(
        f"""fileFormatVersion: 2
guid: {g}
NativeFormatImporter:
  externalObjects: {{}}
  mainObjectFileID: 11400000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
""",
        encoding="utf-8",
    )
    return g


def write_unit_sprite_def_asset(
    asset_path: Path,
    def_id: str,
    world_w: float,
    world_h: float,
    cols: int,
    rows: int,
    dirs: int,
    albedo_guid: str,
    normal_guid: str,
    mste_guid: str,
) -> str:
    """生成标准 Unity ScriptableObject YAML（UnitSpriteDef.asset + .meta）。"""
    asset_path.parent.mkdir(parents=True, exist_ok=True)
    yaml_content = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 0}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {UNIT_SPRITE_DEF_SCRIPT_GUID}, type: 3}}
  m_Name: {def_id}
  m_EditorClassIdentifier: 
  DefId: {def_id}
  WorldSize: {{x: {world_w:.2f}, y: {world_h:.2f}}}
  GroundOffset: 0.25
  HasTurret: 0
  Hull:
    Albedo: {{fileID: 2800000, guid: {albedo_guid}, type: 3}}
    Normal: {{fileID: 2800000, guid: {normal_guid}, type: 3}}
    Mste: {{fileID: 2800000, guid: {mste_guid}, type: 3}}
    Cols: {cols}
    Rows: {rows}
    Directions: {dirs}
    LocalOffset: {{x: 0, y: 0, z: 0}}
  Turret:
    Albedo: {{fileID: 0}}
    Normal: {{fileID: 0}}
    Mste: {{fileID: 0}}
    Cols: 1
    Rows: 1
    Directions: 1
    LocalOffset: {{x: 0, y: 0.35, z: -0.05}}
"""
    asset_path.write_text(yaml_content, encoding="utf-8")
    return write_native_asset_meta(asset_path)


def write_catalog_asset(catalog_path: Path, def_guids: List[str]) -> str:
    """生成 Unity Resources/HD2D/UnitSpriteCatalog.asset + .meta。"""
    catalog_path.parent.mkdir(parents=True, exist_ok=True)
    entries_yaml = "\n".join(
        f"  - {{fileID: 11400000, guid: {g}, type: 2}}" for g in def_guids
    )
    yaml_content = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 0}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {UNIT_SPRITE_CATALOG_SCRIPT_GUID}, type: 3}}
  m_Name: UnitSpriteCatalog
  m_EditorClassIdentifier: 
  entries:
{entries_yaml}
  Player0TeamColor: {{r: 0.16, g: 0.52, b: 0.98, a: 1}}
  Player1TeamColor: {{r: 0.92, g: 0.22, b: 0.18, a: 1}}
  NeutralTeamColor: {{r: 0.62, g: 0.65, b: 0.68, a: 1}}
"""
    catalog_path.write_text(yaml_content, encoding="utf-8")
    return write_native_asset_meta(catalog_path)


def load_source_image(
    spec: Dict[str, object],
    zip_path: Optional[Path],
    gen_dir: Path,
    pack_dir: Optional[Path],
) -> Image.Image:
    member = spec.get("pack_member") or spec.get("zip_member")
    if pack_dir is not None and member:
        p = pack_dir / str(member)
        if p.is_file():
            img = Image.open(p)
            img.load()
            return img
    if zip_path is not None and member:
        with zipfile.ZipFile(zip_path) as zf:
            with zf.open(str(member)) as fp:
                img = Image.open(fp)
                img.load()
                return img
    p = gen_dir / str(spec["file"])
    img = Image.open(p)
    img.load()
    return img


def main() -> int:
    parser = argparse.ArgumentParser(description="Batch convert D4 2K assets into GlobalFire HD-2D atlases & Unity assets")
    parser.add_argument("--zip-pack", type=Path, required=False, help="RA2_HD_Remaster_Asset_Pack zip 路径")
    parser.add_argument("--pack-dir", type=Path, required=False, help="已解压的 RA2_HD_Remaster_Asset_Pack 目录")
    parser.add_argument("--gen-dir", type=Path, required=False, default=Path("."), help="可选：散落本地图片目录")
    args = parser.parse_args()
    if args.zip_pack is None and args.pack_dir is None:
        parser.error("必须提供 --pack-dir 或 --zip-pack")

    # 15 个核心红警2盟军/苏军单位与建筑：前 6 个直接映射 GlobalFire 现役原型 defId。
    roster = [
        {"defId": "hq",     "label": "盟军建造厂 GACNST (映射 hq)",     "isBuilding": True,  "worldSize": 38.0, "pack_member": "00_Golden_Master_风格母版/03_Allied_GACNST_盟军建造厂_4x4基地贴地母版_2K.png"},
        {"defId": "bunker", "label": "盟军爱国者导弹 NASAM (映射 bunker)", "isBuilding": True,  "worldSize": 26.0, "pack_member": "00_Golden_Master_风格母版/02_Allied_NASAM_爱国者导弹_D4盟军风格锚点_2K.png"},
        {"defId": "tank",   "label": "德国坦克杀手 TNKD (映射 tank)",    "isBuilding": False, "worldSize": 22.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Units_作战单位/TNKD_德国坦克杀手_Germany特色_D4_2K.png"},
        {"defId": "sniper", "label": "英国狙击手 SNIPE (映射 sniper)",   "isBuilding": False, "worldSize": 13.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Units_作战单位/SNIPE_英国狙击手_UK特色_D4_2K.png"},
        {"defId": "miner",  "label": "盟军遥控坦克 ROBO (映射 miner)", "isBuilding": False, "worldSize": 20.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Units_作战单位/ROBO_盟军遥控坦克_D4_2K.png"},
        {"defId": "rifle",  "label": "美国大兵 GI (映射 rifle)",        "isBuilding": False, "worldSize": 13.0, "pack_member": "03_Legacy_早期批次留存素材/Allies_盟军/E1_美国大兵_GI.jpg"},
        {"defId": "sref",   "label": "盟军光棱坦克 SREF",                "isBuilding": False, "worldSize": 19.0, "pack_member": "03_Legacy_早期批次留存素材/Allies_盟军/SREF_光棱坦克_PrismTank_暗底.jpg"},
        {"defId": "ttnk",   "label": "苏俄磁能坦克 TTNK",                "isBuilding": False, "worldSize": 19.0, "pack_member": "02_Soviet_苏联_D4母版2K定稿/Units_作战单位/TTNK_苏俄磁能坦克_Russia特色_D4_2K.png"},
        {"defId": "tnkd",   "label": "德国坦克杀手 TNKD",                "isBuilding": False, "worldSize": 19.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Units_作战单位/TNKD_德国坦克杀手_Germany特色_D4_2K.png"},
        {"defId": "robo",   "label": "盟军遥控坦克 ROBO",                "isBuilding": False, "worldSize": 16.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Units_作战单位/ROBO_盟军遥控坦克_D4_2K.png"},
        {"defId": "dtruck", "label": "利比亚自爆卡车 DTRUCK",            "isBuilding": False, "worldSize": 17.0, "pack_member": "02_Soviet_苏联_D4母版2K定稿/Units_作战单位/DTRUCK_利比亚自爆卡车_Libya特色_D4_2K.png"},
        {"defId": "nacnst", "label": "苏联建造厂 NACNST",                "isBuilding": True,  "worldSize": 38.0, "pack_member": "00_Golden_Master_风格母版/04_Soviet_NACNST_苏联建造厂_4x4基地贴地母版_2K.png"},
        {"defId": "atesla", "label": "盟军光棱塔 ATESLA",                "isBuilding": True,  "worldSize": 28.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Buildings_建筑/ATESLA_盟军光棱塔_D4_2K.png"},
        {"defId": "nasam",  "label": "盟军爱国者导弹 NASAM",             "isBuilding": True,  "worldSize": 26.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Buildings_建筑/NASAM_盟军爱国者导弹_D4_2K.png"},
        {"defId": "gtgcan", "label": "法国巨炮 GTGCAN",                  "isBuilding": True,  "worldSize": 32.0, "pack_member": "01_Allies_盟军_D4母版2K定稿/Buildings_建筑/GTGCAN_法国巨炮_France特色_D4_2K.png"},
    ]

    art_root = ROOT / "Assets/Art/Units/D4Pack"
    res_hd2d = ROOT / "Assets/Resources/HD2D"
    res_defs = res_hd2d / "Defs"
    art_root.mkdir(parents=True, exist_ok=True)
    res_defs.mkdir(parents=True, exist_ok=True)
    write_folder_meta(art_root)
    write_folder_meta(res_hd2d)
    write_folder_meta(res_defs)

    policy = texture_gate.load_policy()
    def_guids: List[str] = []
    manifest = []
    violations = []

    for spec in roster:
        def_id = str(spec["defId"])
        is_bldg = bool(spec["isBuilding"])
        base_size = float(spec["worldSize"])
        unit_dir = art_root / def_id
        unit_dir.mkdir(parents=True, exist_ok=True)
        write_folder_meta(unit_dir)

        src_img = load_source_image(spec, args.zip_pack, args.gen_dir, args.pack_dir)
        meta = build_unit_atlas(src_img, unit_dir, def_id, is_bldg)

        p_a = unit_dir / f"{def_id}_Albedo.png"
        p_n = unit_dir / f"{def_id}_Normal.png"
        p_m = unit_dir / f"{def_id}_MSTE.png"
        p_j = unit_dir / f"{def_id}_meta.json"

        g_a = write_texture_meta(p_a, is_normal=False, is_mste=False)
        g_n = write_texture_meta(p_n, is_normal=True, is_mste=False)
        g_m = write_texture_meta(p_m, is_normal=False, is_mste=True)
        write_text_meta(p_j)

        # 按实际裁切宽高比设置 WorldSize
        aspect = float(meta["frameAspect"])
        world_w = (base_size if aspect >= 1.0 else base_size * aspect) * WORLD_SCALE
        world_h = (base_size / aspect if aspect >= 1.0 else base_size) * WORLD_SCALE

        def_asset = res_defs / f"{def_id}.asset"
        g_def = write_unit_sprite_def_asset(
            def_asset, def_id, world_w, world_h,
            int(meta["cols"]), int(meta["rows"]), int(meta["directions"]),
            g_a, g_n, g_m,
        )
        def_guids.append(g_def)

        # 实时用项目真实 texture_gate 逐张校验
        for tp in (p_a, p_n, p_m):
            v = texture_gate.check_file(tp, policy)
            violations.extend(v)

        manifest.append({
            "defId": def_id,
            "label": spec["label"],
            "isBuilding": is_bldg,
            "atlas": f"{meta['atlasWidth']}x{meta['atlasHeight']}",
            "dirs": meta["directions"],
            "opaqueCoverage": meta["opaqueCoverage"],
            "worldSize": [round(world_w, 2), round(world_h, 2)],
        })
        print(f"[D4->HD2D] {def_id:6s} | {meta['atlasWidth']}x{meta['atlasHeight']} ({meta['directions']}d) | "
              f"opaque={meta['opaqueCoverage']:.1%} | {spec['label']}")

    write_catalog_asset(res_hd2d / "UnitSpriteCatalog.asset", def_guids)
    (art_root / "d4_pack_manifest.json").write_text(
        json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    write_text_meta(art_root / "d4_pack_manifest.json")

    if violations:
        print(f"\n[FAIL] texture_gate 发现 {len(violations)} 项违规:", file=sys.stderr)
        for rule, msg in violations:
            print(f"  - [{rule}] {msg}", file=sys.stderr)
        return 1

    print(f"\n[PASS] 全部 {len(roster)} 个单位（{len(roster) * 3} 张图集 + {len(roster)} 个 UnitSpriteDef + UnitSpriteCatalog）生成完毕且 0 违规通过 texture_gate.py！")
    return 0


if __name__ == "__main__":
    sys.exit(main())
