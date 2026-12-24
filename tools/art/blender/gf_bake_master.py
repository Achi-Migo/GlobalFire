"""从正式美术母版 .blend 烘焙 方向 × 动画帧 × 通道 的原始单帧（Blender 无头）。

一般不直接调用，统一走：python3 -B tools/art/art_pipeline.py bake --def <defId>
    blender --background <master.blend> --python tools/art/blender/gf_bake_master.py -- \
        --out build/art/raw/<defId> --spec build/art/specs/<defId>_bake.json [--samples 16] [--scale 1.0] [--no-shadow]

输出 <out>/<part>/{albedo|normal|mst|emit|alpha|ao|shadow}_<anim>_dNN_fNN.png 与 <out>/bake_info.json（挂点投影等）。
相机/太阳/通道由 gf_master_lib 重建，母版里被改动的 GF_Rig 不会影响结果（保证与游戏投影一致）。
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gf_master_lib as gl  # noqa: E402
import bpy  # noqa: E402
from bpy_extras.object_utils import world_to_camera_view  # noqa: E402

CHANNELS = ["albedo", "normal", "mst", "emit", "alpha", "ao", "shadow"]


def arg(argv, name, default=None):
    return argv[argv.index(name) + 1] if name in argv else default


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    out_root = Path(arg(argv, "--out")).resolve()
    spec = json.loads(Path(arg(argv, "--spec")).read_text(encoding="utf-8"))
    samples = int(arg(argv, "--samples", "16"))
    scale = float(arg(argv, "--scale", "1.0"))
    with_shadow = "--no-shadow" not in argv
    only_anim = arg(argv, "--only-anim")
    scene = bpy.context.scene
    errors = []
    if gl.get_scene_json(scene, "gf_spec_version") != gl.SPEC_VERSION:
        errors.append(f"母版 gf_spec_version={scene.get('gf_spec_version')} != {gl.SPEC_VERSION}")
    if scene.get("gf_def_id") != spec["defId"]:
        errors.append(f"母版 gf_def_id={scene.get('gf_def_id')} != {spec['defId']}")
    layout = gl.get_scene_json(scene, "gf_anims", {}) or {}
    for part in spec["parts"]:
        have = {a["name"]: a for a in layout.get(part["part"], [])}
        for a in part["anims"]:
            h = have.get(a["name"])
            if h is None:
                errors.append(f"母版缺少动画区间 {part['part']}:{a['name']}（时间轴 marker + gf_anims）")
            elif int(h["frames"]) != int(a["frames"]):
                errors.append(f"{part['part']}:{a['name']} 帧数 {h['frames']} != 规格 {a['frames']}")
    if errors:
        for e in errors:
            print("[GF Bake] ERROR " + e)
        sys.exit(2)

    # 统一渲染设置与相机（以库为准，防止母版被误改）
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = False
    scene.cycles.seed = 0
    scene.cycles.use_animated_seed = False
    scene.render.film_transparent = True
    scene.view_settings.view_transform = "Raw"
    scene.view_settings.look = "None"
    scene.render.use_compositing = True
    root, cam, sun = gl.build_rig(scene)
    ng = bpy.data.node_groups.get(gl.MASTER_GROUP)
    if ng is not None:
        gl.ensure_group_ao(ng)
    gl.ensure_view_layer_passes(scene)
    info = {"defId": spec["defId"], "blender": bpy.app.version_string, "samples": samples, "scale": scale,
            "master": bpy.data.filepath, "stage": scene.get("gf_stage", "unknown"), "parts": {},
            "provenance": gl.get_scene_json(scene, "gf_provenance", None)}
    part_cols = {p: bpy.data.collections.get(c) for p, c in gl.PART_COLLECTIONS.items()}
    atts = [o for o in bpy.data.objects if o.name.startswith("ATT_")]
    for part in spec["parts"]:
        pname = part["part"]
        for p, col in part_cols.items():
            if col is not None:
                col.hide_render = (p != pname)
        size = max(16, int(round(part["frameSize"] * scale)))
        scene.render.resolution_x = size
        scene.render.resolution_y = size
        scene.render.resolution_percentage = 100
        cam.data.ortho_scale = float(part["orthoScale"])
        pdir = out_root / pname
        pdir.mkdir(parents=True, exist_ok=True)
        outs = gl.build_compositor(scene, pdir, with_shadow=with_shadow)
        have = {a["name"]: a for a in layout[pname]}
        pinfo = {"frameSize": size, "orthoScale": part["orthoScale"], "dirs": part["dirs"], "anims": {}, "attachments": {}}
        for a in part["anims"]:
            if only_anim and a["name"] != only_anim:
                continue
            h = have[a["name"]]
            step = int(h.get("step", 1))
            for f in range(int(a["frames"])):
                tl = int(h["start"]) + f * step
                for d in range(int(part["dirs"])):
                    root.rotation_euler = (0.0, 0.0, -math.radians(d * 360.0 / part["dirs"]))
                    scene.frame_set(tl)
                    for ch, node in outs.items():
                        node.file_slots[0].path = f"{ch}_{a['name']}_d{d:02d}_f{f:02d}_"
                    bpy.ops.render.render(write_still=False)
                    for ch in outs:
                        src = pdir / f"{ch}_{a['name']}_d{d:02d}_f{f:02d}_{tl:04d}.png"
                        dst = pdir / f"{ch}_{a['name']}_d{d:02d}_f{f:02d}.png"
                        if src.exists():
                            src.replace(dst)
                        else:
                            raise RuntimeError(f"缺少渲染输出 {src}")
            pinfo["anims"][a["name"]] = {"frames": a["frames"], "fps": a["fps"], "start": h["start"], "step": step}
        # 挂点：在该部件首个动画第 0 帧、每个方向投影到精灵平面（帧中心为原点，单位：Unity 世界单位，x 右 y 上）
        first = part["anims"][0]["name"]
        scene.frame_set(int(have[first]["start"]))
        k = float(part["orthoScale"]) * gl.WU_PER_M
        for o in atts:
            if not o.name.startswith(f"ATT_{pname}_"):
                continue
            per_dir = []
            for d in range(int(part["dirs"])):
                root.rotation_euler = (0.0, 0.0, -math.radians(d * 360.0 / part["dirs"]))
                bpy.context.view_layer.update()
                uvw = world_to_camera_view(scene, cam, o.matrix_world.translation)
                per_dir.append([round((uvw.x - 0.5) * k, 3), round((uvw.y - 0.5) * k, 3)])
            pinfo["attachments"][o.name[len(f"ATT_{pname}_"):]] = per_dir
        root.rotation_euler = (0.0, 0.0, 0.0)
        info["parts"][pname] = pinfo
        print(f"[GF Bake] {spec['defId']}/{pname}: {sum(v['frames'] for v in pinfo['anims'].values())} 帧 x {part['dirs']} 方向 @ {size}px")
    for col in part_cols.values():
        if col is not None:
            col.hide_render = False
    (out_root / "bake_info.json").write_text(json.dumps(info, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[GF Bake] done -> {out_root}")


main()
