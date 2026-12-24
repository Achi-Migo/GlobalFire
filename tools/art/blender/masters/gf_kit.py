"""GlobalFire 正式母版共享工具（仅在 Blender 内运行）：材质套件 + 网格建模工具 + 母版骨架 + 动画工具。

6 个风格样张（ra2_gi / ra2_grizzly / ra2_allied_power_plant / ra2_conscript / ra2_rhino / ra2_tesla_reactor）
共用这里的材质与光照约定，保证统一的材质语言；具体造型在 gf_infantry.py / gf_tanks.py / gf_buildings.py。

约定全部来自 docs/art/art-bible.md：
- 1 Blender 单位 = 1 游戏米；原点 = 地面接触点；正面朝 +Y；炮塔环中心在 x=y=0。
- 材质一律经过 GF_MasterSurface；Albedo 不含方向光照，只允许 <=15% 的缝隙 AO（这里用 Cycles AO 节点，最多压暗 12%）。
- 贴图来自 art/materials/cc0（CC0，1K JPG），母版以相对路径引用（不打包、不用绝对路径）。
- 全部为确定性构建：无随机数，噪声纹理用固定参数。
"""
import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
import gf_master_lib as gl  # noqa: E402

ROOT = HERE.parents[3]
KIT_DIR = ROOT / "art/materials/cc0"

# ------------------------------------------------------------------ 调色板（sRGB hex，见 art-bible §4）
PAL = {
    # Phase A2：比 Phase A 更饱和（盟军蓝灰钢偏蓝、苏军红褐装甲偏红），仍是中等饱和，阵营色/功能灯最饱和
    "allied_steel": "#7487A0", "allied_steel_lt": "#93A7BD", "allied_dark": "#46566C",
    "soviet_armor": "#8C503C", "soviet_armor_dk": "#5E3527", "soviet_rust": "#6E3322",
    "neutral_dark": "#38393B", "tread": "#292A2B", "glass": "#4D8CB3",
    "team_grey": "#9A9A9A",
    "light_warm": "#FFC04D", "light_tesla": "#73BFFF", "light_green": "#59A659",
    "concrete": "#9A968E", "concrete_dk": "#77736C",
    "copper": "#B0714A", "brass": "#A88B4A", "insulator": "#D9D2C3",
    "uniform_allied": "#647A55", "uniform_allied_lt": "#83976C", "webbing": "#5A5446",
    "uniform_soviet": "#6D6248", "coat_soviet": "#715B3B", "fur": "#5A4A3A",
    "skin": "#C89A7A", "boot": "#3A3330", "gun": "#3C3D3F", "wood": "#7A5236",
    "sandbag": "#9C8C6A", "soot": "#262321", "rubble": "#7E7870",
}


def hexlin(h, a=1.0):
    h = h.lstrip("#")
    return tuple(gl.srgb_to_linear(int(h[i:i + 2], 16) / 255.0) for i in (0, 2, 4)) + (a,)


# ------------------------------------------------------------------ 贴图
_IMG = {}
_MEAN = {}


def kit_image(kit, role):
    key = (kit, role)
    if key in _IMG:
        return _IMG[key]
    path = KIT_DIR / kit / f"{kit}_{role}_1k.jpg"
    if not path.exists():
        path = path.with_suffix(".png")
    img = bpy.data.images.load(str(path), check_existing=True)
    img.name = f"cc0_{kit}_{role}"
    if role != "color":
        img.colorspace_settings.name = "Non-Color"
    _IMG[key] = img
    return img


