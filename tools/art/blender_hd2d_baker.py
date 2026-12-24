#!/usr/bin/env python3
"""GlobalFire HD-2D Blender 离线批量烘培脚本（D4 母版 -> 8/16 方向三通道图集）。

在 Blender CLI 无头模式下对 3D 资产执行正交多角度烘培，输出：
  1. albedo_XX.png  —— 无烘焙黑影、无光照干扰的纯净基础色（RGBA 透明背景）
  2. normal_XX.png  —— 相机/切线空间法线贴图（供 URP ForwardLit 实时受光）
  3. mste_XX.png    —— 4 通道 PBR 遮罩（R=Metallic, G=Smoothness, B=TeamMask, A=Emissive）

用法示例：
    blender --background tank_d4.blend --python tools/art/blender_hd2d_baker.py -- \
        --unit tank --part hull --dirs 16 --pitch 56 --size 256 \
        --out build/hd2d_frames/tank_hull --pack Assets/Art/Units/tank

GF-P1-16 序列帧（红警2 经典资产规格，见 docs/hd2d-ra2-asset-spec.md 与 tools/art/hd2d_ra2_asset_manifest.json）：
    blender --background gi.blend --python tools/art/blender_hd2d_baker.py -- \
        --unit ra2_gi --part body --dirs 8 --size 128 --ortho-scale 1.6 \
        --anim walk --frames 6 --frame-start 1 --out build/hd2d_frames/ra2_gi_body \
        --pack Assets/Art/Units/ra2_gi --cell-size 128
  输出命名：{channel}_{anim}_d{dir:02}_f{frame:02}.png；打包为 {defId}_{part}_{anim}_{Albedo|Normal|MSTE}.png。
"""
import argparse
import math
import os
import subprocess
import sys
from pathlib import Path


def parse_args():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1:]
    else:
        argv = []

    p = argparse.ArgumentParser(description="GlobalFire HD-2D Blender Multi-Direction Baker")
    p.add_argument("--unit", required=True, help="单位 defId，例如 tank / hq / tesla")
    p.add_argument("--part", default="hull", choices=["hull", "turret", "building", "body"],
                   help="拆件类型：hull（车身）、turret（炮塔）、building（建筑）或 body（步兵整体）")
    p.add_argument("--dirs", type=int, default=16, choices=[1, 4, 8, 16],
                   help="方向数：建筑=1/4，步兵=8，载具车身/炮塔=16")
    p.add_argument("--pitch", type=float, default=56.0,
                   help="俯视角（度），默认 56° 对齐 GlobalFire BattleFeedback 默认相机，SliceMode 用 38°")
    p.add_argument("--ortho-scale", type=float, default=4.2,
                   help="正交相机视野尺度（米）")
    p.add_argument("--size", type=int, default=256,
                   help="单帧渲染分辨率（正方形像素，建议 256）")
    p.add_argument("--out", required=True, help="单帧输出目录")
    p.add_argument("--pack", default="", help="可选：渲染完成后自动调用 atlas_packer.py 输出图集到此目录")
    p.add_argument("--atlas-size", type=int, default=1024, help="打包后的 POT 图集尺寸")
    p.add_argument("--anim", default="", help="GF-P1-16：动画名（idle/walk/fire/die/build_up…）；为空时保持旧的单帧多方向输出")
    p.add_argument("--frames", type=int, default=1, help="动画帧数（配合 --anim）")
    p.add_argument("--frame-start", type=int, default=1, help="该动画在 .blend 时间轴上的起始帧（配合 --anim）")
    p.add_argument("--cell-size", type=int, default=128, help="序列图集单元边长（配合 --anim 与 --pack）")
    return p.parse_args(argv)


def frame_targets(args):
    """返回 [(timeline_frame, dir_idx, anim_frame, legacy_index)]；序列模式按 帧 → 方向 顺序渲染。"""
    out = []
    frames = max(1, args.frames) if args.anim else 1
    for f in range(frames):
        for d in range(args.dirs):
            if args.anim:
                out.append((args.frame_start + f, d, f, None))
            else:
                out.append((d, d, 0, d))
    return out


