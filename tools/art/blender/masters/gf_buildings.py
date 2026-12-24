"""建筑参数化母版：ra2_allied_power_plant（盟军发电厂：蓝灰钢 + 混凝土，屋顶两座圆形涡轮塔，中央暖色指示灯）
/ ra2_tesla_reactor（苏军磁能反应炉：厚重红褐基座，顶部两座铜线圈塔，蓝白电弧核心）。

占地 2×2，主体占满 95%，原点 = 占地中心地面。动画按规格单与 art-bible §8：
build_up 12@12（第 0 帧只有地基，按层自下而上升起，末帧 = idle 第 0 帧）、idle 4@6（风扇/电弧/灯光循环）、
damaged 4@6（焦痕、断裂构件、灯光闪烁减弱）、destroyed 1（废墟，高度 <= 35%，无阵营色、无自发光）。
"""
import math

from gf_kit import PAL, box, cyl, empty, frustum, hull, join, key, make_mat, mesh_from, ring, sphere, standard_materials


def prand(i, k=0):
    """确定性伪随机 [0,1)（无 RNG，避免任何随机源）。"""
    x = math.sin(i * 12.9898 + k * 78.233) * 43758.5453
    return x - math.floor(x)


class Building:
    def __init__(self, M, side):
        self.M = M
        # 建筑正面朝向镜头（南，-Y）：全部几何挂在旋转 180° 的容器下，设计时按“正面 = +Y”建模
        self.pr = empty("building_front", M.part_root["building"], M.col["building"], rot=(0, 0, math.pi))
        self.col = M.col["building"]
        self.m = standard_materials(side)
        self.tiers = []          # (empty, z_base, z_top)
        self.intact = []         # 完好状态的全部网格（destroyed 隐藏）
        self.rubble = []         # 废墟网格（只在 destroyed 显示）
        self.damage_only = []    # 只在 damaged 显示（裂缝、断件）
        self.hide_in_damage = []  # damaged 时隐藏（被打掉的部件）
        self.lights = []         # 功能灯（gf_emit_off 控制）

    def tier(self, name, z0, z1):
        e = empty(f"building_tier_{name}", self.pr, self.col, loc=(0, 0, z0))
        self.tiers.append((e, z0, z1))
        return e

    def track(self, ob):
        self.intact.append(ob)
        for ch in ob.children_recursive:
            if ch.type == "MESH":
                self.intact.append(ch)
        return ob

    def meshes_under(self, root):
        return [o for o in root.children_recursive if o.type == "MESH"]

    def make_rubble(self, footprint=1.9, max_h=0.42, team_free=True):
        m = self.m
        pr, col = self.pr, self.col
        r = []
        r.append(box("building_ruin_slab", (footprint, footprint, 0.07), m["concrete_dk"], pr, col, loc=(0, 0, 0), base=True, bevel=0.02))
        # 残墙（锯齿高度）
        for i in range(10):
            a = 2 * math.pi * i / 10
            x, y = math.cos(a) * 0.62, math.sin(a) * 0.62
            h = 0.12 + 0.25 * prand(i, 1) * (max_h / 0.42)
            r.append(box(f"building_ruin_wall_{i}", (0.30, 0.09, h), m["armor_dk"] if i % 3 else m["concrete"], pr, col,
                         loc=(x, y, 0.06), rot=(0.12 * (prand(i, 2) - 0.5), 0.15 * (prand(i, 3) - 0.5), a + math.pi / 2), base=True, bevel=0.015))
        # 碎块堆
        for i in range(26):
            rr = 0.55 * math.sqrt(prand(i, 4))
            a = 2 * math.pi * prand(i, 5)
            s = 0.07 + 0.11 * prand(i, 6)
            r.append(box(f"building_ruin_chunk_{i}", (s, s * (0.6 + prand(i, 7)), s * 0.6), m["rubble"] if i % 2 else m["armor_dk"], pr, col,
                         loc=(math.cos(a) * rr, math.sin(a) * rr, 0.07 + s * 0.2), rot=(prand(i, 8) * 1.2, prand(i, 9) * 1.2, a), bevel=0.01))
        # 扭曲的钢梁
        for i in range(4):
            a = math.pi / 4 + i * math.pi / 2
            r.append(box(f"building_ruin_beam_{i}", (0.05, 0.6, 0.05), m["dark"], pr, col,
                         loc=(math.cos(a) * 0.35, math.sin(a) * 0.35, 0.18), rot=(0.5 * (prand(i, 10) - 0.5), 0.7, a), bevel=0.0))
        for o in r:
            o["gf_char"] = 0.9
        self.rubble += r

    def animate(self, idle_fn, damaged_fn):
        M = self.M
        intact = list(dict.fromkeys(self.intact))
        intact_set = set(intact)
        # build_up：第 0 帧只有地基（tier 0），之后各层按高度依次从底部升起
        H = max(z1 for _, _, z1 in self.tiers)
        fr = M.frames("building", "build_up")
        n = len(fr)
        for t, f, _ in fr:
            p = f / (n - 1)
            level = p * H * 1.0001
            for i, (e, z0, z1) in enumerate(self.tiers):
                if i == 0:
                    key(e, t, scale=(1, 1, 1), hide=False)
                    continue
                if f == 0:
                    s = 0.0
                else:
                    s = max(0.0, min(1.0, (level - z0) / max(1e-3, z1 - z0)))
                key(e, t, scale=(1, 1, max(s, 1e-3)))
            for o in intact:
                key(o, t, hide=False, props={"gf_char": 0.0, "gf_emit_off": 1.0 if f < n - 1 else 0.0})
            for o in self.rubble + self.damage_only:
                key(o, t, hide=True)
            idle_fn(t, 0, 4, build=(f < n - 1))
            # 未升起的层：整体隐藏（scale≈0 时仍可能有薄片）
            for i, (e, z0, z1) in enumerate(self.tiers[1:], 1):
                vis = f > 0 and level > z0 + 1e-3
                for o in self.meshes_under(e):
                    if o in intact_set:
                        key(o, t, hide=not vis)
        for t, f, nn in M.frames("building", "idle"):
            for e, _, _ in self.tiers:
                key(e, t, scale=(1, 1, 1))
            for o in intact:
                key(o, t, hide=False, props={"gf_char": 0.0, "gf_emit_off": 0.0})
            for o in self.rubble + self.damage_only:
                key(o, t, hide=True)
            idle_fn(t, f, nn)
        for t, f, nn in M.frames("building", "damaged"):
            for e, _, _ in self.tiers:
                key(e, t, scale=(1, 1, 1))
            for o in intact:
                key(o, t, hide=o in self.hide_in_damage, props={"gf_char": 0.85, "gf_emit_off": 0.0})
            for o in self.damage_only:
                key(o, t, hide=False, props={"gf_char": 0.6})
            for o in self.rubble:
                key(o, t, hide=True)
            damaged_fn(t, f, nn)
        for t, f, nn in M.frames("building", "destroyed"):
            for e, _, _ in self.tiers:
                key(e, t, scale=(1, 1, 1))
            for o in intact + self.damage_only:
                key(o, t, hide=True)
            for o in self.rubble:
                key(o, t, hide=False)
            idle_fn(t, 0, 4)