def image_mean_lum(img):
    """贴图平均亮度（线性），用于把贴图变化归一到 1 附近（只取细节，不改基础色）。"""
    if img.name in _MEAN:
        return _MEAN[img.name]
    px = img.pixels[:]
    n = len(px) // 4
    step = max(1, n // 20000)
    s = 0.0
    c = 0
    for i in range(0, n, step):
        r, g, b = px[i * 4], px[i * 4 + 1], px[i * 4 + 2]
        s += 0.2126 * r + 0.7152 * g + 0.0722 * b
        c += 1
    _MEAN[img.name] = max(1e-3, s / c)
    return _MEAN[img.name]


# ------------------------------------------------------------------ 材质
_MATS = {}


def _n(nt, typ, **kw):
    node = nt.nodes.new(typ)
    for k, v in kw.items():
        setattr(node, k, v)
    return node


def make_mat(name, base, kit=None, metal=0.5, smooth=0.5, team=0.0, emit=0.0, emit_color=None,
             detail=0.45, bump=0.25, tex_scale=1.0, smooth_var=0.12, bevel=0.022, ao=0.22,
             rust_kit=None, rust_color=None, rust=0.0, char_ok=True,
             paint=True, paint_var=0.16, edge=0.9, edge_r=0.045, grime=0.55, grime_h=0.45):
    """GF_MasterSurface 材质。

    base: sRGB hex 基础色；kit: CC0 贴图组名（取 color 亮度做明暗细节、roughness 做光滑度变化、亮度做凹凸）。
    rust_kit/rust_color/rust：用贴图饱和度做锈迹遮罩，把锈色混进基础色（苏军）。
    对象自定义属性（可 K 帧）：gf_emit_off（0 正常，1 熄灭）、gf_char（0..1 焦痕/烟熏，受损状态用）。
    """
    if name in _MATS:
        return _MATS[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    L = nt.links.new
    out = _n(nt, "ShaderNodeOutputMaterial")
    grp = _n(nt, "ShaderNodeGroup")
    grp.node_tree = gl.ensure_master_group()
    L(grp.outputs["BSDF"], out.inputs["Surface"])
    rgb = _n(nt, "ShaderNodeRGB")
    rgb.outputs[0].default_value = hexlin(base)
    col = rgb.outputs[0]
    uv = _n(nt, "ShaderNodeUVMap")
    uv.uv_map = "UVMap"
    mp = _n(nt, "ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (tex_scale, tex_scale, tex_scale)
    L(uv.outputs["UV"], mp.inputs["Vector"])
    height = None
    smooth_sock = None
    if kit:
        ti = _n(nt, "ShaderNodeTexImage")
        ti.image = kit_image(kit, "color")
        ti.interpolation = "Cubic"
        L(mp.outputs[0], ti.inputs["Vector"])
        bw = _n(nt, "ShaderNodeRGBToBW")
        L(ti.outputs["Color"], bw.inputs[0])
        mean = image_mean_lum(ti.image)
        # f = 1 + detail * (lum/mean - 1)，限制在 [0.55, 1.35]
        dv = _n(nt, "ShaderNodeMath", operation="DIVIDE")
        L(bw.outputs[0], dv.inputs[0]); dv.inputs[1].default_value = mean
        ma = _n(nt, "ShaderNodeMath", operation="MULTIPLY_ADD")
        L(dv.outputs[0], ma.inputs[0]); ma.inputs[1].default_value = detail; ma.inputs[2].default_value = 1.0 - detail
        cl = _n(nt, "ShaderNodeClamp")
        cl.inputs["Min"].default_value = 0.55; cl.inputs["Max"].default_value = 1.35
        L(ma.outputs[0], cl.inputs["Value"])
        sc = _n(nt, "ShaderNodeVectorMath", operation="SCALE")
        L(col, sc.inputs[0]); L(cl.outputs[0], sc.inputs["Scale"])
        col = sc.outputs[0]
        height = bw.outputs[0]
        tr = _n(nt, "ShaderNodeTexImage")
        tr.image = kit_image(kit, "roughness")
        tr.interpolation = "Cubic"
        L(mp.outputs[0], tr.inputs["Vector"])
        mr = _n(nt, "ShaderNodeMapRange")
        L(tr.outputs["Color"], mr.inputs["Value"])
        mr.inputs["From Min"].default_value = 0.0; mr.inputs["From Max"].default_value = 1.0
        mr.inputs["To Min"].default_value = min(1.0, smooth + smooth_var)
        mr.inputs["To Max"].default_value = max(0.0, smooth - smooth_var)
        smooth_sock = mr.outputs[0]
    if rust_kit and rust > 0:
        tz = _n(nt, "ShaderNodeTexImage")
        tz.image = kit_image(rust_kit, "color")
        tz.interpolation = "Cubic"
        mp2 = _n(nt, "ShaderNodeMapping")
        mp2.inputs["Scale"].default_value = (tex_scale * 0.7, tex_scale * 0.7, tex_scale * 0.7)
        mp2.inputs["Location"].default_value = (0.37, 0.11, 0.0)
        L(uv.outputs["UV"], mp2.inputs["Vector"])
        L(mp2.outputs[0], tz.inputs["Vector"])
        sep = _n(nt, "ShaderNodeSeparateColor", mode="HSV")
        L(tz.outputs["Color"], sep.inputs[0])
        m2 = _n(nt, "ShaderNodeMapRange")
        L(sep.outputs[1], m2.inputs["Value"])
        m2.inputs["From Min"].default_value = 0.25; m2.inputs["From Max"].default_value = 0.6
        m2.inputs["To Min"].default_value = 0.0; m2.inputs["To Max"].default_value = rust
        mix = _n(nt, "ShaderNodeMix", data_type="RGBA", blend_type="MIX")
        L(m2.outputs[0], mix.inputs[0]); L(col, mix.inputs[6])
        mix.inputs[7].default_value = hexlin(rust_color or PAL["soviet_rust"])
        col = mix.outputs[2]
    # 缝隙 AO（<=12% 压暗）
    if ao > 0:
        aon = _n(nt, "ShaderNodeAmbientOcclusion", samples=8, only_local=False)
        aon.inputs["Distance"].default_value = 0.08
        am = _n(nt, "ShaderNodeMapRange")
        L(aon.outputs["AO"], am.inputs["Value"])
        am.inputs["To Min"].default_value = 1.0 - ao; am.inputs["To Max"].default_value = 1.0
        sc2 = _n(nt, "ShaderNodeVectorMath", operation="SCALE")
        L(col, sc2.inputs[0]); L(am.outputs[0], sc2.inputs["Scale"])
        col = sc2.outputs[0]
    # —— Phase A2 红警2式手绘质感（全部程序化、确定性；方向性主光/体积 AO/描边在烘焙后处理里统一加）——
    if paint and emit <= 0.0:
        col = _paint_layers(nt, col, base, paint_var, edge, edge_r, grime, grime_h)
    # 焦痕（受损状态，gf_char 由对象属性 K 帧）
    if char_ok:
        ach = _n(nt, "ShaderNodeAttribute", attribute_type="OBJECT", attribute_name="gf_char")
        tc = _n(nt, "ShaderNodeTexCoord")
        nz = _n(nt, "ShaderNodeTexNoise")
        nz.inputs["Scale"].default_value = 3.5; nz.inputs["Detail"].default_value = 6.0
        L(tc.outputs["Object"], nz.inputs["Vector"])
        cr = _n(nt, "ShaderNodeMapRange")
        L(nz.outputs["Fac"], cr.inputs["Value"])
        cr.inputs["From Min"].default_value = 0.50; cr.inputs["From Max"].default_value = 0.58
        mul = _n(nt, "ShaderNodeMath", operation="MULTIPLY")
        L(cr.outputs[0], mul.inputs[0]); L(ach.outputs["Fac"], mul.inputs[1])
        mx = _n(nt, "ShaderNodeMix", data_type="RGBA", blend_type="MIX")
        L(mul.outputs[0], mx.inputs[0]); L(col, mx.inputs[6])
        mx.inputs[7].default_value = hexlin(PAL["soot"])
        col = mx.outputs[2]
    L(col, grp.inputs["Base Color"])
    grp.inputs["Metallic"].default_value = metal
    if smooth_sock is not None:
        L(smooth_sock, grp.inputs["Smoothness"])
    else:
        grp.inputs["Smoothness"].default_value = smooth
    grp.inputs["TeamMask"].default_value = team
    # 自发光：emit * (1 - gf_emit_off)
    aoff = _n(nt, "ShaderNodeAttribute", attribute_type="OBJECT", attribute_name="gf_emit_off")
    em = _n(nt, "ShaderNodeMath", operation="MULTIPLY_ADD")
    L(aoff.outputs["Fac"], em.inputs[0]); em.inputs[1].default_value = -emit; em.inputs[2].default_value = emit
    emc = _n(nt, "ShaderNodeMath", operation="MAXIMUM")
    L(em.outputs[0], emc.inputs[0]); emc.inputs[1].default_value = 0.0
    L(emc.outputs[0], grp.inputs["Emissive"])
    grp.inputs["Emission Color"].default_value = hexlin(emit_color or base)
    # 法线：贴图亮度凹凸 + Cycles 倒角法线（硬表面边缘高光，不需要几何细分）
    nsock = None
    if height is not None and bump > 0:
        bp = _n(nt, "ShaderNodeBump")
        bp.inputs["Strength"].default_value = bump
        bp.inputs["Distance"].default_value = 0.02
        L(height, bp.inputs["Height"])
        nsock = bp.outputs["Normal"]
    if bevel > 0:
        bv = _n(nt, "ShaderNodeBevel", samples=8)
        bv.inputs["Radius"].default_value = bevel
        if nsock is not None:
            L(nsock, bv.inputs["Normal"])
        nsock = bv.outputs["Normal"]
    if nsock is not None:
        L(nsock, grp.inputs["Normal"])
        grp.inputs["Use Normal Input"].default_value = 1.0
    _MATS[name] = mat
    return mat


def _paint_layers(nt, col, base, paint_var, edge, edge_r, grime, grime_h):
    """手绘层：1) 物体空间拉伸噪声做“笔触”明度起伏；2) 倒角法线 vs 几何法线检测硬边，画亮的磨损边；
    3) 低处 + 噪声的泥污。返回新的颜色 socket（线性）。"""
    L = nt.links.new
    tc = _n(nt, "ShaderNodeTexCoord")
    # 1) 笔触：竖向拉长（墙面雨痕/刷痕），±paint_var
    if paint_var > 0:
        mpb = _n(nt, "ShaderNodeMapping")
        mpb.inputs["Scale"].default_value = (28.0, 28.0, 6.0)
        L(tc.outputs["Object"], mpb.inputs["Vector"])
        nb = _n(nt, "ShaderNodeTexNoise")
        nb.inputs["Scale"].default_value = 1.0
        nb.inputs["Detail"].default_value = 3.0
        nb.inputs["Roughness"].default_value = 0.55
        L(mpb.outputs[0], nb.inputs["Vector"])
        mr = _n(nt, "ShaderNodeMapRange")
        L(nb.outputs["Fac"], mr.inputs["Value"])
        mr.inputs["From Min"].default_value = 0.30; mr.inputs["From Max"].default_value = 0.70
        mr.inputs["To Min"].default_value = 1.0 - paint_var; mr.inputs["To Max"].default_value = 1.0 + paint_var
        sc = _n(nt, "ShaderNodeVectorMath", operation="SCALE")
        L(col, sc.inputs[0]); L(mr.outputs[0], sc.inputs["Scale"])
        col = sc.outputs[0]
    geo = _n(nt, "ShaderNodeNewGeometry")
    # 2) 磨损亮边：硬边处倒角法线偏离几何法线
    if edge > 0:
        bv = _n(nt, "ShaderNodeBevel", samples=8)
        bv.inputs["Radius"].default_value = edge_r
        dt = _n(nt, "ShaderNodeVectorMath", operation="DOT_PRODUCT")
        L(bv.outputs["Normal"], dt.inputs[0]); L(geo.outputs["Normal"], dt.inputs[1])
        em = _n(nt, "ShaderNodeMapRange")
        L(dt.outputs["Value"], em.inputs["Value"])
        em.inputs["From Min"].default_value = 0.995; em.inputs["From Max"].default_value = 0.80
        em.inputs["To Min"].default_value = 0.0; em.inputs["To Max"].default_value = edge
        hi = _n(nt, "ShaderNodeMix", data_type="RGBA", blend_type="SCREEN")
        hi.inputs[0].default_value = 0.85
        L(col, hi.inputs[6]); hi.inputs[7].default_value = hexlin("#D8D2C4")
        mx = _n(nt, "ShaderNodeMix", data_type="RGBA", blend_type="MIX")
        L(em.outputs[0], mx.inputs[0]); L(col, mx.inputs[6]); L(hi.outputs[2], mx.inputs[7])
        col = mx.outputs[2]
    # 3) 泥污：离地 grime_h 米内渐强，叠低频噪声斑块
    if grime > 0:
        sz = _n(nt, "ShaderNodeSeparateXYZ")
        L(geo.outputs["Position"], sz.inputs[0])
        zm = _n(nt, "ShaderNodeMapRange")
        L(sz.outputs["Z"], zm.inputs["Value"])
        zm.inputs["From Min"].default_value = 0.0; zm.inputs["From Max"].default_value = grime_h
        zm.inputs["To Min"].default_value = 1.0; zm.inputs["To Max"].default_value = 0.15
        ng = _n(nt, "ShaderNodeTexNoise")
        ng.inputs["Scale"].default_value = 3.0
        ng.inputs["Detail"].default_value = 5.0
        L(tc.outputs["Object"], ng.inputs["Vector"])
        nm = _n(nt, "ShaderNodeMapRange")
        L(ng.outputs["Fac"], nm.inputs["Value"])
        nm.inputs["From Min"].default_value = 0.38; nm.inputs["From Max"].default_value = 0.66
        mul = _n(nt, "ShaderNodeMath", operation="MULTIPLY")
        L(zm.outputs[0], mul.inputs[0]); L(nm.outputs[0], mul.inputs[1])
        amt = _n(nt, "ShaderNodeMath", operation="MULTIPLY", use_clamp=True)
        L(mul.outputs[0], amt.inputs[0]); amt.inputs[1].default_value = grime
        gm = _n(nt, "ShaderNodeMix", data_type="RGBA", blend_type="MULTIPLY")
        L(amt.outputs[0], gm.inputs[0]); L(col, gm.inputs[6]); gm.inputs[7].default_value = hexlin("#6B5440")
        col = gm.outputs[2]
    return col


def standard_materials(side):
    """统一材质语言。side: allies / soviets。返回 {role: material}。"""
    al = side == "allies"
    m = {}
    if al:
        m["armor"] = make_mat("GF_allied_armor", PAL["allied_steel"], kit="painted_steel", metal=0.5, smooth=0.52, detail=0.8, tex_scale=0.9)
        m["armor_lt"] = make_mat("GF_allied_armor_lt", PAL["allied_steel_lt"], kit="painted_steel", metal=0.5, smooth=0.55, detail=0.75, tex_scale=0.9)
        m["armor_dk"] = make_mat("GF_allied_armor_dk", PAL["allied_dark"], kit="painted_steel", metal=0.5, smooth=0.5, detail=0.5)
        m["team"] = make_mat("GF_allied_team", PAL["team_grey"], kit="painted_steel", metal=0.45, smooth=0.55, team=1.0, detail=0.35)
        m["light"] = make_mat("GF_allied_light", PAL["light_warm"], metal=0.1, smooth=0.8, emit=1.0, emit_color=PAL["light_warm"], bevel=0.0, char_ok=False)
    else:
        m["armor"] = make_mat("GF_soviet_armor", PAL["soviet_armor"], kit="worn_steel", metal=0.55, smooth=0.42, detail=0.9, tex_scale=0.8,
                              rust_kit="soviet_armor", rust_color=PAL["soviet_rust"], rust=0.45)
        m["armor_lt"] = make_mat("GF_soviet_armor_lt", "#A3624A", kit="worn_steel", metal=0.55, smooth=0.44, detail=0.45, tex_scale=0.8,
                                 rust_kit="soviet_armor", rust_color=PAL["soviet_rust"], rust=0.35)
        m["armor_dk"] = make_mat("GF_soviet_armor_dk", PAL["soviet_armor_dk"], kit="worn_steel", metal=0.55, smooth=0.4, detail=0.5,
                                 rust_kit="soviet_armor", rust_color=PAL["soviet_rust"], rust=0.4)
        m["team"] = make_mat("GF_soviet_team", PAL["team_grey"], kit="worn_steel", metal=0.45, smooth=0.45, team=1.0, detail=0.35)
        m["light"] = make_mat("GF_soviet_light", PAL["light_tesla"], metal=0.1, smooth=0.8, emit=1.0, emit_color=PAL["light_tesla"], bevel=0.0, char_ok=False)
    m["steel"] = make_mat("GF_bare_steel", "#7E8186", kit="worn_steel", metal=0.85, smooth=0.6, detail=0.4)
    m["dark"] = make_mat("GF_neutral_dark", PAL["neutral_dark"], kit="worn_steel", metal=0.6, smooth=0.45, detail=0.35)
    m["tread"] = make_mat("GF_tread", PAL["tread"], kit="rubber", metal=0.1, smooth=0.25, detail=0.35, tex_scale=2.0)
    m["deck"] = make_mat("GF_deck_plate", "#6C7075" if al else "#6A625A", kit="diamond_plate", metal=0.7, smooth=0.5, detail=0.5, tex_scale=1.6)
    m["glass"] = make_mat("GF_glass", PAL["glass"], metal=0.1, smooth=0.9, emit=0.15, emit_color=PAL["glass"], bevel=0.0, char_ok=False)
    m["concrete"] = make_mat("GF_concrete", PAL["concrete"], kit="concrete", metal=0.0, smooth=0.2, detail=0.5, tex_scale=0.6)
    m["concrete_dk"] = make_mat("GF_concrete_dk", PAL["concrete_dk"], kit="concrete", metal=0.0, smooth=0.2, detail=0.5, tex_scale=0.6)
    m["corrugated"] = make_mat("GF_corrugated_" + side, PAL["allied_steel_lt"] if al else "#8A7564", kit="corrugated", metal=0.6, smooth=0.45, detail=0.5, tex_scale=1.0,
                               rust_kit=None if al else "soviet_armor", rust=0.0 if al else 0.4)
    m["copper"] = make_mat("GF_copper", PAL["copper"], kit="worn_steel", metal=0.9, smooth=0.55, detail=0.3)
    m["insulator"] = make_mat("GF_insulator", PAL["insulator"], metal=0.0, smooth=0.75, bevel=0.006)
    m["soot"] = make_mat("GF_soot", PAL["soot"], kit="concrete", metal=0.0, smooth=0.1, detail=0.4, char_ok=False)
    m["rubble"] = make_mat("GF_rubble", PAL["rubble"], kit="concrete", metal=0.0, smooth=0.15, detail=0.6, tex_scale=1.4, char_ok=False)
    return m


# ------------------------------------------------------------------ 网格工具（bmesh，局部坐标）

def _box_uv(bm, scale=1.0):
    """每个面按主轴做盒式投影 UV（1 UV = 1 m * scale），供贴图与切线使用。"""
    uvl = bm.loops.layers.uv.verify()
    for f in bm.faces:
        n = f.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for lp in f.loops:
            co = lp.vert.co
            if ax == 0:
                u, v = co.y, co.z
            elif ax == 1:
                u, v = co.x, co.z
            else:
                u, v = co.x, co.y
            lp[uvl].uv = (u * scale, v * scale)


def _finish(name, bm, mat, parent, col, loc=(0, 0, 0), rot=(0, 0, 0), smooth=False, sharp_angle=40.0):
    bm.normal_update()
    if smooth:
        for f in bm.faces:
            f.smooth = True
        lim = math.radians(sharp_angle)
        for e in bm.edges:
            if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > lim:
                e.smooth = False
    _box_uv(bm)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    if isinstance(mat, (list, tuple)):
        for m in mat:
            me.materials.append(m)
    else:
        me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    ob.location = loc
    ob.rotation_euler = rot
    if parent is not None:
        ob.parent = parent
    (col or bpy.context.scene.collection).objects.link(ob)
    return ob


def _bevel(bm, width, segments=1, edges=None):
    if width <= 0:
        return
    es = edges if edges is not None else bm.edges[:]
    if not es:
        return
    bmesh.ops.bevel(bm, geom=es, offset=width, offset_type="OFFSET", segments=segments, profile=0.5,
                    affect="EDGES", clamp_overlap=True)


def hull(name, pts, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), bevel=0.02, segments=1):
    """凸包实体：pts 为局部坐标点列（斜面装甲、楔形炮塔都用它），合并共面三角后倒角。"""
    bm = bmesh.new()
    vs = [bm.verts.new(p) for p in pts]
    bmesh.ops.convex_hull(bm, input=vs)
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(1.0), verts=bm.verts[:], edges=bm.edges[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    _bevel(bm, bevel, segments)
    return _finish(name, bm, mat, parent, col, loc, rot)


def box(name, size, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), bevel=0.015, base=False, segments=1):
    sx, sy, sz = size
    z0 = 0.0 if base else -sz / 2
    pts = [(x, y, z) for x in (-sx / 2, sx / 2) for y in (-sy / 2, sy / 2) for z in (z0, z0 + sz)]
    return hull(name, pts, mat, parent, col, loc, rot, bevel=min(bevel, 0.45 * min(size)), segments=segments)


def frustum(name, bot, top, z0, z1, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), bevel=0.02, top_off=(0, 0), segments=1):
    """矩形台体：bot=(sx,sy) 底面、top=(sx,sy) 顶面，top_off 顶面平移（做前倾/后倾斜面）。"""
    pts = []
    for (sx, sy), z, (ox, oy) in ((bot, z0, (0, 0)), (top, z1, top_off)):
        pts += [(ox + x, oy + y, z) for x in (-sx / 2, sx / 2) for y in (-sy / 2, sy / 2)]
    return hull(name, pts, mat, parent, col, loc, rot, bevel=bevel, segments=segments)


def cyl(name, r, depth, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), seg=20, r2=None, bevel=0.01, base=False, smooth=True):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=seg, radius1=r, radius2=r if r2 is None else r2, depth=depth)
    if base:
        bmesh.ops.translate(bm, verts=bm.verts[:], vec=(0, 0, depth / 2))
    if bevel > 0:
        caps = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(50)]
        _bevel(bm, min(bevel, 0.4 * min(r, depth)), 1, caps)
    return _finish(name, bm, mat, parent, col, loc, rot, smooth=smooth)


