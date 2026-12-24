"""Phase A3：AI 图生 3D 母版（概念图 -> TRELLIS GLB -> 清理/拆件/阵营色 -> GF 母版骨架）。

    blender --background --factory-startup --python tools/art/blender/masters/gf_build_master.py -- \
        --spec build/art/specs/ra2_grizzly_greybox.json --out <out.blend> --builder gf_ai_mesh

输入：art/ai3d/<defId>/ai3d.json（GLB 路径、朝向、尺度、拆件参数）+ 同目录 GLB。
- GLB 原贴图保留为 Albedo（概念图的手绘质感来自这里），阵营色区域按色相（蓝色涂装）自动提取为 TeamMask，
  遮罩下 Albedo 改为中性灰（art-bible §4）；建筑暖黄窗灯按色相提取为自发光。处理后的贴图写到 art/masters/<defId>/textures/。
- 载具：按高度切出炮塔（z > zCut 的面），炮管再按前向坐标切出并压平到水平（TRELLIS 会把炮管抬高），炮塔环中心移到 x=y=0；
  车体切口用暗色圆盘封口。履带是贴图，move 只能做 1 cm 颠簸（不滚动），已知限制。
- 建筑：build_up 按 Z 缩放自下而上升起，idle/damaged 用窗灯自发光脉动/闪烁，destroyed 压到 30% 高度 + 焦黑、无阵营色、无灯。
全部确定性（无随机数）。
"""
import json
import math
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

from gf_kit import PAL, ROOT, cyl, empty, hexlin, key, make_mat


def _cfg(did):
    p = ROOT / "art/ai3d" / did / "ai3d.json"
    return p.parent, json.loads(p.read_text(encoding="utf-8"))


def _import_glb(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(path))
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == "MESH"]
    for o in meshes:
        o.data.transform(o.matrix_world)
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
    for o in new:
        if o.type != "MESH":
            bpy.data.objects.remove(o, do_unlink=True)
    if len(meshes) > 1:
        ctx = {"selected_editable_objects": meshes, "active_object": meshes[0]}
        with bpy.context.temp_override(**ctx):
            bpy.ops.object.join()
    ob = meshes[0]
    for c in list(ob.users_collection):
        c.objects.unlink(ob)
    return ob


def _verts(ob):
    co = np.zeros(len(ob.data.vertices) * 3)
    ob.data.vertices.foreach_get("co", co)
    return co.reshape(-1, 3)


def _hsv(rgb):
    mx = rgb.max(-1); mn = rgb.min(-1); d = mx - mn + 1e-6
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) / 6.0
    s = np.where(mx > 1e-6, (mx - mn) / (mx + 1e-6), 0)
    return h, s, mx


def _dilate(m, n=1):
    for _ in range(n):
        m = m | np.roll(m, 1, 0) | np.roll(m, -1, 0) | np.roll(m, 1, 1) | np.roll(m, -1, 1)
    return m


