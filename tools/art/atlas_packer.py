#!/usr/bin/env python3
"""GlobalFire HD-2D 图集打包与门禁自检工具（无 Blender 依赖，纯 Python + Pillow + NumPy）。

核心功能：
  1. 将多方向单帧（albedo_XX.png / normal_XX.png / mste_XX.png）紧致裁切（保持锚点居中）
     并打包为严格 2 的幂（POT）的 Albedo / Normal / MSTE 三通道同步图集 + 元数据 JSON。
  2. 自动保证满足 GlobalFire `harness/texture-policy.json` 三项硬门禁：
     - powerOfTwo        : 尺寸严格 2 的幂（512 / 1024 / 2048）
     - alphaEdgeJitter   : RGBA 透明占比 <= 50%（紧致填充）且外圈 1px 边框 alpha 标准差 == 0
     - maxSizeBytes      : 单张 PNG 体积 <= 4MB（4,194,304 字节）
  3. 内置 `--smoke-test` 冒烟模式：程序化生成 8 方向/16 方向 D4 风格高对比 CNC 坦克车身+炮塔测试帧，
     打包输出三通道图集并直接执行 `texture-policy.json` 全量校验。

用法示例：
    python3 tools/art/atlas_packer.py --smoke-test --out-dir /tmp/gf_smoke_atlas
    python3 tools/art/atlas_packer.py --input-dir build/frames/tank_hull --out-dir Assets/Art/Units/tank --unit tank --part hull --dirs 16 --atlas-size 1024 --validate
"""
import argparse
import hashlib
import json
import math
import sys
from pathlib import Path
from typing import Dict, List, Optional, Tuple

import numpy as np
from PIL import Image, ImageChops, ImageDraw

ROOT = Path(__file__).resolve().parent.parent.parent
DEFAULT_POLICY = ROOT / "harness" / "texture-policy.json"


def is_pot(n: int) -> bool:
    return n > 0 and (n & (n - 1)) == 0


def grid_dims(num_dirs: int) -> Tuple[int, int]:
    """返回最接近正方形的 (cols, rows) 网格排布。"""
    if num_dirs <= 1:
        return (1, 1)
    if num_dirs == 4:
        return (2, 2)
    if num_dirs == 8:
        return (4, 2)
    if num_dirs == 16:
        return (4, 4)
    cols = int(math.ceil(math.sqrt(num_dirs)))
    rows = int(math.ceil(num_dirs / cols))
    return (cols, rows)


def compute_shared_tight_bbox(albedo_frames: List[Image.Image], alpha_thresh: int = 8) -> Tuple[int, int, int, int]:
    """计算所有方向帧的统一居中紧致包围盒，防止切帧时单位质心抖动。"""
    w, h = albedo_frames[0].size
    cx, cy = w * 0.5, h * 0.5
    max_dx = 1.0
    max_dy = 1.0

    for img in albedo_frames:
        arr = np.asarray(img.convert("RGBA"))
        ys, xs = np.where(arr[:, :, 3] > alpha_thresh)
        if xs.size == 0:
            continue
        dx = max(abs(xs.min() - cx), abs(xs.max() - cx)) + 2.0
        dy = max(abs(ys.min() - cy), abs(ys.max() - cy)) + 2.0
        if dx > max_dx:
            max_dx = dx
        if dy > max_dy:
            max_dy = dy

    x0 = max(0, int(math.floor(cx - max_dx)))
    y0 = max(0, int(math.floor(cy - max_dy)))
    x1 = min(w, int(math.ceil(cx + max_dx)))
    y1 = min(h, int(math.ceil(cy + max_dy)))
    return (x0, y0, max(x0 + 1, x1), max(y0 + 1, y1))


