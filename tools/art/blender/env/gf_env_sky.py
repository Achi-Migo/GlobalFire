"""Poly Haven HDRI → 经典模式环境光参数 + 水面反射用 LDR 天空图（仅在 Blender 内运行）。

    blender -b --factory-startup -P tools/art/blender/env/gf_env_sky.py -- <in.hdr> <out_png> <out_json>

out_json：按余弦加权积分得到的 Unity Trilight 三色（天空 / 地平线 / 地面，线性），以及最亮像素方向（太阳）。
out_png：512×256 等距柱状天空（简单 Reinhard 色调映射 + sRGB），水面着色器按反射方向采样。
"""
import json
import math
import sys

import bpy
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
src, out_png, out_json = argv
img = bpy.data.images.load(src)
w, h = img.size
px = np.empty(w * h * img.channels, np.float32)
img.pixels.foreach_get(px)
px = px.reshape(h, w, img.channels)[..., :3]   # 行 0 = 图像底部（天底）
v = (np.arange(h) + 0.5) / h                      # 0 = 底部
lat = (v - 0.5) * math.pi                         # -pi/2 .. pi/2
cosw = np.cos(lat)[:, None, None]
up = np.sin(lat)[:, None, None]


def band(lo, hi, weight):
    m = ((up >= lo) & (up <= hi)).astype(np.float32)
    wgt = m * cosw * weight
    return (px * wgt).sum((0, 1)) / max(float(wgt.sum()), 1e-6)

sky = band(0.25, 1.0, np.clip(up, 0, 1) + 0.2)
equator = band(-0.05, 0.25, 1.0)
# 地面：puresky HDRI 下半球是天空延伸，按草地反照率（约 0.18，偏绿）× 天空 + 太阳的近似
sky_total = band(0.0, 1.0, np.clip(up, 0, 1))
# 太阳：最亮像素
lum = px @ np.array([0.2126, 0.7152, 0.0722], np.float32)
iy, ix = np.unravel_index(np.argmax(lum), lum.shape)
sun_alt = float(lat[iy]) * 180 / math.pi
sun_az = (ix + 0.5) / w * 360.0
# 天空亮度归一：Trilight 只取色相与相对强弱（实际强度由 TerrainView 乘系数控制）
norm = float(max(sky.max(), 1e-6))
ground = np.array([0.36, 0.40, 0.22], np.float32) * sky_total / norm
res = {"sky": (sky / norm).round(4).tolist(), "equator": (equator / norm).round(4).tolist(),
       "ground": ground.round(4).tolist(), "sunAltitudeDeg": round(sun_alt, 2), "sunAzimuthDeg": round(sun_az, 2),
       "source": src.split("/")[-1]}
with open(out_json, "w") as f:
    json.dump(res, f, indent=1)
# LDR 天空：降采样到 512×256，排除太阳过曝（clip），Reinhard + sRGB
small = bpy.data.images.new("sky", 512, 256, alpha=True, float_buffer=False)
ys = (np.arange(256) + 0.5) / 256 * h
xs = (np.arange(512) + 0.5) / 512 * w
sub = px[ys.astype(int)][:, xs.astype(int)]
exposure = 1.0 / max(float(np.percentile(lum, 90)), 1e-4) * 0.55
c = sub * exposure
c = c / (1.0 + c)
c = np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.clip(c, 0, None), 1 / 2.4) - 0.055)
small.colorspace_settings.name = "Non-Color"
small.pixels.foreach_set(np.dstack([np.clip(c, 0, 1), np.ones((256, 512), np.float32)]).astype(np.float32).ravel())
small.filepath_raw = out_png
small.file_format = "PNG"
small.save()
print("SKY_OK", res)