# ------------------------------------------------------------------ 盟军发电厂

def build_power_plant(M):
    B = Building(M, "allies")
    m = B.m
    col = B.col
    F = 1.9
    t0 = B.tier("foundation", 0.0, 0.08)
    B.track(box("building_foundation", (F, F, 0.08), m["concrete"], t0, col, base=True, bevel=0.025))
    B.track(box("building_apron", (F * 0.92, F * 0.92, 0.012), m["concrete_dk"], t0, col, loc=(0, 0, 0.08), base=True, bevel=0.004))
    for i, (x, y) in enumerate(((-0.86, -0.86), (0.86, -0.86), (-0.86, 0.86), (0.86, 0.86))):
        B.track(box(f"building_corner_post_{i}", (0.1, 0.1, 0.06), m["armor_dk"], t0, col, loc=(x, y, 0.08), base=True, bevel=0.01))
    # 主厂房（后部，波纹钢墙 + 钢框架）
    t1 = B.tier("hall", 0.09, 0.86)
    hz = 0.0
    B.track(box("building_hall", (1.6, 1.06, 0.74), m["corrugated"], t1, col, loc=(0, -0.36, hz), base=True, bevel=0.02))
    for i, x in enumerate((-0.78, -0.26, 0.26, 0.78)):
        B.track(box(f"building_hall_column_{i}", (0.07, 1.10, 0.76), m["armor"], t1, col, loc=(x, -0.36, hz), base=True, bevel=0.012))
    B.track(box("building_hall_door", (0.36, 0.03, 0.40), m["armor_dk"], t1, col, loc=(-0.45, 0.175, hz), base=True, bevel=0.008))
    for k in range(4):
        B.track(box(f"building_hall_door_slat_{k}", (0.34, 0.034, 0.012), m["dark"], t1, col, loc=(-0.45, 0.176, hz + 0.06 + k * 0.085), base=True, bevel=0.0))
    for k in range(3):
        B.track(box(f"building_hall_window_{k}", (0.16, 0.03, 0.10), m["glass"], t1, col, loc=(0.12 + k * 0.22, 0.175, hz + 0.48), base=True, bevel=0.0))
    # 屋顶 + 阵营色外沿压条
    t2 = B.tier("roof", 0.83, 0.92)
    B.track(box("building_roof", (1.66, 1.12, 0.05), m["armor_lt"], t2, col, loc=(0, -0.36, 0.0), base=True, bevel=0.015))
    for i, (sx, sy, x, y) in enumerate(((1.70, 0.05, 0, 0.20), (1.70, 0.05, 0, -0.92), (0.05, 1.12, -0.85, -0.36), (0.05, 1.12, 0.85, -0.36))):
        B.track(box(f"building_roof_team_{i}", (sx, sy, 0.05), m["team"], t2, col, loc=(x, y, 0.03), base=True, bevel=0.01))
    B.track(box("building_roof_vent", (0.36, 0.22, 0.08), m["deck"], t2, col, loc=(0.0, -0.62, 0.05), base=True, bevel=0.01))
    # 前院：变压器 + 绝缘子
    t3 = B.tier("yard", 0.09, 0.42)
    for i, x in enumerate((0.22, 0.62)):
        B.track(box(f"building_transformer_{i}", (0.26, 0.2, 0.2), m["armor"], t3, col, loc=(x, 0.55, 0.0), base=True, bevel=0.02))
        for k in range(5):
            B.track(box(f"building_transformer_{i}_fin{k}", (0.02, 0.22, 0.16), m["armor_dk"], t3, col, loc=(x - 0.1 + k * 0.05, 0.55, 0.02), base=True, bevel=0.0))
        for k in range(3):
            B.track(cyl(f"building_transformer_{i}_ins{k}", 0.022, 0.12, m["insulator"], t3, col, loc=(x - 0.08 + k * 0.08, 0.55, 0.2), base=True, seg=10, bevel=0.0))
    B.track(box("building_fence_front", (1.7, 0.02, 0.07), m["dark"], t3, col, loc=(0, 0.88, 0.0), base=True, bevel=0.0))
    # 屋顶两座圆形涡轮塔（对称剪影）
    t4 = B.tier("towers", 0.88, 1.72)
    fans = []
    for i, x in enumerate((-0.42, 0.42)):
        tw = empty(f"building_tower_{i}", t4, col, loc=(x, -0.36, 0.0))
        B.track(cyl(f"building_tower_{i}_shell", 0.30, 0.72, m["armor_lt"], tw, col, base=True, seg=32, bevel=0.02))
        for k, z in enumerate((0.14, 0.40, 0.64)):
            B.track(ring(f"building_tower_{i}_band{k}", 0.315, 0.295, 0.035, m["armor_dk"], tw, col, loc=(0, 0, z), seg=32))
        B.track(ring(f"building_tower_{i}_lip", 0.32, 0.25, 0.05, m["armor"], tw, col, loc=(0, 0, 0.74), seg=32))
        B.track(cyl(f"building_tower_{i}_well", 0.255, 0.02, m["dark"], tw, col, loc=(0, 0, 0.70), seg=28, bevel=0.0))
        fan = empty(f"building_tower_{i}_fan", tw, col, loc=(0, 0, 0.72))
        B.track(cyl(f"building_tower_{i}_hub", 0.05, 0.05, m["steel"], fan, col, seg=12, bevel=0.005))
        blades = []
        for k in range(4):
            a = k * math.pi / 2
            bl = box(f"building_tower_{i}_blade{k}", (0.21, 0.07, 0.012), m["steel"], fan, col,
                     loc=(math.cos(a) * 0.13, math.sin(a) * 0.13, 0.0), rot=(0.35, 0, a), bevel=0.003)
            B.track(bl)
            blades.append(bl)
        # 格栅
        for k in range(5):
            B.track(box(f"building_tower_{i}_grille{k}", (0.5, 0.012, 0.012), m["dark"], tw, col, loc=(0, -0.2 + k * 0.1, 0.76), base=True, bevel=0.0))
        fans.append((fan, blades))
        # 塔基管道连到厂房
        B.track(box(f"building_tower_{i}_duct", (0.16, 0.22, 0.10), m["armor_dk"], t4, col, loc=(x, 0.0, 0.0), base=True, bevel=0.015))
    # 中央指示灯（暖黄，运转时脉动）
    t5 = B.tier("beacon", 0.92, 1.14)
    B.track(cyl("building_beacon_base", 0.07, 0.10, m["armor_dk"], t5, col, loc=(0, -0.36, 0.0), base=True, seg=16))
    beacon = cyl("building_beacon_light", 0.055, 0.09, m["light"], t5, col, loc=(0, -0.36, 0.10), base=True, seg=16, bevel=0.0)
    B.track(beacon)
    B.lights.append(beacon)
    side_lights = []
    for i, x in enumerate((-0.7, 0.7)):
        lt = box(f"building_side_light_{i}", (0.06, 0.03, 0.04), m["light"], t1, col, loc=(x, 0.185, 0.62), base=True, bevel=0.0)
        B.track(lt)
        side_lights.append(lt)
    # 受损：裂缝 + 焦黑破洞，右塔风扇断叶
    for i in range(5):
        a = 0.4 + i * 0.5
        B.damage_only.append(box(f"building_dmg_crack_{i}", (0.25, 0.018, 0.006), m["soot"], t2, col,
                                 loc=(-0.6 + i * 0.28, 0.0 - 0.08 * math.sin(i), 0.052), rot=(0, 0, a), base=True, bevel=0.0))
    B.damage_only.append(cyl("building_dmg_hole", 0.13, 0.012, m["soot"], t2, col, loc=(0.25, -0.1, 0.05), base=True, seg=10, bevel=0.0))
    B.damage_only.append(box("building_dmg_plate", (0.2, 0.15, 0.02), m["armor_lt"], t3, col, loc=(-0.4, 0.55, 0.01), rot=(0.4, 0.2, 0.6), base=True))
    B.hide_in_damage += [fans[1][1][1], fans[1][1][3]]
    B.make_rubble(F, max_h=0.42)

    def idle(t, f, n, build=False):
        for i, (fan, _) in enumerate(fans):
            key(fan, t, rot=(0, 0, (math.pi / 2) * f / n * (1 if i == 0 else -1)))
        if not build:
            key(beacon, t, props={"gf_emit_off": (0.0, 0.25, 0.5, 0.25)[f % 4]})

    def damaged(t, f, n):
        for i, (fan, _) in enumerate(fans):
            key(fan, t, rot=(0, 0, (0.0, 0.12, 0.2, 0.08)[f] * (1 if i == 0 else -1)))
        key(beacon, t, props={"gf_emit_off": (0.4, 1.0, 0.6, 1.0)[f]})
        for lt in side_lights:
            key(lt, t, props={"gf_emit_off": (1.0, 0.5, 1.0, 0.7)[f]})

    B.animate(idle, damaged)
    M.attach("building", "fx_smoke_0", (-0.42, -0.36, 1.66), parent=B.pr)
    M.attach("building", "fx_smoke_1", (0.42, -0.36, 1.66), parent=B.pr)
    M.attach("building", "fx_fire_0", (0.25, -0.1, 0.95), parent=B.pr)
    M.attach("building", "overhead", (0.0, 0.0, 2.14))