def ring(name, r_out, r_in, depth, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), seg=24):
    bm = bmesh.new()
    rings = []
    for z in (-depth / 2, depth / 2):
        for r in (r_out, r_in):
            rings.append([bm.verts.new((r * math.cos(2 * math.pi * i / seg), r * math.sin(2 * math.pi * i / seg), z)) for i in range(seg)])
    bo, bi, to, ti = rings
    for i in range(seg):
        j = (i + 1) % seg
        bm.faces.new((bo[i], bo[j], to[j], to[i]))
        bm.faces.new((bi[j], bi[i], ti[i], ti[j]))
        bm.faces.new((to[i], to[j], ti[j], ti[i]))
        bm.faces.new((bo[j], bo[i], bi[i], bi[j]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return _finish(name, bm, mat, parent, col, loc, rot, smooth=True)


def sphere(name, r, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), scale=(1, 1, 1), seg=16, rings_=10):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=seg, v_segments=rings_, radius=r)
    bmesh.ops.scale(bm, vec=scale, verts=bm.verts[:])
    return _finish(name, bm, mat, parent, col, loc, rot, smooth=True, sharp_angle=80)


def capsule(name, r, length, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), scale_xy=(1, 1), seg=12, down=True):
    """竖直胶囊（肢体）：down=True 时从原点向 -Z 延伸 length（关节在原点，便于旋转）。"""
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=seg, v_segments=8, radius=r)
    half = length / 2
    for v in bm.verts:
        v.co.z += half if v.co.z > 0 else -half
        v.co.x *= scale_xy[0]
        v.co.y *= scale_xy[1]
    off = -half if down else half
    bmesh.ops.translate(bm, verts=bm.verts[:], vec=(0, 0, off))
    return _finish(name, bm, mat, parent, col, loc, rot, smooth=True, sharp_angle=80)