def output_name(prefix: str, args, d: int, f: int) -> str:
    """单帧文件名：序列模式 {channel}_{anim}_d{dir:02}_f{frame:02}.png，否则 {channel}_{dir:02}.png。"""
    if args.anim:
        return f"{prefix}{args.anim}_d{d:02d}_f{f:02d}.png"
    return f"{prefix}{d:02d}.png"


def run_blender_bake(args):
    try:
        import bpy
        import mathutils
    except ImportError as exc:
        raise RuntimeError(
            "此脚本需通过 Blender CLI 运行：blender --background model.blend --python tools/art/blender_hd2d_baker.py -- ..."
        ) from exc

    scene = bpy.context.scene
    out_dir = Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)

    # 1. 基础渲染配置：透明背景、无静态阴影地板、Eevee/Cycles 均兼容
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 16
    scene.cycles.use_denoising = True
    scene.render.film_transparent = True
    scene.render.resolution_x = args.size
    scene.render.resolution_y = args.size
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.view_settings.view_transform = "Standard"

    # 2. 按拆件过滤可见性（Hull / Turret 集合隔离）
    for col in bpy.data.collections:
        low = col.name.lower()
        if args.part == "hull" and "turret" in low:
            col.hide_render = True
        elif args.part == "turret" and ("hull" in low or "body" in low):
            col.hide_render = True
        elif low in ("floor", "ground", "shadowcatcher", "studio_floor"):
            # 严格遵守 visual-contract.json：禁止将静态黑影或地板烘培进单位基础精灵
            col.hide_render = True

    # 3. 创建/定位正交烘培相机与旋转枢轴
    pivot = bpy.data.objects.get("GF_BakePivot")
    if pivot is None:
        pivot = bpy.data.objects.new("GF_BakePivot", None)
        scene.collection.objects.link(pivot)
    pivot.location = (0.0, 0.0, 0.0)

    cam_data = bpy.data.cameras.new("GF_BakeCamera")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = args.ortho_scale
    cam_data.clip_start = 0.1
    cam_data.clip_end = 100.0
    cam_obj = bpy.data.objects.new("GF_BakeCamera", cam_data)
    scene.collection.objects.link(cam_obj)
    cam_obj.parent = pivot

    dist = 20.0
    pitch_rad = math.radians(args.pitch)
    cam_obj.location = (0.0, -dist * math.cos(pitch_rad), dist * math.sin(pitch_rad))
    direction = mathutils.Vector((0.0, 0.0, 0.0)) - cam_obj.location
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam_obj

    # 4. 启用合成节点分别导出 Diffuse Color (Albedo) 与 Normal 通道
    view_layer = scene.view_layers[0]
    view_layer.use_pass_diffuse_color = True
    view_layer.use_pass_normal = True
    view_layer.use_pass_emit = True

    scene.use_nodes = True
    tree = scene.node_tree
    tree.nodes.clear()

    rl = tree.nodes.new("CompositorNodeRLayers")
    comp = tree.nodes.new("CompositorNodeComposite")

    # Albedo 输出（纯基础色 + 原始 Alpha，无静态光照/黑影）
    albedo_alpha = tree.nodes.new("CompositorNodeSetAlpha")
    albedo_alpha.mode = "REPLACE_ALPHA"
    tree.links.new(rl.outputs["DiffCol"], albedo_alpha.inputs["Image"])
    tree.links.new(rl.outputs["Alpha"], albedo_alpha.inputs["Alpha"])

    albedo_out = tree.nodes.new("CompositorNodeOutputFile")
    albedo_out.base_path = str(out_dir)
    albedo_out.format.file_format = "PNG"
    albedo_out.format.color_mode = "RGBA"
    albedo_out.file_slots[0].path = "albedo_"
    tree.links.new(albedo_alpha.outputs["Image"], albedo_out.inputs[0])

    # Normal 输出（世界法线映射至 [0,1]；后续由 atlas_packer 转为切线空间或直接使用）
    norm_mul = tree.nodes.new("CompositorNodeMixRGB")
    norm_mul.blend_type = "MULTIPLY"
    norm_mul.inputs[2].default_value = (0.5, 0.5, 0.5, 1.0)
    tree.links.new(rl.outputs["Normal"], norm_mul.inputs[1])

    norm_add = tree.nodes.new("CompositorNodeMixRGB")
    norm_add.blend_type = "ADD"
    norm_add.inputs[2].default_value = (0.5, 0.5, 0.5, 1.0)
    tree.links.new(norm_mul.outputs["Image"], norm_add.inputs[1])

    norm_out = tree.nodes.new("CompositorNodeOutputFile")
    norm_out.base_path = str(out_dir)
    norm_out.format.file_format = "PNG"
    norm_out.format.color_mode = "RGB"
    norm_out.file_slots[0].path = "normal_"
    tree.links.new(norm_add.outputs["Image"], norm_out.inputs[0])

    # Emissive 辅助输出（结合材质自定义 AOV 合成 MSTE）
    emit_out = tree.nodes.new("CompositorNodeOutputFile")
    emit_out.base_path = str(out_dir)
    emit_out.format.file_format = "PNG"
    emit_out.format.color_mode = "RGBA"
    emit_out.file_slots[0].path = "emit_"
    tree.links.new(rl.outputs["Emit"], emit_out.inputs[0])

    tree.links.new(albedo_alpha.outputs["Image"], comp.inputs["Image"])

    # 5. 逐方向旋转烘培（顺时针：0 = 北 +Z，符合 Unity FacingAngle 约定）
    #    模型俯视顺时针转 angle 等价于相机枢轴逆时针转 angle（+angle）。旧版用 -angle 会把东/西方向镜像（2026-12-24 修正，
    #    与 gen_ra2_procedural_sprites.py / tools/art/blender/gf_bake_master.py 一致：方向 4 = 朝东 = 画面向右）。
    #    新的正式母版请使用 tools/art/art_pipeline.py（读取 AOV 通道，输出完整 MSTE）。
    step_deg = 360.0 / float(args.dirs)
    for timeline_frame, idx, anim_frame, _ in frame_targets(args):
        angle_deg = idx * step_deg
        pivot.rotation_euler = (0.0, 0.0, math.radians(angle_deg))
        scene.frame_set(timeline_frame)
        bpy.ops.render.render(write_still=False)

        # 规范化 Blender 自动追加的四位帧号文件名（例如 albedo_0000.png -> albedo_00.png / albedo_walk_d00_f00.png）
        for prefix in ("albedo_", "normal_", "emit_"):
            src = out_dir / f"{prefix}{timeline_frame:04d}.png"
            dst = out_dir / output_name(prefix, args, idx, anim_frame)
            if src.exists():
                src.replace(dst)

    label = f"{args.anim} x{args.frames} 帧 " if args.anim else ""
    print(f"[GF Baker] 完成 {args.unit}/{args.part} {label}共 {args.dirs} 方向渲染 -> {out_dir}")

    if args.pack:
        packer = Path(__file__).resolve().parent / "atlas_packer.py"
        cmd = [
            sys.executable, str(packer),
            "--input-dir", str(out_dir),
            "--out-dir", str(Path(args.pack).resolve()),
            "--unit", args.unit,
            "--part", args.part,
            "--dirs", str(args.dirs),
            "--atlas-size", str(args.atlas_size),
            "--validate",
        ]
        if args.anim:
            cmd += ["--anim", args.anim, "--frames", str(args.frames), "--cell-size", str(args.cell_size)]
        subprocess.run(cmd, check=True)


if __name__ == "__main__":
    run_blender_bake(parse_args())
