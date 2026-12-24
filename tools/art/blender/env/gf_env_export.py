"""Poly Haven CC0 环境资源 → GlobalFire 经典模式舞台（仅在 Blender 4.3 内运行）。

用法（由 tools/art/env_build_props.py 调用）：
    blender -b --factory-startup -P tools/art/blender/env/gf_env_export.py -- <asset_id> <mode> <out_dir> [args]

mode:
  mesh   <target_tris> <join|split>  减面 → 每个对象原点移到底面中心 → FBX（Unity Y-up，米制）
  sprite <px> <join|split>           红警2式 30°/45° 正交相机渲染（Cycles CPU）：DiffCol / Normal / AO / Alpha
                                     → <out_dir>/<asset>_<i>_{albedo,normal,ao,alpha}.exr + <asset>_sprites.json
相机与 tools/art/blender/gf_master_lib.py（PITCH 30 / YAW 45）同一组数值；太阳方向不参与（精灵只出数据通道，游戏内实时打光）。
"""
import json
import math
import sys
from pathlib import Path

import bpy
import mathutils

PITCH_DEG = 30.0
YAW_DEG = 45.0


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = "METRIC"
    return sc


def import_gltf(asset_dir: Path, asset: str):
    bpy.ops.import_scene.gltf(filepath=str(asset_dir / f"{asset}_1k.gltf"))
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    return meshes


def roots():
    return [o for o in bpy.context.scene.objects if o.parent is None]


def apply_all(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)


def group_objects(mode: str):
    """join: 整个资产合成一个对象；split: 每个顶层节点（含子网格）一个对象。"""
    groups = []
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.make_single_user(object=True, obdata=True, material=False)
    bpy.ops.object.select_all(action="DESELECT")
    if mode == "join":
        groups.append([o for o in bpy.context.scene.objects if o.type == "MESH"])
    else:
        for r in roots():
            ms = [r] if r.type == "MESH" else []
            ms += [c for c in r.children_recursive if c.type == "MESH"]
            if ms:
                groups.append(ms)
    out = []
    for i, ms in enumerate(groups):
        # 先断开父子关系并保留世界变换，再合并
        for m in ms:
            mw = m.matrix_world.copy()
            m.parent = None
            m.matrix_world = mw
        bpy.ops.object.select_all(action="DESELECT")
        for m in ms:
            m.select_set(True)
        bpy.context.view_layer.objects.active = ms[0]
        if len(ms) > 1:
            bpy.ops.object.join()
        ob = bpy.context.view_layer.objects.active
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        out.append(ob)
    for o in list(bpy.context.scene.objects):
        if o.type != "MESH" or o not in out:
            if o.type != "MESH":
                bpy.data.objects.remove(o, do_unlink=True)
    return out


def base_center(ob):
    vs = [ob.matrix_world @ v.co for v in ob.data.vertices]
    xs = [v.x for v in vs]; ys = [v.y for v in vs]; zs = [v.z for v in vs]
    return mathutils.Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, min(zs))), (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))


def to_origin(ob):
    c, dims = base_center(ob)
    ob.data.transform(mathutils.Matrix.Translation(-c))
    ob.location = (0, 0, 0)
    return dims


def decimate(ob, target):
    # 部分扫描模型有大量非流形边，一次塌陷减不到目标：先合并近点，再最多迭代 4 次
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=0.0005)
    bpy.ops.object.mode_set(mode="OBJECT")
    for _ in range(4):
        n = sum(len(p.vertices) - 2 for p in ob.data.polygons)
        if n <= target * 1.05:
            return n
        mod = ob.modifiers.new("dec", "DECIMATE")
        mod.ratio = max(0.002, target / n)
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def do_mesh(asset, asset_dir, out_dir, target, mode):
    reset()
    import_gltf(asset_dir, asset)
    objs = group_objects(mode)
    info = []
    per = max(200, int(target / max(1, len(objs))))
    for i, ob in enumerate(objs):
        ob.name = f"{asset}_{i}"
        ob.data.name = ob.name
        tris = decimate(ob, per)
        dims = to_origin(ob)
        info.append({"name": ob.name, "tris": tris, "size_m": [round(d, 3) for d in dims]})
    bpy.ops.object.select_all(action="SELECT")
    out = out_dir / f"{asset}.fbx"
    bpy.ops.export_scene.fbx(filepath=str(out), use_selection=True, object_types={"MESH"},
                             apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True,
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", use_tspace=True,
                             path_mode="STRIP", embed_textures=False, add_leaf_bones=False, bake_anim=False)
    (out_dir / f"{asset}_mesh.json").write_text(json.dumps({"asset": asset, "objects": info}, indent=1))
    print("MESH_OK", asset, info)