def empty(name, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), size=0.1):
    e = bpy.data.objects.new(name, None)
    e.empty_display_size = size
    e.location = loc
    e.rotation_euler = rot
    if parent is not None:
        e.parent = parent
    (col or bpy.context.scene.collection).objects.link(e)
    return e


def mesh_from(name, verts, faces, mat, parent=None, col=None, loc=(0, 0, 0), rot=(0, 0, 0), smooth=False, bevel=0.0):
    bm = bmesh.new()
    vs = [bm.verts.new(v) for v in verts]
    for f in faces:
        bm.faces.new([vs[i] for i in f])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    _bevel(bm, bevel)
    return _finish(name, bm, mat, parent, col, loc, rot, smooth=smooth)


def join(objs, name):
    """合并多个网格物体（同父级）为一个，减少物体数与动画量；保持材质槽。"""
    objs = [o for o in objs if o.type == "MESH"]
    bpy.context.view_layer.update()
    if len(objs) == 1:
        objs[0].name = name
        return objs[0]
    target = objs[0]
    parent = target.parent
    pinv = parent.matrix_world.inverted() if parent else Matrix.Identity(4)
    bm = bmesh.new()
    mats = []
    for o in objs:
        tmp = bmesh.new()
        tmp.from_mesh(o.data)
        m = pinv @ o.matrix_world if parent else o.matrix_world
        bmesh.ops.transform(tmp, matrix=m, verts=tmp.verts[:])
        remap = []
        for mm in o.data.materials:
            if mm not in mats:
                mats.append(mm)
            remap.append(mats.index(mm))
        for f in tmp.faces:
            f.material_index = remap[f.material_index] if remap else 0
        me_tmp = bpy.data.meshes.new("_tmp")
        tmp.to_mesh(me_tmp)
        tmp.free()
        bm.from_mesh(me_tmp)
        bpy.data.meshes.remove(me_tmp)
    cols = list(target.users_collection)
    for o in objs:
        me = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if me.users == 0:
            bpy.data.meshes.remove(me)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for mm in mats:
        me.materials.append(mm)
    ob = bpy.data.objects.new(name, me)
    ob.parent = parent
    for c in cols:
        c.objects.link(ob)
    return ob


