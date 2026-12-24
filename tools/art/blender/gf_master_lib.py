"""GlobalFire 正式美术母版公共库（仅在 Blender 内运行）。

被 gf_make_master_template.py / gf_make_greybox_master.py / gf_bake_master.py / gf_check_master.py 复用。
约定全部来自 docs/art/art-bible.md（相机/尺度/通道/命名），改这里必须同步改文档与 art/spec_sheets.json。

坐标约定（Blender Z-up 右手系 <-> Unity Y-up 左手系）：
  Blender (x, y, z) = Unity (x, z, y)；Blender +Y = Unity +Z = 地图正北；1 Blender 单位 = 1 游戏米 = 1 格 = 12 Unity 世界单位。
方向约定：方向 0 = 模型朝北（+Y），方向 i 让模型绕 Z 顺时针（俯视）转 i*360/dirs 度，
  与 UnitSpriteDef.QuantizeDirection（0=北，顺时针为正）一致。
"""
import json
import math

import bpy
import mathutils

SPEC_VERSION = "gf-master-2"   # gf-master-2：红警2式 2:1 斜视角（pitch 30° / yaw 45°）+ gf_ao 通道
# 与 Assets/Scripts/Presentation/Contracts/CameraProjection.cs Ra2Dimetric 一致（classic_ra2 的游戏相机/billboard）：
# pitch = asin(1/2) = 30° -> 地面正方格投影为 2:1 菱形；yaw 45° -> 相机朝东北看，可见建筑南/西两个侧面。
PITCH_DEG = 30.0
YAW_DEG = 45.0              # Unity 绕 +Y 顺时针（俯视）；Blender 里等于绕 Z 转 -45°
CAM_DIST = 30.0             # 正交相机距离（只影响裁剪面，不影响投影）
WU_PER_M = 12.0             # buildings.json cellWorldSize
# MapWeatherProfile 默认晴天海岸太阳 Euler(48,-34,0) + CameraProjection.Ra2Dimetric.SunYawOffset(+166) = (48,132,0)：
# 光从西北高空照来（Unity ZXY 顺序），视空间约 (-0.67, 0.63, 0.40)，即斜视角画面上的左上主光（tools/art/paint_post.py KEY_VIEW 同向）。
SUN_EULER_UNITY = (48.0, 132.0, 0.0)

ROOT_NAME = "GF_Root"
CAMERA_NAME = "GF_BakeCamera"
SUN_NAME = "GF_Sun"
MASTER_GROUP = "GF_MasterSurface"
GREYBOX_MAT = "GF_Greybox"
PART_COLLECTIONS = {"body": "GF_Body", "hull": "GF_Hull", "turret": "GF_Turret", "building": "GF_Building"}
COLLECTIONS = ["GF_Rig", "GF_Body", "GF_Hull", "GF_Turret", "GF_Building", "GF_Attach", "GF_Ref", "GF_ShadowCatcher"]
# Cycles AOV：全部为“覆盖率加权（预乘）”值，烘焙器在合成器里除以 gf_alpha 还原直通值
AOVS = [("gf_albedo", "COLOR"), ("gf_normal", "COLOR"), ("gf_mst", "COLOR"), ("gf_emit", "VALUE"), ("gf_alpha", "VALUE"),
        ("gf_ao", "VALUE")]   # gf_ao：Cycles 环境光遮蔽（0.45 m），烘焙后处理用来做手绘式体积暗部/接缝污渍，不单独进图集
AO_DISTANCE = 0.45


def srgb_to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def unity_dir_to_blender(v):
    return mathutils.Vector((v[0], v[2], v[1]))