def _process_texture(did, src_img, cfg, tex_dir):
    """返回 (albedo, team, emit) 三张图（写入 textures/，PNG）。"""
    w, h = src_img.size
    px = np.array(src_img.pixels[:], dtype=np.float32).reshape(h, w, 4)
    rgb = px[..., :3]
    H, S, V = _hsv(rgb)
    tc = cfg.get("team", {})
    hue0, hue1 = tc.get("hue", [0.53, 0.72])
    team = (H >= hue0) & (H <= hue1) & (S >= tc.get("minSat", 0.35)) & (V >= tc.get("minVal", 0.12))
    team = _dilate(team, tc.get("dilate", 1)) & (V > 0.04)
    lum = rgb @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    ref = np.percentile(lum[team], 95) if team.any() else 1.0
    grey = np.clip(0.42 + 0.24 * lum / max(ref, 1e-3), 0.0, 0.7)
    alb = rgb.copy()
    # 提亮：TRELLIS 贴图把概念图的明暗也烘进去了，叠加烘焙后处理（paint_post）会过暗；
    # 用一个全局 gamma（albedoGamma，或按 albedoMedian 自动求）提亮，色相不变。
    valid = (V > 0.03) & ~team
    med = float(np.median(lum[valid])) if valid.any() else 0.5
    tgt = cfg.get("albedoMedian")
    g = 1.0
    if cfg.get("albedoGamma"):
        g = float(cfg["albedoGamma"])
        alb = np.clip(alb, 0, 1) ** g
    elif tgt:
        g = float(np.clip(math.log(tgt) / math.log(max(min(med, 0.99), 1e-3)), 0.45, 1.0))
        alb = np.clip(alb, 0, 1) ** g
    print(f"[GF A3] {did}: albedo median lum {med:.3f} -> gamma {g:.3f} (target {tgt})")
    alb[team] = grey[team][:, None]
    ec = cfg.get("emit")
    emit = np.zeros((h, w), np.float32)
    if ec:
        e0, e1 = ec.get("hue", [0.06, 0.17])
        em = (H >= e0) & (H <= e1) & (S >= ec.get("minSat", 0.45)) & (V >= ec.get("minVal", 0.55))
        emit = np.where(em, np.clip((V - ec.get("minVal", 0.55)) / 0.3, 0.3, 1.0), 0.0).astype(np.float32)
    tex_dir.mkdir(parents=True, exist_ok=True)
    out = {}
    for name, arr, cs in (("albedo", alb, "sRGB"), ("team", team.astype(np.float32), "Non-Color"), ("emit", emit, "Non-Color")):
        if arr.ndim == 2:
            arr = np.repeat(arr[..., None], 3, -1)
        rgba = np.concatenate([arr, np.ones((h, w, 1), np.float32)], -1)
        img = bpy.data.images.new(f"{did}_a3_{name}", w, h, alpha=False)
        img.pixels.foreach_set(rgba.ravel())
        path = tex_dir / f"{did}_a3_{name}.png"
        img.filepath_raw = str(path)
        img.file_format = "PNG"
        img.save()
        img.colorspace_settings.name = cs
        out[name] = img
    cover = float(team.mean())
    print(f"[GF A3] {did}: texture {w}x{h} team texels {cover:.3%} emit texels {float((emit > 0).mean()):.3%}")
    return out