# ------------------------------------------------------------------ 母版骨架

class Master:
    """按灰模规格（tools/art/art_greybox_spec.py build_spec）搭建与模板一致的场景骨架。"""

    def __init__(self, spec, stage="wip"):
        self.spec = spec
        self.did = spec["defId"]
        self.stage = stage
        self.scene = gl.reset_scene()
        for c in gl.COLLECTIONS:
            gl.ensure_collection(c)
        self.parts = spec["parts"]
        self.root, self.cam, self.sun = gl.build_rig(self.scene, ortho_scale=self.parts[0]["orthoScale"])
        gl.build_shadow_catcher()
        gl.build_reference(spec.get("footprint") or (1, 1), self.parts[0]["orthoScale"])
        gl.ensure_master_group()
        gl.ensure_view_layer_passes(self.scene)
        self.layout = gl.layout_anims(self.parts)
        self.anim = {p: {a["name"]: a for a in lst} for p, lst in self.layout.items()}
        self.part_root = {}
        self.col = {}
        for part in self.parts:
            pn = part["part"]
            col = bpy.data.collections[gl.PART_COLLECTIONS[pn]]
            pr = bpy.data.objects.new(f"GF_Part_{pn}", None)
            pr.empty_display_size = 0.3
            pr.parent = self.root
            col.objects.link(pr)
            self.part_root[pn] = pr
            self.col[pn] = col

    def frames(self, part, anim):
        """返回 [(时间轴帧, 动画内帧序号 f, 帧数 n)]。"""
        a = self.anim[part][anim]
        return [(a["start"] + f * a["step"], f, a["frames"]) for f in range(a["frames"])]

    def attach(self, part, name, loc, parent=None):
        e = bpy.data.objects.new(f"ATT_{part}_{name}", None)
        e.empty_display_type = "SPHERE"
        e.empty_display_size = 0.06
        e.parent = parent or self.part_root[part]
        e.location = loc
        bpy.data.collections["GF_Attach"].objects.link(e)
        return e

    def finish(self, out, provenance):
        # 动作命名 GF_<defId>_<objectName>；全部关键帧常量插值（烘焙只采样整帧，避免插值歧义）
        for ob in bpy.data.objects:
            ad = ob.animation_data
            if ad and ad.action:
                ad.action.name = f"GF_{self.did}_{ob.name}"
                for fc in ad.action.fcurves:
                    for kp in fc.keyframe_points:
                        kp.interpolation = "CONSTANT"
        gl.build_compositor(self.scene, "//bake_frames/", with_shadow=True, with_preview=False)
        gl.set_scene_meta(self.scene, {
            "gf_spec_version": gl.SPEC_VERSION,
            "gf_def_id": self.did,
            "gf_kind": self.spec["kind"],
            "gf_side": self.spec["side"],
            "gf_stage": self.stage,
            "gf_footprint": self.spec.get("footprint") or [],
            "gf_pitch_deg": gl.PITCH_DEG,
            "gf_wu_per_m": gl.WU_PER_M,
            "gf_sun_euler_unity": list(gl.SUN_EULER_UNITY),
            "gf_parts": [{k: v for k, v in p.items() if k != "anims"} for p in self.parts],
            "gf_anims": self.layout,
            "gf_action_naming": "GF_{defId}_{objectName}",
            "gf_source": "tools/art/blender/masters/（程序化/参数化建模，Phase A 风格样张）",
            "gf_provenance": provenance,
        })
        gl.write_readme()
        self.scene.frame_set(1)
        out = Path(out).resolve()
        out.parent.mkdir(parents=True, exist_ok=True)
        # 贴图用相对路径（相对 .blend 所在目录）引用 art/materials/cc0
        gl.save(out)
        bpy.ops.file.make_paths_relative()
        gl.save(out)
        bak = out.with_suffix(".blend1")
        if bak.exists():
            bak.unlink()
        n_obj = sum(1 for o in bpy.data.objects if o.type == "MESH")
        n_tri = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in bpy.data.objects if o.type == "MESH")
        print(f"[GF Master] {self.did}: meshes={n_obj} tris={n_tri} frames={self.scene.frame_end} -> {out}")


# ------------------------------------------------------------------ 动画工具

def key(ob, t, loc=None, rot=None, scale=None, hide=None, props=None):
    if loc is not None:
        ob.location = loc
        ob.keyframe_insert("location", frame=t)
    if rot is not None:
        ob.rotation_euler = rot
        ob.keyframe_insert("rotation_euler", frame=t)
    if scale is not None:
        ob.scale = scale
        ob.keyframe_insert("scale", frame=t)
    if hide is not None:
        ob.hide_render = hide
        ob.keyframe_insert("hide_render", frame=t)
    if props:
        for k, v in props.items():
            ob[k] = v
            ob.keyframe_insert(f'["{k}"]', frame=t)


def set_props(objs, **props):
    for o in objs:
        for k, v in props.items():
            o[k] = v