# ------------------------------------------------------------------ 苏军磁能反应炉

def arc_mesh(name, p0, p1, seed, mat, parent, col, amp=0.07, n=9, w=0.016):
    """锯齿电弧：p0->p1 之间按确定性偏移的折线，方形截面细管（单网格）。"""
    pts = []
    for i in range(n + 1):
        t = i / n
        x = p0[0] + (p1[0] - p0[0]) * t
        y = p0[1] + (p1[1] - p0[1]) * t
        z = p0[2] + (p1[2] - p0[2]) * t + math.sin(math.pi * t) * 0.10
        if 0 < i < n:
            x += amp * (prand(seed * 31 + i, 1) - 0.5) * 2
            y += amp * (prand(seed * 31 + i, 2) - 0.5) * 2
            z += amp * (prand(seed * 31 + i, 3) - 0.5) * 2
        pts.append((x, y, z))
    verts, faces = [], []
    for i, (x, y, z) in enumerate(pts):
        for dx, dz in ((-w, -w), (w, -w), (w, w), (-w, w)):
            verts.append((x + dx, y, z + dz))
    for i in range(n):
        a, b = i * 4, (i + 1) * 4
        for k in range(4):
            faces.append((a + k, a + (k + 1) % 4, b + (k + 1) % 4, b + k))
    return mesh_from(name, verts, faces, mat, parent, col)