def unity_sun_forward(euler):
    """Unity Quaternion.Euler(x,y,z)*Vector3.forward（ZXY 内旋），返回 Unity 坐标。"""
    x, y, _ = (math.radians(a) for a in euler)
    fx, fy, fz = 0.0, -math.sin(x), math.cos(x)
    return (fx * math.cos(y) + fz * math.sin(y), fy, -fx * math.sin(y) + fz * math.cos(y))


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.name = "GF_Master"
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    scene.unit_settings.length_unit = "METERS"
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 16
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = False
    scene.cycles.seed = 0
    scene.cycles.use_animated_seed = False
    scene.cycles.max_bounces = 2
    scene.cycles.pixel_filter_type = "BLACKMAN_HARRIS"
    scene.cycles.filter_width = 1.5
    scene.render.film_transparent = True
    scene.render.fps = 12
    scene.view_settings.view_transform = "Raw"     # 数据通道必须线性；albedo 在合成器里显式转 sRGB
    scene.view_settings.look = "None"
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    return scene


def ensure_collection(name, parent=None):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        (parent or bpy.context.scene.collection).children.link(col)
    return col


def ensure_master_group():
    """GF_MasterSurface：美术唯一需要的“出口”节点组。

    输入：Base Color（线性）、Metallic、Smoothness、TeamMask(0/1)、Emissive(0..1)、Emission Color、
          Normal + Use Normal Input（接法线贴图时置 1；默认用几何着色法线）。
    输出：BSDF（预览/阴影用）；同时写 5 个 AOV：gf_albedo / gf_normal（视空间 *0.5+0.5）/ gf_mst(M,S,T) / gf_emit / gf_alpha。
    """
    ng = bpy.data.node_groups.get(MASTER_GROUP)
    if ng is not None:
        ensure_group_ao(ng)
        return ng
    ng = bpy.data.node_groups.new(MASTER_GROUP, "ShaderNodeTree")
    itf = ng.interface
    s_col = itf.new_socket("Base Color", in_out="INPUT", socket_type="NodeSocketColor")
    s_col.default_value = (0.5, 0.5, 0.5, 1.0)
    for nm, dv in (("Metallic", 0.3), ("Smoothness", 0.5), ("TeamMask", 0.0), ("Emissive", 0.0)):
        s = itf.new_socket(nm, in_out="INPUT", socket_type="NodeSocketFloat")
        s.default_value = dv
        s.min_value, s.max_value = 0.0, 1.0
    s_ec = itf.new_socket("Emission Color", in_out="INPUT", socket_type="NodeSocketColor")
    s_ec.default_value = (1.0, 0.8, 0.4, 1.0)
    s_n = itf.new_socket("Normal", in_out="INPUT", socket_type="NodeSocketVector")
    s_n.hide_value = True
    s_no = itf.new_socket("Use Normal Input", in_out="INPUT", socket_type="NodeSocketFloat")
    s_no.default_value = 0.0
    s_no.min_value, s_no.max_value = 0.0, 1.0
    itf.new_socket("BSDF", in_out="OUTPUT", socket_type="NodeSocketShader")
    n = ng.nodes
    L = ng.links
    gi = n.new("NodeGroupInput")
    go = n.new("NodeGroupOutput")
    bsdf = n.new("ShaderNodeBsdfPrincipled")
    inv = n.new("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1.0
    L.new(gi.outputs["Smoothness"], inv.inputs[1])
    L.new(gi.outputs["Base Color"], bsdf.inputs["Base Color"])
    L.new(gi.outputs["Metallic"], bsdf.inputs["Metallic"])
    L.new(inv.outputs[0], bsdf.inputs["Roughness"])
    L.new(gi.outputs["Emission Color"], bsdf.inputs["Emission Color"])
    L.new(gi.outputs["Emissive"], bsdf.inputs["Emission Strength"])
    # 法线：默认用几何着色法线；接了法线贴图（Normal Map 节点输出）时把 Use Normal Input 设为 1
    geo = n.new("ShaderNodeNewGeometry")
    mixn = n.new("ShaderNodeMix"); mixn.data_type = "VECTOR"
    L.new(gi.outputs["Use Normal Input"], mixn.inputs[0])
    L.new(geo.outputs["Normal"], mixn.inputs[4])
    L.new(gi.outputs["Normal"], mixn.inputs[5])
    nsrc = mixn.outputs[1]
    L.new(nsrc, bsdf.inputs["Normal"])
    L.new(bsdf.outputs["BSDF"], go.inputs["BSDF"])
    # 视空间法线：World -> Camera（Cycles 相机空间 x 右 y 上 z 朝前），编码到 [0,1]
    vt = n.new("ShaderNodeVectorTransform")
    vt.vector_type = "NORMAL"; vt.convert_from = "WORLD"; vt.convert_to = "CAMERA"
    L.new(nsrc, vt.inputs[0])
    nrm = n.new("ShaderNodeVectorMath"); nrm.operation = "NORMALIZE"
    L.new(vt.outputs[0], nrm.inputs[0])
    enc = n.new("ShaderNodeVectorMath"); enc.operation = "MULTIPLY_ADD"
    # Cycles 相机空间为 +Z 朝前（远离观察者）；翻转 z，使“朝向相机”编码为 z>0（与 URP 切线空间/程序化代理一致）
    enc.inputs[1].default_value = (0.5, 0.5, -0.5)
    enc.inputs[2].default_value = (0.5, 0.5, 0.5)
    L.new(nrm.outputs[0], enc.inputs[0])
    mst = n.new("ShaderNodeCombineColor")
    L.new(gi.outputs["Metallic"], mst.inputs[0])
    L.new(gi.outputs["Smoothness"], mst.inputs[1])
    L.new(gi.outputs["TeamMask"], mst.inputs[2])

    def aov(name, sock, is_value=False):
        a = n.new("ShaderNodeOutputAOV")
        a.aov_name = name
        if sock is None:
            a.inputs["Value"].default_value = 1.0
        else:
            L.new(sock, a.inputs["Value" if is_value else "Color"])
    aov("gf_albedo", gi.outputs["Base Color"])
    aov("gf_normal", enc.outputs[0])
    aov("gf_mst", mst.outputs[0])
    aov("gf_emit", gi.outputs["Emissive"], is_value=True)
    aov("gf_alpha", None, is_value=True)
    ensure_group_ao(ng)
    return ng


def ensure_group_ao(ng):
    """给 GF_MasterSurface 补上 gf_ao AOV（旧母版打开烘焙时也会自动补齐）。"""
    if any(x.bl_idname == "ShaderNodeOutputAOV" and x.aov_name == "gf_ao" for x in ng.nodes):
        return
    ao = ng.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 16
    ao.only_local = False
    ao.inputs["Distance"].default_value = AO_DISTANCE
    out = ng.nodes.new("ShaderNodeOutputAOV")
    out.aov_name = "gf_ao"
    ng.links.new(ao.outputs["AO"], out.inputs["Value"])


def ensure_greybox_material():
    """灰模材质：所有参数读对象自定义属性（可逐帧 K 帧），美术替换时直接换成自己的材质 + GF_MasterSurface。"""
    mat = bpy.data.materials.get(GREYBOX_MAT)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(GREYBOX_MAT)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    grp = nt.nodes.new("ShaderNodeGroup")
    grp.node_tree = ensure_master_group()
    nt.links.new(grp.outputs["BSDF"], out.inputs["Surface"])
    for attr, sock in (("gf_color", "Base Color"), ("gf_metal", "Metallic"), ("gf_smooth", "Smoothness"),
                       ("gf_team", "TeamMask"), ("gf_emit", "Emissive")):
        a = nt.nodes.new("ShaderNodeAttribute")
        a.attribute_type = "OBJECT"
        a.attribute_name = attr
        nt.links.new(a.outputs["Color" if attr == "gf_color" else "Fac"], grp.inputs[sock])
    # 自发光颜色跟随基础色
    ac = [x for x in nt.nodes if x.bl_idname == "ShaderNodeAttribute" and x.attribute_name == "gf_color"][0]
    nt.links.new(ac.outputs["Color"], grp.inputs["Emission Color"])
    return mat


def ensure_view_layer_passes(scene):
    vl = scene.view_layers[0]
    existing = {a.name for a in vl.aovs}
    for name, typ in AOVS:
        if name not in existing:
            a = vl.aovs.add()
            a.name = name
            a.type = typ
    vl.use_pass_combined = True
    vl.cycles.use_pass_shadow_catcher = True
    return vl


def build_rig(scene, ortho_scale=4.2):
    rig = ensure_collection("GF_Rig")
    root = bpy.data.objects.get(ROOT_NAME)
    if root is None:
        root = bpy.data.objects.new(ROOT_NAME, None)
        root.empty_display_type = "ARROWS"
        root.empty_display_size = 0.5
        rig.objects.link(root)
    cam = bpy.data.objects.get(CAMERA_NAME)
    if cam is None:
        cd = bpy.data.cameras.new(CAMERA_NAME)
        cam = bpy.data.objects.new(CAMERA_NAME, cd)
        rig.objects.link(cam)
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = ortho_scale
    cam.data.clip_start = 0.1
    cam.data.clip_end = CAM_DIST * 3.0
    cam.data.sensor_fit = "AUTO"
    p = math.radians(PITCH_DEG)
    y = math.radians(YAW_DEG)
    # 相机在西南方、朝东北看（Unity Euler(30,45,0)）：Blender 前向 = (sin y·cos p, cos y·cos p, -sin p)
    cam.location = (-CAM_DIST * math.cos(p) * math.sin(y), -CAM_DIST * math.cos(p) * math.cos(y), CAM_DIST * math.sin(p))
    cam.rotation_euler = (math.radians(90.0 - PITCH_DEG), 0.0, -y)
    cam.lock_location = cam.lock_rotation = (True, True, True)
    scene.camera = cam
    sun = bpy.data.objects.get(SUN_NAME)
    if sun is None:
        ld = bpy.data.lights.new(SUN_NAME, "SUN")
        sun = bpy.data.objects.new(SUN_NAME, ld)
        rig.objects.link(sun)
    sun.data.energy = 3.0
    sun.data.angle = math.radians(2.0)
    fwd = unity_dir_to_blender(unity_sun_forward(SUN_EULER_UNITY))
    sun.rotation_euler = fwd.to_track_quat("-Z", "Y").to_euler()
    sun.location = (0.0, 0.0, 10.0)
    world = scene.world or bpy.data.worlds.new("GF_World")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.35, 0.38, 0.42, 1.0)
        bg.inputs[1].default_value = 0.6
    return root, cam, sun


