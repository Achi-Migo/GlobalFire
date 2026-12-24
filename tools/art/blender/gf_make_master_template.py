"""生成 GlobalFire 正式美术母版模板 .blend（Blender 无头）。

    blender --background --factory-startup --python tools/art/blender/gf_make_master_template.py -- \
        --out art/masters/_template/gf_master_template.blend

模板内容：GF_Rig（与游戏一致的红警2式 2:1 斜视角正交相机（俯角 30°、偏航 45°） + 太阳）、标准集合、GF_MasterSurface 节点组与示例材质、
Cycles AOV 通道（albedo/normal/mst/emit/alpha）+ 阴影捕捉 + 合成器文件输出、GF_README 文本、单位/尺度。
可重复生成：同一 Blender 版本下内容一致（.blend 二进制本身含时间戳，不做字节级比较）。
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gf_master_lib as gl  # noqa: E402
import bpy  # noqa: E402


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = Path(argv[argv.index("--out") + 1]) if "--out" in argv else Path("art/masters/_template/gf_master_template.blend")
    scene = gl.reset_scene()
    for c in gl.COLLECTIONS:
        gl.ensure_collection(c)
    root, cam, sun = gl.build_rig(scene, ortho_scale=4.2)
    for part, cname in gl.PART_COLLECTIONS.items():
        pr = bpy.data.objects.new(f"GF_Part_{part}", None)
        pr.empty_display_size = 0.3
        pr.parent = root
        bpy.data.collections[cname].objects.link(pr)
    gl.build_shadow_catcher()
    gl.build_reference((1, 1), 4.2)
    gl.ensure_master_group()
    gl.ensure_greybox_material()
    ex = bpy.data.materials.new("GF_Example_Material")
    ex.use_nodes = True
    nt = ex.node_tree
    nt.nodes.clear()
    o = nt.nodes.new("ShaderNodeOutputMaterial")
    g = nt.nodes.new("ShaderNodeGroup")
    g.node_tree = bpy.data.node_groups[gl.MASTER_GROUP]
    nt.links.new(g.outputs["BSDF"], o.inputs["Surface"])
    ex.use_fake_user = True
    gl.ensure_view_layer_passes(scene)
    gl.build_compositor(scene, "//bake_frames/", with_shadow=True, with_preview=True)
    gl.set_scene_meta(scene, {
        "gf_spec_version": gl.SPEC_VERSION,
        "gf_def_id": "_template",
        "gf_kind": "template",
        "gf_stage": "template",
        "gf_pitch_deg": gl.PITCH_DEG,
        "gf_yaw_deg": gl.YAW_DEG,
        "gf_wu_per_m": gl.WU_PER_M,
        "gf_sun_euler_unity": list(gl.SUN_EULER_UNITY),
        "gf_parts": [],
        "gf_anims": {},
        "gf_action_naming": "GF_{defId}_{objectName}（每个物体一个 Action，动画按时间轴区间切分）",
    })
    gl.write_readme()
    out.parent.mkdir(parents=True, exist_ok=True)
    gl.save(out.resolve())
    print(f"[GF Template] saved {out} (Blender {bpy.app.version_string})")


main()