def setup_cycles(sc, px):
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 24
    sc.cycles.use_denoising = False
    sc.cycles.use_adaptive_sampling = False
    sc.cycles.seed = 0
    sc.cycles.max_bounces = 2
    sc.render.film_transparent = True
    sc.render.resolution_x = px
    sc.render.resolution_y = px
    sc.render.resolution_percentage = 100
    sc.view_settings.view_transform = "Raw"
    vl = sc.view_layers[0]
    vl.use_pass_combined = True
    vl.use_pass_diffuse_color = True
    vl.use_pass_normal = True
    vl.use_pass_ambient_occlusion = True
    sc.world = sc.world or bpy.data.worlds.new("W")
    sc.world.use_nodes = True
    sc.world.light_settings.distance = 0.6
    bg = sc.world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (0.5, 0.5, 0.5, 1)
    sc.use_nodes = True
    nt = sc.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    rl = nt.nodes.new("CompositorNodeRLayers")
    outs = {}
    for name in ("Image", "DiffCol", "Normal", "AO"):
        fo = nt.nodes.new("CompositorNodeOutputFile")
        fo.format.file_format = "OPEN_EXR"
        fo.format.color_depth = "32"
        fo.format.color_mode = "RGBA" if name == "Image" else "RGB"
        fo.file_slots[0].path = name + "_"
        nt.links.new(rl.outputs[name], fo.inputs[0])
        outs[name] = fo
    return outs


def camera(sc, ortho, target):
    cd = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cd)
    sc.collection.objects.link(cam)
    cd.type = "ORTHO"
    cd.ortho_scale = ortho
    cd.clip_start = 0.1
    cd.clip_end = 1000
    p = math.radians(PITCH_DEG); y = math.radians(YAW_DEG)
    dist = 200.0
    cam.location = target + mathutils.Vector((-dist * math.cos(p) * math.sin(y), -dist * math.cos(p) * math.cos(y), dist * math.sin(p)))
    cam.rotation_euler = (math.radians(90.0 - PITCH_DEG), 0.0, -y)
    sc.camera = cam
    bpy.context.view_layer.update()
    return cam


def load_exr(path):
    import numpy as np
    img = bpy.data.images.load(str(path))
    w, h = img.size
    ch = img.channels
    a = np.empty(w * h * ch, np.float32)
    img.pixels.foreach_get(a)
    bpy.data.images.remove(img)
    a = a.reshape(h, w, ch)
    if ch < 4:
        a = np.dstack([a] + [np.ones((h, w), np.float32)] * (4 - ch))
    return a