def build_shadow_catcher():
    col = ensure_collection("GF_ShadowCatcher")
    ob = bpy.data.objects.get("GF_ShadowCatcherPlane")
    if ob is None:
        me = bpy.data.meshes.new("GF_ShadowCatcherPlane")
        s = 20.0
        me.from_pydata([(-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0)], [], [(0, 1, 2, 3)])
        ob = bpy.data.objects.new("GF_ShadowCatcherPlane", me)
        col.objects.link(ob)
    ob.is_shadow_catcher = True
    ob.hide_select = True
    return ob


def build_reference(footprint=None, ortho_scale=4.2):
    """GF_Ref：占地格线 + 1 m 标尺 + 相机取景框（只在视口显示，不参与渲染）。"""
    col = ensure_collection("GF_Ref")
    col.hide_render = True
    for ob in list(col.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    verts, edges = [], []
    fw, fh = footprint or (1, 1)
    for i in range(fw + 1):
        x = -fw * 0.5 + i
        verts += [(x, -fh * 0.5, 0.001), (x, fh * 0.5, 0.001)]
        edges.append((len(verts) - 2, len(verts) - 1))
    for j in range(fh + 1):
        y = -fh * 0.5 + j
        verts += [(-fw * 0.5, y, 0.001), (fw * 0.5, y, 0.001)]
        edges.append((len(verts) - 2, len(verts) - 1))
    me = bpy.data.meshes.new("REF_footprint_grid")
    me.from_pydata(verts, edges, [])
    ob = bpy.data.objects.new("REF_footprint_grid", me)
    ob["gf_footprint"] = list(footprint or (1, 1))
    col.objects.link(ob)
    me2 = bpy.data.meshes.new("REF_scale_1m")
    me2.from_pydata([(fw * 0.5 + 0.3, 0, 0), (fw * 0.5 + 0.3, 0, 1.0)], [(0, 1)], [])
    col.objects.link(bpy.data.objects.new("REF_scale_1m", me2))
    return col


def set_scene_meta(scene, meta):
    for k, v in meta.items():
        scene[k] = json.dumps(v, ensure_ascii=False) if isinstance(v, (dict, list)) else v


def get_scene_json(scene, key, default=None):
    v = scene.get(key)
    if v is None:
        return default
    try:
        return json.loads(v)
    except Exception:  # noqa: BLE001
        return v


def layout_anims(parts, gap=10):
    """按部件依次把动画排进时间轴：返回 {part: [{name, start, frames, fps, loop, step}]}，并写时间轴 marker '{part}:{anim}'。"""
    scene = bpy.context.scene
    for m in list(scene.timeline_markers):
        scene.timeline_markers.remove(m)
    cursor = 1
    out = {}
    for p in parts:
        lst = []
        for a in p["anims"]:
            step = int(a.get("step", 1))
            lst.append({"name": a["name"], "start": cursor, "frames": a["frames"], "fps": a["fps"],
                        "loop": a.get("loop", True), "step": step})
            scene.timeline_markers.new(f"{p['part']}:{a['name']}", frame=cursor)
            cursor += a["frames"] * step + gap
        out[p["part"]] = lst
    scene.frame_start = 1
    scene.frame_end = max(1, cursor - gap)
    return out


def save(path):
    bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True, relative_remap=True)