def build_tesla_reactor(M):
    B = Building(M, "soviets")
    m = B.m
    col = B.col
    F = 1.9
    t0 = B.tier("foundation", 0.0, 0.08)
    B.track(box("building_foundation", (F, F, 0.08), m["concrete_dk"], t0, col, base=True, bevel=0.025))
    # 八角形厚重基座（倒角四角），阵营色外沿
    t1 = B.tier("base", 0.08, 0.46)
    c = 0.80
    k_ = 0.26
    oct_pts = [(c, c - k_), (c - k_, c), (-c + k_, c), (-c, c - k_), (-c, -c + k_), (-c + k_, -c), (c - k_, -c), (c, -c + k_)]
    B.track(hull("building_base", [(x, y, 0.0) for x, y in oct_pts] + [(x * 0.9, y * 0.9, 0.34) for x, y in oct_pts], m["armor"], t1, col, bevel=0.03))
    B.track(hull("building_base_team", [(x * 1.02, y * 1.02, 0.0) for x, y in oct_pts] + [(x * 1.02, y * 1.02, 0.07) for x, y in oct_pts], m["team"], t1, col, bevel=0.012))
    for i, (x, y) in enumerate(oct_pts):
        B.track(box(f"building_base_buttress_{i}", (0.10, 0.10, 0.30), m["armor_dk"], t1, col, loc=(x * 0.93, y * 0.93, 0.03), rot=(0, 0, math.atan2(y, x)), base=True, bevel=0.015))
    # 中央反应筒 + 观察窗发光带
    t2 = B.tier("drum", 0.42, 1.12)
    B.track(cyl("building_drum", 0.46, 0.64, m["armor_lt"], t2, col, base=True, seg=36, bevel=0.025))
    for k, z in enumerate((0.08, 0.54)):
        B.track(ring(f"building_drum_band_{k}", 0.48, 0.44, 0.06, m["armor_dk"], t2, col, loc=(0, 0, z), seg=36))
    glow = ring("building_drum_glow", 0.465, 0.40, 0.07, m["light"], t2, col, loc=(0, 0, 0.31), seg=36)
    B.track(glow)
    B.lights.append(glow)
    B.track(cyl("building_drum_cap", 0.40, 0.08, m["armor_dk"], t2, col, loc=(0, 0, 0.64), base=True, seg=32, bevel=0.02))
    # 背面烟囱/管道
    t3 = B.tier("pipes", 0.42, 1.10)
    for i, x in enumerate((-0.55, 0.55)):
        B.track(cyl(f"building_stack_{i}", 0.08, 0.62, m["armor_dk"], t3, col, loc=(x, -0.55, 0.0), base=True, seg=16))
        B.track(ring(f"building_stack_{i}_lip", 0.095, 0.06, 0.04, m["dark"], t3, col, loc=(x, -0.55, 0.62), seg=16))
        B.track(cyl(f"building_pipe_{i}", 0.05, 0.5, m["steel"], t3, col, loc=(x * 0.6, -0.45, 0.20), rot=(0, math.pi / 2, 0), seg=12))
    # 顶部两座铜线圈塔
    t4 = B.tier("coils", 1.12, 2.0)
    coils = []
    tops = []
    for i, x in enumerate((-0.30, 0.30)):
        tw = empty(f"building_coil_{i}", t4, col, loc=(x, 0.05, 0.0))
        B.track(cyl(f"building_coil_{i}_post", 0.09, 0.55, m["insulator"], tw, col, base=True, seg=14, bevel=0.0))
        rings_ = []
        for k in range(5):
            rr = 0.19 - k * 0.014   # Phase A2：线圈加粗（斜视角 720p 下可读）
            rg = ring(f"building_coil_{i}_ring{k}", rr, rr - 0.05, 0.06, m["copper"], tw, col, loc=(0, 0, 0.12 + k * 0.09), seg=24)
            B.track(rg)
            rings_.append(rg)
        top = sphere(f"building_coil_{i}_electrode", 0.11, m["light"], tw, col, loc=(0, 0, 0.66), seg=18, rings_=10)
        B.track(top)
        B.lights.append(top)
        tops.append((x, 0.05, 1.12 + 0.66))
        coils.append((tw, rings_, top))
    # 电弧：两塔之间 + 塔到反应筒，4 种形态逐帧切换
    arcs = []
    lt_mat = m["light"]
    for v in range(4):
        group = []
        group.append(arc_mesh(f"building_arc_{v}_bridge", (tops[0][0] + 0.08, 0.05, 1.78), (tops[1][0] - 0.08, 0.05, 1.78), v + 1, lt_mat, B.pr, col))
        sx = -1 if v % 2 == 0 else 1
        group.append(arc_mesh(f"building_arc_{v}_down", (sx * 0.30, 0.10, 1.72), (sx * 0.14, 0.32, 1.12), v + 11, lt_mat, B.pr, col, amp=0.05, n=7))
        arcs.append(group)
    # 受损
    for i in range(6):
        B.damage_only.append(box(f"building_dmg_crack_{i}", (0.22, 0.02, 0.006), m["soot"], t1, col,
                                 loc=(-0.55 + i * 0.22, 0.55 - 0.1 * (i % 2), 0.342), rot=(0, 0, 0.5 + i * 0.7), base=True, bevel=0.0))
    B.damage_only.append(box("building_dmg_plate", (0.22, 0.16, 0.025), m["armor_lt"], t1, col, loc=(0.5, 0.75, 0.0), rot=(0.3, 0.5, 0.4), base=True))
    B.hide_in_damage += [coils[1][1][4], coils[1][1][3]]
    B.make_rubble(F, max_h=0.42)

    def idle(t, f, n, build=False):
        for v, g in enumerate(arcs):
            for o in g:
                key(o, t, hide=build or (v != f % 4))
        if not build:
            key(glow, t, props={"gf_emit_off": (0.0, 0.3, 0.1, 0.35)[f % 4]})
            for _, _, top in coils:
                key(top, t, props={"gf_emit_off": (0.0, 0.2, 0.0, 0.25)[f % 4]})

    def damaged(t, f, n):
        for v, g in enumerate(arcs):
            for o in g:
                key(o, t, hide=not (v == f and f in (0, 2)))
        key(glow, t, props={"gf_emit_off": (0.5, 0.9, 0.6, 1.0)[f]})
        for _, _, top in coils:
            key(top, t, props={"gf_emit_off": (0.3, 0.8, 0.4, 0.9)[f]})

    # destroyed 时电弧隐藏：在 animate 之后补帧
    B.animate(idle, damaged)
    for t, f, n in M.frames("building", "destroyed"):
        for g in arcs:
            for o in g:
                key(o, t, hide=True)
    M.attach("building", "fx_smoke_0", (-0.55, -0.55, 1.15), parent=B.pr)
    M.attach("building", "fx_smoke_1", (0.55, -0.55, 1.15), parent=B.pr)
    M.attach("building", "fx_fire_0", (0.0, -0.30, 1.0), parent=B.pr)
    M.attach("building", "overhead", (0.0, 0.0, 2.14))


def build(M):
    if M.did == "ra2_allied_power_plant":
        build_power_plant(M)
    else:
        build_tesla_reactor(M)
    return {"notes": "参数化建筑（分层升起/受损/废墟），CC0 材质包 + GF_MasterSurface"}
