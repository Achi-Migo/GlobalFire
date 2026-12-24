#!/usr/bin/env python3
"""Poly Haven 地表材质 → 经典模式地表图层（红警2 式厚重手绘感的离线调色 + 笔触化）。

输入：art/environment/polyhaven/<id>/（tools/art/fetch_polyhaven_env.py 下载）
输出：Assets/Art/Environment/Resources/Env/Ground/<layer>_albedoh.png（RGB = 调色后颜色，A = 高度，用于高度混合）
      Assets/Art/Environment/Resources/Env/Ground/<layer>_normal.png（OpenGL 法线，导入为 Normal Map）

处理：1) ImageMagick Kuwahara 滤波（半径 2）与原图 55/45 混合，压掉照片噪点、保留大笔触形体；
      2) 均值/标准差调色到红警2 温带调色板目标色（饱和、偏暖），局部对比度 1.25；
      3) 高度图归一化后写入 alpha。确定性：同一输入输出逐字节一致。

    python3 -B tools/art/env_process_ground.py [--preview out.png]
"""
from __future__ import annotations

import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "art/environment/polyhaven"
OUT = ROOT / "Assets/Art/Environment/Resources/Env/Ground"
SIZE = 1024

# layer -> (Poly Haven id, 目标均值 RGB(0-255), 局部对比度倍率, 饱和度倍率, 统一色相权重)
LAYERS = {
    "grass_a": ("rocky_terrain_02", (88, 106, 50), 1.45, 1.05, 0.55),
    "grass_b": ("leafy_grass", (96, 114, 52), 1.40, 1.05, 0.45),
    "dirt": ("dirt_aerial_03", (120, 92, 62), 1.50, 1.05, 0.45),
    "sand": ("coast_sand_01", (198, 178, 134), 1.15, 1.00, 0.50),
    "rock": ("aerial_rocks_04", (100, 94, 82), 1.45, 0.80, 0.45),
    "ore": ("red_laterite_soil_stones", (134, 90, 54), 1.40, 1.05, 0.45),
}


def load(path: Path, mode="RGB") -> np.ndarray:
    im = Image.open(path).convert(mode)
    if im.size != (SIZE, SIZE):
        im = im.resize((SIZE, SIZE), Image.LANCZOS)
    return np.asarray(im).astype(np.float32) / 255.0


def kuwahara(path: Path) -> np.ndarray:
    with tempfile.TemporaryDirectory() as td:
        out = Path(td) / "k.png"
        subprocess.run(["convert", str(path), "-resize", f"{SIZE}x{SIZE}!", "-virtual-pixel", "tile",
                        "-kuwahara", "2", str(out)], check=True)
        return np.asarray(Image.open(out).convert("RGB")).astype(np.float32) / 255.0


def saturate(rgb: np.ndarray, k: float) -> np.ndarray:
    luma = (rgb * np.array([0.299, 0.587, 0.114], np.float32)).sum(-1, keepdims=True)
    return luma + (rgb - luma) * k


def blur_tile(a: np.ndarray, r: int) -> np.ndarray:
    # 可平铺盒式模糊（环绕边界），用于局部对比度
    out = a.copy()
    for axis in (0, 1):
        acc = np.zeros_like(out)
        for d in range(-r, r + 1):
            acc += np.roll(out, d, axis=axis)
        out = acc / (2 * r + 1)
    return out


def process(layer: str, asset: str, target, contrast: float, sat: float, unify: float):
    d = SRC / asset
    diff = d / f"{asset}_diff_1k.jpg"
    rgb = load(diff)
    paint = kuwahara(diff)
    rgb = rgb * 0.45 + paint * 0.55
    # 局部对比度：高频细节放大（保留石子 / 草簇的立体笔触）
    low = blur_tile(rgb, 6)
    rgb = low + (rgb - low) * contrast
    rgb = saturate(rgb, sat)
    # 调色到目标均值（逐通道增益），再轻微暖色偏移
    mean = rgb.reshape(-1, 3).mean(0)
    tgt = np.array(target, np.float32) / 255.0
    gained = rgb * tgt / np.maximum(mean, 1e-3)
    # 统一色相：按亮度重新上目标色（手绘调色板感），与逐通道增益版混合，避免灰石被增益染成紫/蓝
    luma = (rgb * np.array([0.299, 0.587, 0.114], np.float32)).sum(-1, keepdims=True)
    tinted = luma / max(float(luma.mean()), 1e-3) * tgt
    rgb = gained * (1.0 - unify) + tinted * unify
    rgb = np.clip(rgb, 0.0, 1.0)
    h = load(d / f"{asset}_disp_1k.png", "L") if (d / f"{asset}_disp_1k.png").exists() else load(d / f"{asset}_disp_1k.jpg", "L")
    h = (h - h.min()) / max(h.max() - h.min(), 1e-3)
    rgba = np.dstack([rgb, h])
    OUT.mkdir(parents=True, exist_ok=True)
    Image.fromarray((rgba * 255.0 + 0.5).astype(np.uint8), "RGBA").save(OUT / f"{layer}_albedoh.png", optimize=True)
    nor = Image.open(d / f"{asset}_nor_gl_1k.jpg").convert("RGB").resize((SIZE, SIZE), Image.LANCZOS)
    nor.save(OUT / f"{layer}_normal.png", optimize=True)
    return rgb


def main(argv):
    tiles = {}
    for layer, (asset, target, c, s, u) in LAYERS.items():
        tiles[layer] = process(layer, asset, target, c, s, u)
        print("layer", layer, "<-", asset)
    if "--preview" in argv:
        out = Path(argv[argv.index("--preview") + 1])
        row = [np.tile(tiles[k][::2, ::2], (2, 2, 1)) for k in LAYERS]
        sheet = np.concatenate(row, axis=1)
        Image.fromarray((sheet * 255).astype(np.uint8)).save(out)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