def save_png(path, rgba):
    import numpy as np
    h, w, _ = rgba.shape
    img = bpy.data.images.new(path.stem, w, h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(np.clip(rgba, 0, 1).astype(np.float32).ravel())
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def dilate(rgb, alpha, iters=6):
    """把不透明像素颜色向外扩散到透明区（alpha clip / mip 时不出黑边）。"""
    import numpy as np
    rgb = rgb.copy(); filled = alpha > 0.5
    for _ in range(iters):
        acc = np.zeros_like(rgb); cnt = np.zeros(alpha.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            sh = np.roll(np.roll(filled, dy, 0), dx, 1)
            acc += np.roll(np.roll(rgb, dy, 0), dx, 1) * sh[..., None]
            cnt += sh
        grow = (~filled) & (cnt > 0)
        rgb[grow] = acc[grow] / cnt[grow][:, None]
        filled = filled | grow
    return rgb


def post_sprite(tag, out_dir, cam3):
    """EXR 数据通道 → <tag>_albedo.png（sRGB，RGB=固有色×AO 体积暗部，A=覆盖率）+ <tag>_normal.png（相机/精灵切线空间）。"""
    import numpy as np
    def find(name):
        d = out_dir / f"{tag}_{name}"
        return sorted(d.glob("*.exr"))[-1]
    img = load_exr(find("Image")); dif = load_exr(find("DiffCol")); nor = load_exr(find("Normal")); ao = load_exr(find("AO"))
    alpha = img[..., 3]
    inv = np.where(alpha > 1e-4, 1.0 / np.maximum(alpha, 1e-4), 0.0)[..., None]
    alb = dif[..., :3] * inv
    occ = np.clip(ao[..., :1] * inv, 0, 1)
    alb = alb * (0.50 + 0.50 * occ)
    srgb = np.where(alb <= 0.0031308, alb * 12.92, 1.055 * np.power(np.maximum(alb, 0), 1 / 2.4) - 0.055)
    n = nor[..., :3] * inv
    m = np.array([[c for c in cam3.col[0]], [c for c in cam3.col[1]], [c for c in cam3.col[2]]], np.float32)  # rows = right, up, back
    nts = n @ m.T
    nts /= np.maximum(np.linalg.norm(nts, axis=-1, keepdims=True), 1e-4)
    nts[alpha < 1e-3] = (0, 0, 1)
    srgb = dilate(srgb, alpha)
    save_png(out_dir / f"{tag}_albedo.png", np.dstack([srgb, alpha]))
    save_png(out_dir / f"{tag}_normal.png", np.dstack([nts * 0.5 + 0.5, np.ones_like(alpha)]))


def do_sprite(asset, asset_dir, out_dir, px, mode):
    sc = reset()
    import_gltf(asset_dir, asset)
    objs = group_objects(mode)
    for ob in objs:
        to_origin(ob)
    # 叶片材质常带透明混合：统一改为 alpha clip 便于 Cycles 渲出硬边剪影
    sprites = []
    for i, ob in enumerate(objs):
        for o in objs:
            o.hide_render = o is not ob
        dims = base_center(ob)[1]
        # 视口包围：用 8 个包围盒角投影到相机平面，求正交尺寸与相机目标（让精灵在画面内居中）
        bb = [ob.matrix_world @ mathutils.Vector(c) for c in ob.bound_box]
        cam = camera(sc, 1.0, mathutils.Vector((0, 0, 0)))
        m = cam.matrix_world.inverted()
        pts = [m @ v for v in bb]
        xs = [q.x for q in pts]; ys = [q.y for q in pts]
        span = max(max(xs) - min(xs), max(ys) - min(ys)) * 1.06
        cx, cy = (max(xs) + min(xs)) / 2, (max(ys) + min(ys)) / 2
        cam.data.ortho_scale = span
        right = cam.matrix_world.to_3x3() @ mathutils.Vector((1, 0, 0))
        up = cam.matrix_world.to_3x3() @ mathutils.Vector((0, 1, 0))
        cam.location = cam.location + right * cx + up * cy
        bpy.context.view_layer.update()
        outs = setup_cycles(sc, px)
        tag = f"{asset}_{i}"
        for name, fo in outs.items():
            fo.base_path = str(out_dir / f"{tag}_{name}")
        sc.frame_set(1)
        bpy.ops.render.render(write_still=False)
        # 底面中心（原点）在图中的像素坐标：精灵枢轴
        pc = cam.matrix_world.inverted() @ mathutils.Vector((0, 0, 0))
        pivot = ((pc.x + span / 2) / span, (pc.y + span / 2) / span)   # 0..1，左下为原点
        cam3 = cam.matrix_world.to_3x3()
        post_sprite(tag, out_dir, cam3)
        sprites.append({"name": tag, "px": px, "orthoM": span, "pivotUV": [round(pivot[0], 5), round(pivot[1], 5)],
                        "sizeM": [round(d, 3) for d in dims],
                        "camRight": list(cam3 @ mathutils.Vector((1, 0, 0))), "camUp": list(cam3 @ mathutils.Vector((0, 1, 0))),
                        "camBack": list(cam3 @ mathutils.Vector((0, 0, 1)))})
        bpy.data.objects.remove(cam, do_unlink=True)
    (out_dir / f"{asset}_sprites.json").write_text(json.dumps({"asset": asset, "sprites": sprites}, indent=1))
    print("SPRITE_OK", asset, len(sprites))


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    asset, mode, out_dir = argv[0], argv[1], Path(argv[2])
    asset_dir = Path(argv[3])
    out_dir.mkdir(parents=True, exist_ok=True)
    if mode == "mesh":
        do_mesh(asset, asset_dir, out_dir, int(argv[4]), argv[5])
    else:
        do_sprite(asset, asset_dir, out_dir, int(argv[4]), argv[5])


main()
