"""由灰模规格 JSON 生成单个定义的灰模母版 .blend（Blender 无头）。

    blender --background --factory-startup --python tools/art/blender/gf_make_greybox_master.py -- \
        --spec /tmp/ra2_grizzly_greybox.json --out art/masters/ra2_grizzly/ra2_grizzly_master.blend

结构与模板一致（GF_Rig / 部件集合 / GF_Attach / GF_Ref / 阴影捕捉 / AOV / 合成器 / GF_README），并额外包含：
- 每个图元一个物体 '<part>_<idx>_<kind>'，挂在 GF_Part_<part> 下；材质 GF_Greybox 读对象属性（可 K 帧）。
- 全部动画按时间轴区间 K 帧（常量插值），marker '<part>:<anim>'，场景属性 gf_anims。
- 挂点空物体 ATT_<part>_<name>。
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gf_master_lib as gl  # noqa: E402
import bmesh  # noqa: E402
import bpy  # noqa: E402

_MESHES = {}


def unit_mesh(kind):
    if kind in _MESHES:
        return _MESHES[kind]
    me = bpy.data.meshes.new(f"GF_unit_{kind}")
    bm = bmesh.new()
    if kind == "box":
        bmesh.ops.create_cube(bm, size=2.0)
    elif kind == "cyl":
        bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=20, radius1=1.0, radius2=1.0, depth=2.0)
    else:
        bmesh.ops.create_uvsphere(bm, u_segments=20, v_segments=10, radius=1.0)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(bpy.data.materials[gl.GREYBOX_MAT])
    if kind == "sph":
        for poly in me.polygons:
            poly.use_smooth = True
    _MESHES[kind] = me
    return me


def prim_scale(p):
    h = p["h"]
    if p["kind"] == "cyl":
        return (h[0], h[0], h[2])
    return tuple(h)


def lin(c):
    return [gl.srgb_to_linear(x) for x in c]


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    spec = json.loads(Path(argv[argv.index("--spec") + 1]).read_text(encoding="utf-8"))
    out = Path(argv[argv.index("--out") + 1])
    scene = gl.reset_scene()
    for c in gl.COLLECTIONS:
        gl.ensure_collection(c)
    parts = spec["parts"]
    root, cam, sun = gl.build_rig(scene, ortho_scale=parts[0]["orthoScale"])
    gl.build_shadow_catcher()
    gl.build_reference(spec.get("footprint") or (1, 1), parts[0]["orthoScale"])
    gl.ensure_master_group()
    mat = gl.ensure_greybox_material()
    gl.ensure_view_layer_passes(scene)
    layout = gl.layout_anims(parts)
    did = spec["defId"]
    part_roots = {}
    for part in parts:
        pname = part["part"]
        col = bpy.data.collections[gl.PART_COLLECTIONS[pname]]
        pr = bpy.data.objects.new(f"GF_Part_{pname}", None)
        pr.empty_display_size = 0.3
        pr.parent = root
        col.objects.link(pr)
        part_roots[pname] = pr
        anims = spec["prims"][pname]
        first = anims[part["anims"][0]["name"]][0]
        objs = []
        for i, p in enumerate(first):
            ob = bpy.data.objects.new(f"{pname}_{i:02d}_{p['kind']}", unit_mesh(p["kind"]))
            ob.parent = pr
            col.objects.link(ob)
            objs.append(ob)
        for a in layout[pname]:
            frames = anims[a["name"]]
            for f, prims in enumerate(frames):
                t = a["start"] + f * a["step"]
                if len(prims) != len(objs):
                    raise RuntimeError(f"{did}/{pname}/{a['name']} 第 {f} 帧图元数 {len(prims)} != {len(objs)}")
                for ob, p in zip(objs, prims):
                    ob.location = p["c"]
                    ob.scale = prim_scale(p)
                    ob["gf_color"] = lin(p["color"])
                    ob["gf_metal"] = p["metal"]
                    ob["gf_smooth"] = p["smooth"]
                    ob["gf_team"] = p["team"]
                    ob["gf_emit"] = p["emit"]
                    ob.keyframe_insert("location", frame=t)
                    ob.keyframe_insert("scale", frame=t)
                    for k in ("gf_color", "gf_metal", "gf_smooth", "gf_team", "gf_emit"):
                        ob.keyframe_insert(f'["{k}"]', frame=t)
        for ob in objs:
            act = ob.animation_data.action
            act.name = f"GF_{did}_{ob.name}"
            for fc in act.fcurves:
                for kp in fc.keyframe_points:
                    kp.interpolation = "CONSTANT"
    att_col = bpy.data.collections["GF_Attach"]
    for a in spec["attachments"]:
        e = bpy.data.objects.new(f"ATT_{a['part']}_{a['name']}", None)
        e.empty_display_type = "SPHERE"
        e.empty_display_size = 0.06
        e.parent = part_roots.get(a["part"], root)
        e.location = a["location"]
        att_col.objects.link(e)
    gl.build_compositor(scene, "//bake_frames/", with_shadow=True, with_preview=False)
    gl.set_scene_meta(scene, {
        "gf_spec_version": gl.SPEC_VERSION,
        "gf_def_id": did,
        "gf_kind": spec["kind"],
        "gf_side": spec["side"],
        "gf_stage": "greybox",
        "gf_footprint": spec.get("footprint") or [],
        "gf_pitch_deg": gl.PITCH_DEG,
        "gf_yaw_deg": gl.YAW_DEG,
        "gf_wu_per_m": gl.WU_PER_M,
        "gf_sun_euler_unity": list(gl.SUN_EULER_UNITY),
        "gf_parts": [{k: v for k, v in p.items() if k != "anims"} for p in parts],
        "gf_anims": layout,
        "gf_action_naming": "GF_{defId}_{objectName}",
        "gf_source": spec["source"],
    })
    gl.write_readme()
    scene.frame_set(1)
    out.parent.mkdir(parents=True, exist_ok=True)
    gl.save(out.resolve())
    print(f"[GF Greybox] {did}: parts={[p['part'] for p in parts]} frames={scene.frame_end} -> {out}")


main()