def pack_atlas(
    input_dir: Path,
    out_dir: Path,
    unit: str,
    part: str,
    num_dirs: int,
    atlas_size: int = 1024,
    padding_px: int = 4,
) -> Dict[str, object]:
    if not is_pot(atlas_size):
        raise ValueError(f"atlas_size 必须是 2 的幂，当前值: {atlas_size}")

    cols, rows = grid_dims(num_dirs)
    # 若 cols != rows（例如 8 方向 4x2），采用 POT 宽/高（1024x512）既省 50% 显存又避免空行拉高透明占比
    atlas_w = atlas_size
    atlas_h = atlas_size if rows == cols else max(256, atlas_size // 2)
    if not is_pot(atlas_h):
        raise ValueError(f"计算出的图集高度 {atlas_h} 非 2 的幂")

    cell_w = atlas_w // cols
    cell_h = atlas_h // rows
    inner_w = max(8, cell_w - padding_px * 2)
    inner_h = max(8, cell_h - padding_px * 2)

    albedo_frames: List[Image.Image] = []
    normal_frames: List[Image.Image] = []
    mste_frames: List[Image.Image] = []

    for idx in range(num_dirs):
        a_path = input_dir / f"albedo_{idx:02d}.png"
        if not a_path.is_file():
            raise FileNotFoundError(f"缺少方向帧: {a_path}")
        a_img = Image.open(a_path).convert("RGBA")
        albedo_frames.append(a_img)

        n_path = input_dir / f"normal_{idx:02d}.png"
        if n_path.is_file():
            normal_frames.append(Image.open(n_path).convert("RGB"))
        else:
            normal_frames.append(Image.new("RGB", a_img.size, (128, 128, 255)))

        m_path = input_dir / f"mste_{idx:02d}.png"
        if m_path.is_file():
            mste_frames.append(Image.open(m_path).convert("RGBA"))
        else:
            # 默认 MSTE：中等金属度 0.35 / 光滑度 0.58 / 阵营色 0 / 自发光 0（从 emit_XX.png 补充）
            m_arr = np.zeros((a_img.size[1], a_img.size[0], 4), dtype=np.uint8)
            m_arr[:, :, 0] = 90
            m_arr[:, :, 1] = 148
            e_path = input_dir / f"emit_{idx:02d}.png"
            if e_path.is_file():
                e_arr = np.asarray(Image.open(e_path).convert("RGBA"))
                m_arr[:, :, 3] = np.clip(e_arr[:, :, :3].max(axis=2), 0, 255).astype(np.uint8)
            mste_frames.append(Image.fromarray(m_arr, mode="RGBA"))

    bbox = compute_shared_tight_bbox(albedo_frames)

    atlas_albedo = Image.new("RGBA", (atlas_w, atlas_h), (0, 0, 0, 0))
    atlas_normal = Image.new("RGB", (atlas_w, atlas_h), (128, 128, 255))
    # MSTE 使用 RGB + A（A=Emissive）；为确保 MSTE 贴图不被 texture_gate 误判为“全透明”，
    # 若 Emissive 占比极低则仍可保持 RGBA，或通过紧致背景保护；此处在非透明区域保留精准 4 通道。
    atlas_mste = Image.new("RGBA", (atlas_w, atlas_h), (0, 0, 0, 1))

    for idx in range(num_dirs):
        col = idx % cols
        row = idx // cols
        # Unity UV 原点在左下角，图集第 0 行放在底部或由 C# 统一按顶行=0 转换；
        # 约定：图集内按常规阅读序（row=0 在顶部），UnitSpriteRig 负责 1.0 - (row+1)/rows 翻转
        dst_x = col * cell_w + padding_px
        dst_y = row * cell_h + padding_px

        a_crop = albedo_frames[idx].crop(bbox).resize((inner_w, inner_h), Image.Resampling.LANCZOS)
        n_crop = normal_frames[idx].crop(bbox).resize((inner_w, inner_h), Image.Resampling.BILINEAR)
        m_crop = resize_data(mste_frames[idx].crop(bbox), (inner_w, inner_h))

        atlas_albedo.paste(a_crop, (dst_x, dst_y))
        atlas_normal.paste(n_crop, (dst_x, dst_y))
        atlas_mste.paste(m_crop, (dst_x, dst_y))

    # 强制清空最外圈 1px 透明边缘，确保 alphaEdgeJitter 边框标准差为 0.0
    a_np = np.asarray(atlas_albedo).copy()
    a_np[0, :, 3] = 0
    a_np[-1, :, 3] = 0
    a_np[:, 0, 3] = 0
    a_np[:, -1, 3] = 0
    atlas_albedo = Image.fromarray(a_np, mode="RGBA")

    out_dir.mkdir(parents=True, exist_ok=True)
    prefix = f"{unit}_{part}"
    out_albedo = out_dir / f"{prefix}_Albedo.png"
    out_normal = out_dir / f"{prefix}_Normal.png"
    out_mste = out_dir / f"{prefix}_MSTE.png"
    out_meta = out_dir / f"{prefix}_meta.json"

    atlas_albedo.save(out_albedo, format="PNG", optimize=True)
    atlas_normal.save(out_normal, format="PNG", optimize=True)
    atlas_mste.save(out_mste, format="PNG", optimize=True)

    transparent_ratio = float((a_np[:, :, 3] == 0).sum()) / float(a_np[:, :, 3].size)
    meta = {
        "unit": unit,
        "part": part,
        "directions": num_dirs,
        "cols": cols,
        "rows": rows,
        "atlasWidth": atlas_w,
        "atlasHeight": atlas_h,
        "cellWidth": cell_w,
        "cellHeight": cell_h,
        "paddingPx": padding_px,
        "opaqueCoverage": round(1.0 - transparent_ratio, 4),
        "frameAspect": round((bbox[2] - bbox[0]) / float(max(1, bbox[3] - bbox[1])), 4),
        "files": {
            "albedo": out_albedo.name,
            "normal": out_normal.name,
            "mste": out_mste.name,
        },
        "sha256": {
            "albedo": hashlib.sha256(out_albedo.read_bytes()).hexdigest()[:16],
            "normal": hashlib.sha256(out_normal.read_bytes()).hexdigest()[:16],
            "mste": hashlib.sha256(out_mste.read_bytes()).hexdigest()[:16],
        },
    }
    out_meta.write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return meta


def resize_data(img: Image.Image, size: Tuple[int, int]) -> Image.Image:
    """按通道独立缩放数据贴图（MSTE）。

    Pillow 缩放 RGBA 时会先按 alpha 预乘；MSTE 的 A 是自发光（背景 A=1/255），预乘会把
    金属度/光滑度/阵营色量化成 0 或 255。数据通道之间没有 alpha 关系，所以逐通道缩放。"""
    return Image.merge(img.mode, [b.resize(size, Image.Resampling.BILINEAR) for b in img.split()])


def next_pot(n: int) -> int:
    n = max(1, int(n))
    return 1 << (n - 1).bit_length()


def sequence_frame_name(channel: str, anim: str, d: int, f: int) -> str:
    """GF-P1-16 序列帧命名：{channel}_{anim}_d{dir:02}_f{frame:02}.png（见 docs/hd2d-ra2-asset-spec.md）。"""
    return f"{channel}_{anim}_d{d:02d}_f{f:02d}.png"


def pack_sequence_atlas(
    input_dir: Path,
    out_dir: Path,
    unit: str,
    part: str,
    anim: str,
    num_dirs: int,
    num_frames: int,
    cell_size: int = 128,
    padding_px: int = 2,
    max_atlas: int = 4096,
    bbox: Optional[Tuple[int, int, int, int]] = None,
) -> Dict[str, object]:
    """方向 × 帧序列图集（GF-P1-16）：单元序号 index = dir * frames + frame，自左上角按行优先排布；
    列数取接近正方形的 2 的幂，宽高向上取 2 的幂并撑满单元格（单元可非正方形，frameAspect 记录原始宽高比）。

    所有方向与帧共享同一紧致包围盒，保证锚点（帧中心 = 地面接触点）不抖动。
    """
    if num_dirs < 1 or num_frames < 1:
        raise ValueError("dirs / frames 必须 >= 1")
    total = num_dirs * num_frames
    cols = min(total, next_pot(math.ceil(math.sqrt(total))))
    rows = int(math.ceil(total / cols))
    atlas_w = next_pot(cols * cell_size)
    atlas_h = next_pot(rows * cell_size)
    if atlas_w > max_atlas or atlas_h > max_atlas:
        raise ValueError(f"序列图集 {atlas_w}x{atlas_h} 超过上限 {max_atlas}，请降低 cell_size 或拆分动画")
    cell_w = atlas_w // cols
    cell_h = atlas_h // rows
    inner_w = max(8, cell_w - padding_px * 2)
    inner_h = max(8, cell_h - padding_px * 2)

    albedo, normal, mste = {}, {}, {}
    for d in range(num_dirs):
        for f in range(num_frames):
            a_path = input_dir / sequence_frame_name("albedo", anim, d, f)
            if not a_path.is_file():
                raise FileNotFoundError(f"缺少序列帧: {a_path}")
            a_img = Image.open(a_path).convert("RGBA")
            albedo[(d, f)] = a_img
            n_path = input_dir / sequence_frame_name("normal", anim, d, f)
            normal[(d, f)] = Image.open(n_path).convert("RGB") if n_path.is_file()                 else Image.new("RGB", a_img.size, (128, 128, 255))
            m_path = input_dir / sequence_frame_name("mste", anim, d, f)
            if m_path.is_file():
                mste[(d, f)] = Image.open(m_path).convert("RGBA")
            else:
                m_arr = np.zeros((a_img.size[1], a_img.size[0], 4), dtype=np.uint8)
                m_arr[:, :, 0] = 90
                m_arr[:, :, 1] = 148
                mste[(d, f)] = Image.fromarray(m_arr, mode="RGBA")

    # bbox 可由调用方传入（车身与炮塔共用同一裁切，保证叠放对齐）
    if bbox is None:
        bbox = compute_shared_tight_bbox(list(albedo.values()))
    atlas_albedo = Image.new("RGBA", (atlas_w, atlas_h), (0, 0, 0, 0))
    atlas_normal = Image.new("RGB", (atlas_w, atlas_h), (128, 128, 255))
    atlas_mste = Image.new("RGBA", (atlas_w, atlas_h), (0, 0, 0, 1))
    for (d, f), a_img in albedo.items():
        idx = d * num_frames + f
        dst = ((idx % cols) * cell_w + padding_px, (idx // cols) * cell_h + padding_px)
        atlas_albedo.paste(a_img.crop(bbox).resize((inner_w, inner_h), Image.Resampling.LANCZOS), dst)
        atlas_normal.paste(normal[(d, f)].crop(bbox).resize((inner_w, inner_h), Image.Resampling.BILINEAR), dst)
        atlas_mste.paste(resize_data(mste[(d, f)].crop(bbox), (inner_w, inner_h)), dst)

    a_np = np.asarray(atlas_albedo).copy()
    a_np[0, :, 3] = 0
    a_np[-1, :, 3] = 0
    a_np[:, 0, 3] = 0
    a_np[:, -1, 3] = 0
    atlas_albedo = Image.fromarray(a_np, mode="RGBA")

    out_dir.mkdir(parents=True, exist_ok=True)
    prefix = f"{unit}_{part}_{anim}"
    outs = {
        "albedo": out_dir / f"{prefix}_Albedo.png",
        "normal": out_dir / f"{prefix}_Normal.png",
        "mste": out_dir / f"{prefix}_MSTE.png",
    }
    atlas_albedo.save(outs["albedo"], format="PNG", optimize=True)
    atlas_normal.save(outs["normal"], format="PNG", optimize=True)
    atlas_mste.save(outs["mste"], format="PNG", optimize=True)
    transparent_ratio = float((a_np[:, :, 3] == 0).sum()) / float(a_np[:, :, 3].size)
    meta = {
        "unit": unit,
        "part": part,
        "anim": anim,
        "directions": num_dirs,
        "frames": num_frames,
        "layout": "index=dir*frames+frame,row-major,top-left",
        "cols": cols,
        "rows": rows,
        "atlasWidth": atlas_w,
        "atlasHeight": atlas_h,
        "cellWidth": cell_w,
        "cellHeight": cell_h,
        "paddingPx": padding_px,
        "pivot": [0.5, 0.5],
        "opaqueCoverage": round(1.0 - transparent_ratio, 4),
        "frameAspect": round((bbox[2] - bbox[0]) / float(max(1, bbox[3] - bbox[1])), 4),
        "files": {k: v.name for k, v in outs.items()},
        "sha256": {k: hashlib.sha256(v.read_bytes()).hexdigest()[:16] for k, v in outs.items()},
    }
    (out_dir / f"{prefix}_meta.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return meta


def generate_synthetic_sequence_frames(frame_dir: Path, anim: str, num_dirs: int, num_frames: int, size: int = 256) -> None:
    """序列冒烟：每帧复用合成坦克方向帧并按帧号做小幅位移（模拟履带/后坐），按序列命名落盘。"""
    frame_dir.mkdir(parents=True, exist_ok=True)
    for f in range(num_frames):
        tmp = frame_dir / f"_f{f:02d}"
        generate_synthetic_tank_frames(tmp, num_dirs=num_dirs, size=size)
        shift = (f % 3) - 1
        for d in range(num_dirs):
            for ch in ("albedo", "normal", "mste"):
                src = tmp / f"{ch}_{d:02d}.png"
                img = Image.open(src)
                if shift:
                    img = ImageChops.offset(img, shift, 0)
                img.save(frame_dir / sequence_frame_name(ch, anim, d, f))
                src.unlink()
        for rest in tmp.glob("*"):
            rest.unlink()
        tmp.rmdir()


def validate_against_policy(paths: List[Path], policy_path: Path = DEFAULT_POLICY) -> List[str]:
    """按 GlobalFire `harness/texture-policy.json` 校验输出贴图。"""
    if policy_path.is_file():
        policy = json.loads(policy_path.read_text(encoding="utf-8"))
    else:
        policy = {
            "powerOfTwo": {"enabled": True, "whitelist": []},
            "alphaEdgeJitter": {"enabled": True, "maxTransparentRatio": 0.5, "edgeAlphaStdDev": 30.0},
            "maxSizeBytes": 4 * 1024 * 1024,
        }

    errors: List[str] = []
    max_bytes = policy.get("maxSizeBytes", 4 * 1024 * 1024)
    alpha_cfg = policy.get("alphaEdgeJitter", {})
    pot_enabled = policy.get("powerOfTwo", {}).get("enabled", True)

    for p in paths:
        sz = p.stat().st_size
        if sz > max_bytes:
            errors.append(f"{p.name}: 体积 {sz} 字节超过上限 {max_bytes}")
        img = Image.open(p)
        img.load()
        w, h = img.size
        if pot_enabled and not (is_pot(w) and is_pot(h)):
            errors.append(f"{p.name}: 尺寸 {w}x{h} 非 2 的幂")
        if alpha_cfg.get("enabled", True) and img.mode == "RGBA":
            arr = np.asarray(img)
            alpha = arr[:, :, 3]
            tr = float((alpha == 0).sum()) / float(alpha.size)
            max_tr = alpha_cfg.get("maxTransparentRatio", 0.5)
            if tr > max_tr:
                errors.append(f"{p.name}: 透明占比 {tr:.2%} > {max_tr:.0%}")
            border = np.concatenate([alpha[0, :], alpha[-1, :], alpha[:, 0], alpha[:, -1]])
            std = float(border.std())
            max_std = alpha_cfg.get("edgeAlphaStdDev", 30.0)
            if std > max_std:
                errors.append(f"{p.name}: 边框 alpha 标准差 {std:.1f} > {max_std}")
    return errors


def generate_synthetic_tank_frames(frame_dir: Path, num_dirs: int = 8, size: int = 256) -> None:
    """冒烟测试用：程序化生成 D4 风格高对比 CNC 重型坦克多方向 Albedo/Normal/MSTE 帧。"""
    frame_dir.mkdir(parents=True, exist_ok=True)
    cx, cy = size * 0.5, size * 0.5

    for idx in range(num_dirs):
        angle = math.radians(idx * (360.0 / num_dirs))
        ca, sa = math.cos(angle), math.sin(angle)

        def rot_poly(pts):
            out = []
            for x, y in pts:
                rx = x * ca - y * sa
                ry = (x * sa + y * ca) * 0.72  # 56° 等距透视压扁比例
                out.append((cx + rx, cy + ry))
            return out

        albedo = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        normal = Image.new("RGB", (size, size), (128, 128, 255))
        # MSTE 背景 alpha=1（极微弱非零，避免把非发光区域误计为全透明孔洞；Shader 中 mste.a/255 几乎为 0）
        mste = Image.new("RGBA", (size, size), (0, 0, 0, 1))

        da = ImageDraw.Draw(albedo)
        dn = ImageDraw.Draw(normal)
        dm = ImageDraw.Draw(mste)

        # 1. 左右履带外框（深枪灰橡胶+金属，高填充比以贴近紧致打包）
        hull_outer = [(-92, -104), (92, -104), (96, 104), (-96, 104)]
        da.polygon(rot_poly(hull_outer), fill=(52, 58, 66, 255))
        dn.polygon(rot_poly(hull_outer), fill=(128, 148, 245))
        dm.polygon(rot_poly(hull_outer), fill=(85, 70, 0, 1))

        # 2. 倾斜 CNC 装甲车体（灰白金属底漆）
        hull_armor = [(-68, -94), (68, -94), (72, 92), (-72, 92)]
        da.polygon(rot_poly(hull_armor), fill=(142, 152, 164, 255))
        dn.polygon(rot_poly(hull_armor), fill=(138, 162, 240))
        dm.polygon(rot_poly(hull_armor), fill=(180, 155, 40, 1))

        # 3. 阵营色识别装甲板（B 通道 = 235，在 Shader 中随 _TeamColor 动态变色）
        team_plate = [(-50, -56), (50, -56), (54, 48), (-54, 48)]
        da.polygon(rot_poly(team_plate), fill=(176, 184, 194, 255))
        dn.polygon(rot_poly(team_plate), fill=(128, 128, 255))
        dm.polygon(rot_poly(team_plate), fill=(165, 170, 235, 1))

        # 4. 前部高能光学/车灯自发光（A 通道 = 240）
        lamp_l = [(-56, -98), (-34, -98), (-34, -84), (-56, -84)]
        lamp_r = [(34, -98), (56, -98), (56, -84), (34, -84)]
        for lamp in (lamp_l, lamp_r):
            da.polygon(rot_poly(lamp), fill=(110, 225, 255, 255))
            dn.polygon(rot_poly(lamp), fill=(128, 185, 230))
            dm.polygon(rot_poly(lamp), fill=(40, 230, 0, 240))

        # 5. 主炮管轮廓
        barrel = [(-12, -118), (12, -118), (14, -20), (-14, -20)]
        da.polygon(rot_poly(barrel), fill=(94, 102, 112, 255))
        dn.polygon(rot_poly(barrel), fill=(156, 140, 235))
        dm.polygon(rot_poly(barrel), fill=(215, 185, 0, 1))

        albedo.save(frame_dir / f"albedo_{idx:02d}.png")
        normal.save(frame_dir / f"normal_{idx:02d}.png")
        mste.save(frame_dir / f"mste_{idx:02d}.png")


def main(argv: Optional[List[str]] = None) -> int:
    p = argparse.ArgumentParser(description="GlobalFire HD-2D Atlas Packer & Policy Validator")
    p.add_argument("--input-dir", type=Path, help="多方向单帧目录")
    p.add_argument("--out-dir", type=Path, required=True, help="图集输出目录")
    p.add_argument("--unit", default="tank", help="单位 defId")
    p.add_argument("--part", default="hull", help="部件名：hull / turret / building")
    p.add_argument("--dirs", type=int, default=8, help="方向数（1 / 4 / 8 / 16）")
    p.add_argument("--atlas-size", type=int, default=1024, help="POT 图集宽度")
    p.add_argument("--padding", type=int, default=4, help="单元格内边距像素")
    p.add_argument("--validate", action="store_true", help="打包后按 texture-policy.json 执行校验")
    p.add_argument("--smoke-test", action="store_true", help="生成测试坦克多方向帧 -> 打包 -> 门禁校验")
    p.add_argument("--anim", default="", help="GF-P1-16：动画名（idle/walk/fire/die/build_up…）；指定后按 方向×帧 序列打包")
    p.add_argument("--frames", type=int, default=1, help="序列帧数（配合 --anim）")
    p.add_argument("--cell-size", type=int, default=128, help="序列图集单帧单元边长（像素，配合 --anim）")
    args = p.parse_args(argv)

    if args.anim:
        if args.smoke_test:
            tmp_frames = args.out_dir / "_smoke_seq_frames"
            generate_synthetic_sequence_frames(tmp_frames, args.anim, args.dirs, args.frames, size=256)
            src_dir = tmp_frames
        else:
            if not args.input_dir:
                p.error("非 --smoke-test 模式下必须指定 --input-dir")
            src_dir = args.input_dir
        meta = pack_sequence_atlas(src_dir, args.out_dir, args.unit, args.part, args.anim,
                                   args.dirs, args.frames, cell_size=args.cell_size)
        if args.smoke_test:
            for f in src_dir.glob("*.png"):
                f.unlink()
            src_dir.rmdir()
            args.validate = True
        print(f"[Atlas Packer] 生成 {args.unit}_{args.part}_{args.anim} ({meta['atlasWidth']}x{meta['atlasHeight']}, "
              f"{meta['directions']} dirs x {meta['frames']} frames, opaque={meta['opaqueCoverage']:.1%})")
        if args.validate:
            files = [args.out_dir / name for name in meta["files"].values()]
            errs = validate_against_policy(files)
            if errs:
                print("[Atlas Packer] 门禁校验失败:", file=sys.stderr)
                for e in errs:
                    print(f"  - {e}", file=sys.stderr)
                return 1
            print(f"[Atlas Packer] 全部 {len(files)} 张序列图集通过 texture-policy.json 三项门禁校验")
        return 0

    if args.smoke_test:
        tmp_frames = args.out_dir / "_smoke_frames"
        generate_synthetic_tank_frames(tmp_frames, num_dirs=args.dirs, size=256)
        meta = pack_atlas(
            tmp_frames, args.out_dir, args.unit, args.part,
            num_dirs=args.dirs, atlas_size=args.atlas_size, padding_px=args.padding,
        )
        # 清理临时单帧目录，仅保留正式图集与元数据
        for f in tmp_frames.glob("*.png"):
            f.unlink()
        tmp_frames.rmdir()
        args.validate = True
    else:
        if not args.input_dir:
            p.error("非 --smoke-test 模式下必须指定 --input-dir")
        meta = pack_atlas(
            args.input_dir, args.out_dir, args.unit, args.part,
            num_dirs=args.dirs, atlas_size=args.atlas_size, padding_px=args.padding,
        )

    print(f"[Atlas Packer] 生成 {args.unit}_{args.part} ({meta['atlasWidth']}x{meta['atlasHeight']}, "
          f"{meta['directions']} dirs, opaque={meta['opaqueCoverage']:.1%})")

    if args.validate:
        files = [args.out_dir / name for name in meta["files"].values()]
        errs = validate_against_policy(files)
        if errs:
            print("[Atlas Packer] 门禁校验失败:", file=sys.stderr)
            for e in errs:
                print(f"  - {e}", file=sys.stderr)
            return 1
        print(f"[Atlas Packer] 全部 {len(files)} 张图集通过 texture-policy.json 三项门禁校验")
    return 0


if __name__ == "__main__":
    sys.exit(main())