def build_compositor(scene, out_dir, with_shadow=True, with_preview=False):
    """合成器：AOV（预乘）-> 直通 -> 文件输出。albedo 转 sRGB；normal / mst / emit / shadow 保持线性数据。

    返回 {channel: CompositorNodeOutputFile}；烘焙器每次渲染前改 file_slots[0].path。
    """
    scene.use_nodes = True
    tree = scene.node_tree
    tree.nodes.clear()
    rl = tree.nodes.new("CompositorNodeRLayers")
    comp = tree.nodes.new("CompositorNodeComposite")
    tree.links.new(rl.outputs["Image"], comp.inputs["Image"])
    outs = {}

    def file_out(name, sock, mode):
        fo = tree.nodes.new("CompositorNodeOutputFile")
        fo.name = f"GF_Out_{name}"
        fo.label = fo.name
        fo.base_path = str(out_dir)
        fo.format.file_format = "PNG"
        fo.format.color_mode = mode
        fo.format.color_depth = "8"
        fo.format.compression = 15
        fo.file_slots[0].path = f"{name}_"
        tree.links.new(sock, fo.inputs[0])
        outs[name] = fo

    def straight(aov_name):
        sa = tree.nodes.new("CompositorNodeSetAlpha")
        sa.mode = "REPLACE_ALPHA"
        tree.links.new(rl.outputs[aov_name], sa.inputs["Image"])
        tree.links.new(rl.outputs["gf_alpha"], sa.inputs["Alpha"])
        pk = tree.nodes.new("CompositorNodePremulKey")
        pk.mapping = "PREMUL_TO_STRAIGHT"
        tree.links.new(sa.outputs["Image"], pk.inputs[0])
        return pk.outputs[0]

    alb = straight("gf_albedo")
    cs = tree.nodes.new("CompositorNodeConvertColorSpace")
    cs.from_color_space = "Linear Rec.709"
    cs.to_color_space = "sRGB"
    tree.links.new(alb, cs.inputs[0])
    file_out("albedo", cs.outputs[0], "RGBA")
    file_out("normal", straight("gf_normal"), "RGBA")
    file_out("mst", straight("gf_mst"), "RGBA")
    mx = tree.nodes.new("CompositorNodeMath"); mx.operation = "MAXIMUM"; mx.inputs[1].default_value = 1e-4
    tree.links.new(rl.outputs["gf_alpha"], mx.inputs[0])
    dv = tree.nodes.new("CompositorNodeMath"); dv.operation = "DIVIDE"; dv.use_clamp = True
    tree.links.new(rl.outputs["gf_emit"], dv.inputs[0])
    tree.links.new(mx.outputs[0], dv.inputs[1])
    file_out("emit", dv.outputs[0], "BW")
    file_out("alpha", rl.outputs["gf_alpha"], "BW")
    ax = tree.nodes.new("CompositorNodeMath"); ax.operation = "DIVIDE"; ax.use_clamp = True
    tree.links.new(rl.outputs["gf_ao"], ax.inputs[0])
    tree.links.new(mx.outputs[0], ax.inputs[1])
    file_out("ao", ax.outputs[0], "BW")
    if with_shadow:
        file_out("shadow", rl.outputs["Shadow Catcher"], "BW")
    if with_preview:
        pv = tree.nodes.new("CompositorNodeConvertColorSpace")
        pv.from_color_space = "Linear Rec.709"
        pv.to_color_space = "sRGB"
        tree.links.new(rl.outputs["Image"], pv.inputs[0])
        file_out("preview", pv.outputs[0], "RGBA")
    return outs