def _ai_material(did, imgs, metal, smooth, emit_strength, emit_color):
    mat = bpy.data.materials.new(f"GF_{did}_a3")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    N, L = nt.nodes.new, nt.links.new
    out = N("ShaderNodeOutputMaterial")
    grp = N("ShaderNodeGroup"); grp.node_tree = bpy.data.node_groups["GF_MasterSurface"]
    L(grp.outputs["BSDF"], out.inputs["Surface"])
    t = {}
    for k in ("albedo", "team", "emit"):
        n = N("ShaderNodeTexImage"); n.image = imgs[k]; n.interpolation = "Linear"; t[k] = n
    col = t["albedo"].outputs["Color"]
    # 焦痕：gf_char（对象属性）× 噪声斑块 -> 混向烟黑
    ach = N("ShaderNodeAttribute"); ach.attribute_type = "OBJECT"; ach.attribute_name = "gf_char"
    tc = N("ShaderNodeTexCoord"); nz = N("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = 3.5; nz.inputs["Detail"].default_value = 6.0
    L(tc.outputs["Object"], nz.inputs["Vector"])
    cr = N("ShaderNodeMapRange"); L(nz.outputs["Fac"], cr.inputs["Value"])
    cr.inputs["From Min"].default_value = 0.42; cr.inputs["From Max"].default_value = 0.58
    mul = N("ShaderNodeMath"); mul.operation = "MULTIPLY"
    L(cr.outputs[0], mul.inputs[0]); L(ach.outputs["Fac"], mul.inputs[1])
    mx = N("ShaderNodeMix"); mx.data_type = "RGBA"
    L(mul.outputs[0], mx.inputs[0]); L(col, mx.inputs[6]); mx.inputs[7].default_value = hexlin(PAL["soot"])
    L(mx.outputs[2], grp.inputs["Base Color"])
    grp.inputs["Metallic"].default_value = metal
    grp.inputs["Smoothness"].default_value = smooth
    # 阵营色：team 贴图 × (1 - gf_team_off)
    sep = N("ShaderNodeSeparateColor"); L(t["team"].outputs["Color"], sep.inputs[0])
    aoff = N("ShaderNodeAttribute"); aoff.attribute_type = "OBJECT"; aoff.attribute_name = "gf_team_off"
    inv = N("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1.0
    L(aoff.outputs["Fac"], inv.inputs[1])
    gt = N("ShaderNodeMath"); gt.operation = "GREATER_THAN"; gt.inputs[1].default_value = 0.5   # 0/255 二值遮罩
    L(sep.outputs[0], gt.inputs[0])
    tm = N("ShaderNodeMath"); tm.operation = "MULTIPLY"
    L(gt.outputs[0], tm.inputs[0]); L(inv.outputs[0], tm.inputs[1])
    L(tm.outputs[0], grp.inputs["TeamMask"])
    # 自发光：emit 贴图 × 强度 × (1 - gf_emit_off)
    sep2 = N("ShaderNodeSeparateColor"); L(t["emit"].outputs["Color"], sep2.inputs[0])
    eoff = N("ShaderNodeAttribute"); eoff.attribute_type = "OBJECT"; eoff.attribute_name = "gf_emit_off"
    inv2 = N("ShaderNodeMath"); inv2.operation = "SUBTRACT"; inv2.inputs[0].default_value = 1.0
    L(eoff.outputs["Fac"], inv2.inputs[1])
    e1 = N("ShaderNodeMath"); e1.operation = "MULTIPLY"; L(sep2.outputs[0], e1.inputs[0]); L(inv2.outputs[0], e1.inputs[1])
    e2 = N("ShaderNodeMath"); e2.operation = "MULTIPLY"; L(e1.outputs[0], e2.inputs[0]); e2.inputs[1].default_value = emit_strength
    L(e2.outputs[0], grp.inputs["Emissive"])
    grp.inputs["Emission Color"].default_value = hexlin(emit_color)
    if "Use Normal Input" in grp.inputs:
        grp.inputs["Use Normal Input"].default_value = 0.0
    return mat


def _prepare(M, cfg, cfg_dir):
    ob = _import_glb(cfg_dir / cfg["glb"])
    src = None
    for m in ob.data.materials:
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.outputs[0].links:
                src = n.image
    assert src is not None, "GLB 没有 Base Color 贴图"
    imgs = _process_texture(M.did, src, cfg, ROOT / "art/masters" / M.did / "textures")
    for m in list(ob.data.materials):
        pass
    ob.data.materials.clear()
    mat = _ai_material(M.did, imgs, cfg.get("metallic", 0.35), cfg.get("smoothness", 0.4),
                       cfg.get("emitStrength", 0.0), cfg.get("emitColor", PAL["light_warm"]))
    ob.data.materials.append(mat)
    for p in ob.data.polygons:
        p.material_index = 0
        p.use_smooth = True
    # 朝向：正面转到 +Y
    ob.data.transform(Matrix.Rotation(math.radians(cfg.get("rotZDeg", 0.0)), 4, "Z"))
    return ob, mat


def _split(ob, pred, name):
    """把满足 pred(面中心) 的面分离成新物体。"""
    bm = bmesh.new(); bm.from_mesh(ob.data)
    sel = [f for f in bm.faces if pred(f.calc_center_median())]
    rest = [f for f in bm.faces if f not in set(sel)]
    me2 = bpy.data.meshes.new(name)
    bm2 = bm.copy()
    keep = set(f.index for f in sel)
    bmesh.ops.delete(bm2, geom=[f for f in bm2.faces if f.index not in keep], context="FACES")
    bmesh.ops.delete(bm, geom=sel, context="FACES")
    bm.to_mesh(ob.data); bm.free()
    bm2.to_mesh(me2); bm2.free()
    ob2 = bpy.data.objects.new(name, me2)
    for m in ob.data.materials:
        me2.materials.append(m)
    return ob2


def _link(M, ob, part, parent=None):
    M.col[part].objects.link(ob)
    ob.parent = parent or M.part_root[part]


def build_vehicle(M, cfg, cfg_dir):
    ob, mat = _prepare(M, cfg, cfg_dir)
    v = _verts(ob)
    # 1) 尺度：车体（zCut 以下）长度 -> 规格车长
    zc = cfg["zCut"]
    hull_v = v[v[:, 2] < zc]
    s = cfg["targetLength"] / (hull_v[:, 1].max() - hull_v[:, 1].min())
    band = v[(v[:, 2] > cfg["turretBand"][0]) & (v[:, 2] < cfg["turretBand"][1])]
    band = band[band[:, 1] < cfg["barrelStart"]]
    cx = (band[:, 0].min() + band[:, 0].max()) / 2
    cy = (band[:, 1].min() + band[:, 1].max()) / 2
    rx = (band[:, 0].max() - band[:, 0].min()) / 2
    ry = (band[:, 1].max() - band[:, 1].min()) / 2
    zmin = v[:, 2].min()
    T = Matrix.Scale(s, 4) @ Matrix.Translation((-cx, -cy, -zmin))
    ob.data.transform(T)
    zc_m = (zc - zmin) * s
    bs_m = (cfg["barrelStart"] - cy) * s
    ob.name = ob.data.name = "hull_ai_mesh"
    # 2) 炮塔 = 面中心高于 zCut；炮管 = 炮塔里 y > barrelStart 且高于 barrelMinZ 的面
    tur = _split(ob, lambda c: c.z > zc_m, "turret_ai_mesh")
    bz = (cfg["barrelMinZ"] - zmin) * s
    barrel = _split(tur, lambda c: c.y > bs_m and c.z > bz, "turret_barrel_ai")
    # 3) 炮管压平：PCA（y-z 平面）求俯仰角，绕根部转回水平
    bv = _verts(barrel)
    yz = bv[:, 1:3] - bv[:, 1:3].mean(0)
    _, _, vt = np.linalg.svd(yz, full_matrices=False)
    d = vt[0] * (1 if vt[0][0] > 0 else -1)
    pitch = math.atan2(d[1], d[0])
    root_y = bv[:, 1].min()
    root_z = float(np.median(bv[bv[:, 1] < root_y + 0.08, 2]))
    if abs(math.degrees(pitch)) > cfg.get("levelMinDeg", 3.0):
        R = Matrix.Translation((0, root_y, root_z)) @ Matrix.Rotation(-pitch, 4, "X") @ Matrix.Translation((0, -root_y, -root_z))
        barrel.data.transform(R)
    bv = _verts(barrel)
    tip = Vector((float(np.median(bv[bv[:, 1] > bv[:, 1].max() - 0.06, 0])), float(bv[:, 1].max()),
                  float(np.median(bv[bv[:, 1] > bv[:, 1].max() - 0.06, 2]))))
    print(f"[GF A3] {M.did}: scale {s:.3f} turret centre ({cx:.3f},{cy:.3f}) r=({rx*s:.2f},{ry*s:.2f}) m "
          f"zCut {zc_m:.2f} m barrel pitch {math.degrees(pitch):.1f} deg -> levelled, tip {tuple(round(x, 2) for x in tip)}")
    # 4) 车体切口封口（暗色椭圆盘）
    cap_mat = make_mat("GF_a3_cap", PAL["neutral_dark"], metal=0.4, smooth=0.35, paint=False, char_ok=False)
    _link(M, ob, "hull")
    cap = cyl("hull_turret_ring_cap", 1.0, 0.02, cap_mat, M.part_root["hull"], M.col["hull"], loc=(0, 0, zc_m - 0.012), seg=32, bevel=0.0)
    cap.scale = (rx * s * 0.96, ry * s * 0.96, 1.0)
    # 5) 炮塔 + 炮管（父级空物体，fire 后坐）
    _link(M, tur, "turret")
    gun = empty("turret_gun", M.part_root["turret"], M.col["turret"], loc=(0, root_y, root_z))
    barrel.data.transform(Matrix.Translation((0, -root_y, -root_z)))
    _link(M, barrel, "turret", gun)
    flash_mat = make_mat("GF_muzzle_flash", "#FFD27A", metal=0.0, smooth=0.5, emit=1.0, emit_color="#FFC04D", bevel=0.0, char_ok=False)
    tl = tip - Vector((0, root_y, root_z))
    flash = cyl("turret_muzzle_flash", 0.14, 0.22, flash_mat, gun, M.col["turret"], loc=(tl.x, tl.y + 0.10, tl.z),
                rot=(math.pi / 2, 0, 0), seg=10, r2=0.035, bevel=0.0)
    rest = gun.location.copy()
    hull_root = M.part_root["hull"]
    for t, f, n in M.frames("hull", "idle"):
        key(ob, t, loc=(0, 0, 0)); key(cap, t, loc=(0, 0, zc_m - 0.012))
    for t, f, n in M.frames("hull", "move"):
        dz = (0.0, 0.012)[f % 2]
        key(ob, t, loc=(0, 0, dz)); key(cap, t, loc=(0, 0, zc_m - 0.012 + dz))
    for t, f, n in M.frames("turret", "idle"):
        key(gun, t, loc=rest); key(flash, t, hide=True)
    for t, f, n in M.frames("turret", "fire"):
        rec = (-0.13, -0.06, 0.0)[f]
        key(gun, t, loc=(rest.x, rest.y + rec, rest.z)); key(flash, t, hide=(f != 0))
    hv = _verts(ob)
    top = float(_verts(tur)[:, 2].max())
    M.attach("hull", "exhaust_0", (0.0, float(hv[:, 1].min()) + 0.05, zc_m * 0.8))
    M.attach("hull", "fx_smoke_0", (0.0, -0.3, zc_m))
    M.attach("hull", "overhead", (0.0, 0.0, top + 0.35))
    M.attach("hull", "turret_mount", (0.0, 0.0, zc_m))
    M.attach("turret", "muzzle_0", (tip.x, tip.y + 0.02, tip.z))
    return {"notes": f"AI 图生3D（{cfg['tool']}）：炮塔按高度切分、炮管压平（原俯仰 {math.degrees(pitch):.0f}°）；履带为贴图，move 仅 1.2 cm 颠簸"}


def build_building(M, cfg, cfg_dir):
    ob, mat = _prepare(M, cfg, cfg_dir)
    v = _verts(ob)
    fp = M.spec.get("footprint") or [1, 1]
    side = min(fp) * cfg.get("fill", 0.95)
    ext = max(v[:, 0].max() - v[:, 0].min(), v[:, 1].max() - v[:, 1].min())
    s = side / ext
    cx = (v[:, 0].min() + v[:, 0].max()) / 2; cy = (v[:, 1].min() + v[:, 1].max()) / 2
    ob.data.transform(Matrix.Scale(s, 4) @ Matrix.Translation((-cx, -cy, -v[:, 2].min())))
    ob.name = ob.data.name = "building_ai_mesh"
    _link(M, ob, "building")
    v = _verts(ob)
    H = float(v[:, 2].max())
    print(f"[GF A3] {M.did}: scale {s:.3f} footprint {side:.2f} m height {H:.2f} m")
    n_b = M.anim["building"]["build_up"]["frames"]
    for t, f, n in M.frames("building", "build_up"):
        k = 0.06 if f == 0 else (f / (n - 1))
        k = 1.0 - (1.0 - k) ** 2 if f > 0 else k
        key(ob, t, scale=(1, 1, max(k, 0.06)), props={"gf_char": 0.0, "gf_emit_off": 1.0 if f < n - 1 else 0.0, "gf_team_off": 0.0})
    for t, f, n in M.frames("building", "idle"):
        key(ob, t, scale=(1, 1, 1), props={"gf_char": 0.0, "gf_emit_off": (0.0, 0.2, 0.4, 0.2)[f % 4], "gf_team_off": 0.0})
    for t, f, n in M.frames("building", "damaged"):
        key(ob, t, scale=(1, 1, 1), props={"gf_char": 0.85, "gf_emit_off": (0.4, 1.0, 0.6, 1.0)[f % 4], "gf_team_off": 0.0})
    for t, f, n in M.frames("building", "destroyed"):
        key(ob, t, scale=(1, 1, 0.3), props={"gf_char": 1.0, "gf_emit_off": 1.0, "gf_team_off": 1.0})
    # 挂点：最高点（烟囱）两处 + 中心火点 + 头顶
    hi = v[v[:, 2] > H * 0.85]
    a = hi[np.argmax(hi[:, 2])]
    far = hi[np.linalg.norm(hi[:, :2] - a[:2], axis=1) > 0.45]
    b = far[np.argmax(far[:, 2])] if len(far) else a
    M.attach("building", "fx_smoke_0", tuple(float(x) for x in a))
    M.attach("building", "fx_smoke_1", tuple(float(x) for x in b))
    M.attach("building", "fx_fire_0", (0.0, 0.0, H * 0.5))
    M.attach("building", "overhead", (0.0, 0.0, H + 0.4))
    return {"notes": f"AI 图生3D（{cfg['tool']}）：整体网格，build_up 为 Z 向升起，idle/damaged 为窗灯脉动/闪烁"}


def build(M):
    cfg_dir, cfg = _cfg(M.did)
    if M.spec["kind"] == "vehicle":
        return build_vehicle(M, cfg, cfg_dir)
    if M.spec["kind"] == "building":
        return build_building(M, cfg, cfg_dir)
    raise SystemExit(f"[GF A3] 暂不支持 {M.spec['kind']}（步兵需要骨骼动画，见 BLOCKERS）")