README_TEXT = """GlobalFire 正式美术母版（{spec}）
权威文档：docs/art/art-bible.md、docs/art/production-brief.md、docs/art/specs/<defId>.md
1. 只在 GF_Body / GF_Hull / GF_Turret / GF_Building 集合里建模；所有可见物体父级链最终挂到 GF_Root（烘焙时旋转它）。
2. 1 Blender 单位 = 1 游戏米 = 1 格 = 12 Unity 单位；模型原点 = 地面接触点 = (0,0,0)；正面朝 +Y（北）。
3. 炮塔绕 (0,0) 竖轴旋转：炮塔环中心必须在 x=y=0（运行时炮塔层与车身共用枢轴）。
4. 材质最终必须经过节点组 GF_MasterSurface（Base Color/Metallic/Smoothness/TeamMask/Emissive/Normal）；Base Color 画手绘质感（AO/边缘磨损/污渍可画进去），方向性主光由烘焙后处理统一加（docs/art/art-bible.md §5）。
5. 动画 = 时间轴区间：时间轴 marker '<part>:<anim>' 标记起始帧，场景属性 gf_anims 记录 start/frames/fps/step；1 时间轴帧 = 1 精灵帧（step=1）。
6. 挂点 = GF_Attach 集合里的空物体 ATT_<part>_<name>（muzzle_0、exhaust_0、fx_smoke_0、exit…），父级到对应部件根。
7. 不要改 GF_Rig（红警2式 2:1 斜视角：俯角 30°、偏航 45°、正交，太阳方向与游戏一致）；烘焙：python3 -B tools/art/art_pipeline.py bake --def <defId>
8. 严禁复制/描摹红警2 原版（Westwood/EA）模型、精灵或截图；不得出现第三阵营。
"""


def write_readme(spec=SPEC_VERSION):
    t = bpy.data.texts.get("GF_README") or bpy.data.texts.new("GF_README")
    t.clear()
    t.write(README_TEXT.format(spec=spec))
    return t
