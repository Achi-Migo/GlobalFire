"""主战坦克参数化母版：ra2_grizzly（盟军，轻快方正）/ ra2_rhino（苏军，宽厚焊接感）。

部件：hull（车体+履带+负重轮+炮塔座圈）与 turret（炮塔+炮管），炮塔绕 (0,0) 旋转。
动画（按规格单）：hull idle 1 帧 / move 2 帧@10（履带节距相位 0 与 1/2 交替 + 负重轮转动，循环无缝）；
turret idle 1 帧 / fire 3 帧@15（炮管后坐 -0.13 / -0.06 / 0 m + 炮口焰仅第 0 帧）。
"""
import math

from gf_kit import (PAL, box, cyl, empty, frustum, hull, join, key, make_mat, ring, sphere, standard_materials)

STYLE = {
    # Phase A2（红警2式厚重感）：车体加宽、履带加宽、炮塔放大、炮管加粗（720p 斜视角下 >= 3 px）
    "ra2_grizzly": dict(side="allies", length=2.30, width=1.36, track_w=0.35, wheel_r=0.12, wheels=6, wheel_z=0.135,
                        skirts=True, hull_top=0.47, ring_r=0.37, barrel_r=0.060, barrel_len=0.98, turret="wedge", turret_k=1.22),
    "ra2_rhino": dict(side="soviets", length=2.36, width=1.46, track_w=0.40, wheel_r=0.155, wheels=5, wheel_z=0.165,
                      skirts=False, hull_top=0.47, ring_r=0.42, barrel_r=0.074, barrel_len=1.02, turret="cast", turret_k=1.10),
}


def track_path(y0, y1, r, zc, z_bot, z_top):
    """履带中心线：底部直段 + 前后半圆（以 zc 为圆心）+ 顶部直段；返回 (总长, 采样函数 s->(y,z,角度))。"""
    rb = zc - z_bot      # 前后轮半径（底边到圆心）
    rt = z_top - zc
    rr = (rb + rt) / 2
    straight = y1 - y0
    L = 2 * straight + 2 * math.pi * rr

    def at(s):
        s %= L
        if s < straight:                       # 底部，向前 (+y)
            return y0 + s, z_bot, 0.0
        s -= straight
        if s < math.pi * rr:                   # 前半圆，向上
            a = -math.pi / 2 + s / rr
            return y1 + rr * math.cos(a), zc + rr * math.sin(a), a + math.pi / 2
        s -= math.pi * rr
        if s < straight:                       # 顶部，向后
            return y1 - s, z_top, math.pi
        s -= straight
        a = math.pi / 2 + s / rr               # 后半圆，向下
        return y0 + rr * math.cos(a), zc + rr * math.sin(a), a + math.pi / 2
    return L, at


def build_tracks(M, mats, st, x, pr, col):
    """一侧履带：两种相位网格（0 / 半节距），move 动画交替显示。"""
    half = st["length"] / 2
    y0, y1 = -half + 0.2, half - 0.2
    zc, z_bot, z_top = 0.19, 0.03, 0.35 if st["skirts"] else 0.37
    L, at = track_path(y0, y1, 0.0, zc, z_bot, z_top)
    pitch = 0.078
    n = int(round(L / pitch))
    pitch = L / n
    variants = []
    for v in range(2):
        links = []
        for i in range(n):
            y, z, a = at(i * pitch + v * pitch / 2)
            links.append(box(f"tmp_link_{v}_{i}", (st["track_w"], pitch * 0.82, 0.045), mats["tread"], pr, col,
                             loc=(x, y, z), rot=(a, 0, 0), bevel=0.008))
            # 履带齿（中央导齿）
            if i % 2 == 0:
                links.append(box(f"tmp_tooth_{v}_{i}", (0.05, pitch * 0.5, 0.05), mats["steel"], pr, col,
                                 loc=(x, y, z), rot=(a, 0, 0), bevel=0.006))
        variants.append(join(links, f"hull_track_{'L' if x < 0 else 'R'}_phase{v}"))
    # 履带内侧暗色填充（挡住穿帮缝隙）
    box(f"hull_track_fill_{'L' if x < 0 else 'R'}", (st["track_w"] * 0.8, y1 - y0, z_top - z_bot - 0.06), mats["dark"], pr, col,
        loc=(x, 0, (z_top + z_bot) / 2), bevel=0.01)
    return variants, (y0, y1, zc)


def build_wheels(M, mats, st, x, pr, col, y0, y1, zc):
    """负重轮 + 主动轮 + 诱导轮；每个轮子一个空物体父级，move 动画转动。"""
    spinners = []
    sgn = -1 if x < 0 else 1
    outer = x + sgn * st["track_w"] * 0.18
    n = st["wheels"]
    r = st["wheel_r"]
    span = (y1 - y0) - 2 * 0.17
    ys = [y0 + 0.17 + span * i / (n - 1) for i in range(n)]
    for i, y in enumerate(ys):
        e = empty(f"hull_wheel_{'L' if x < 0 else 'R'}{i}", pr, col, loc=(outer, y, st["wheel_z"]))
        cyl(f"hull_wheel_{'L' if x < 0 else 'R'}{i}_tire", r, 0.11, mats["tread"], e, col, rot=(0, math.pi / 2, 0), seg=22, bevel=0.015)
        cyl(f"hull_wheel_{'L' if x < 0 else 'R'}{i}_rim", r * 0.78, 0.125, mats["armor_dk"], e, col, rot=(0, math.pi / 2, 0), seg=22, bevel=0.01)
        cyl(f"hull_wheel_{'L' if x < 0 else 'R'}{i}_hub", r * 0.3, 0.15, mats["steel"], e, col, rot=(0, math.pi / 2, 0), seg=12, bevel=0.008)
        for k in range(5):  # 5 个减重孔/螺栓凸台，转动可读
            a = 2 * math.pi * k / 5
            cyl(f"hull_wheel_{'L' if x < 0 else 'R'}{i}_bolt{k}", r * 0.11, 0.14, mats["dark"], e, col,
                loc=(0, math.cos(a) * r * 0.52, math.sin(a) * r * 0.52), rot=(0, math.pi / 2, 0), seg=8, bevel=0.0)
        spinners.append((e, 2 * math.pi / 5))
    for nm, y in (("sprocket", y0 - 0.02), ("idler", y1 + 0.02)):
        e = empty(f"hull_{nm}_{'L' if x < 0 else 'R'}", pr, col, loc=(outer, y, zc))
        cyl(f"hull_{nm}_{'L' if x < 0 else 'R'}_disc", 0.13, 0.12, mats["armor_dk"], e, col, rot=(0, math.pi / 2, 0), seg=18, bevel=0.01)
        cyl(f"hull_{nm}_{'L' if x < 0 else 'R'}_hub", 0.05, 0.15, mats["steel"], e, col, rot=(0, math.pi / 2, 0), seg=10, bevel=0.006)
        if nm == "sprocket":
            for k in range(8):
                a = 2 * math.pi * k / 8
                box(f"hull_{nm}_{'L' if x < 0 else 'R'}_tooth{k}", (0.13, 0.04, 0.04), mats["steel"], e, col,
                    loc=(0, math.cos(a) * 0.14, math.sin(a) * 0.14), rot=(a, 0, 0), bevel=0.0)
        spinners.append((e, 2 * math.pi / 8 if nm == "sprocket" else 2 * math.pi / 5))
    return spinners


def build_hull(M, mats, st):
    pr = M.part_root["hull"]
    col = M.col["hull"]
    al = st["side"] == "allies"
    half = st["length"] / 2
    W = st["width"]
    tx = W / 2 - st["track_w"] / 2
    phases = []
    spin = []
    for x in (-tx, tx):
        v, (y0, y1, zc) = build_tracks(M, mats, st, x, pr, col)
        phases.append(v)
        spin += build_wheels(M, mats, st, x, pr, col, y0, y1, zc)
    inner = W - 2 * st["track_w"]
    top = st["hull_top"]
    # 下车体（两条履带之间）
    box("hull_lower", (inner + 0.02, st["length"] - 0.12, 0.30), mats["armor_dk"], pr, col, loc=(0, 0, 0.27), bevel=0.02)
    if al:
        # 盟军：干净的楔形上车体，首上装甲大倾角，侧面平直
        hull("hull_upper", [
            (sx * (W / 2 - st["track_w"] * 0.62), y, z) for sx in (-1, 1) for (y, z) in (
                (half - 0.02, 0.33), (half - 0.40, top + 0.02), (-half + 0.30, top + 0.03), (-half + 0.02, top - 0.07), (-half + 0.04, 0.33), (half - 0.10, 0.31))
        ], mats["armor"], pr, col, bevel=0.022)
        # 首上装甲分块（缝线 = 面板间隙）
        frustum("hull_glacis_plate", (W * 0.55, 0.30), (W * 0.52, 0.26), 0.0, 0.012, mats["armor_lt"], pr, col,
                loc=(0, half - 0.24, 0.415), rot=(math.radians(-17), 0, 0), bevel=0.006)
        # 挡泥板（阵营色前翼）
        for sx in (-1, 1):
            box(f"hull_fender_team_{'L' if sx < 0 else 'R'}", (st["track_w"] + 0.04, 0.20, 0.03), mats["team"], pr, col,
                loc=(sx * tx, half - 0.08, 0.385), rot=(math.radians(-14), 0, 0), bevel=0.008)
            box(f"hull_mudflap_{'L' if sx < 0 else 'R'}", (st["track_w"] + 0.04, 0.14, 0.025), mats["armor_dk"], pr, col,
                loc=(sx * tx, -half + 0.08, 0.385), bevel=0.006)
            box(f"hull_sponson_{'L' if sx < 0 else 'R'}", (0.07, st["length"] - 0.5, 0.06), mats["armor"], pr, col,
                loc=(sx * (W / 2 - st["track_w"] * 0.62 + 0.02), -0.02, 0.36), bevel=0.012)
            # 侧裙板（盟军标志性：分三段，略外倾）
            for k in range(3):
                seg_len = (st["length"] - 0.56) / 3
                yc = -half + 0.30 + seg_len * (k + 0.5)
                box(f"hull_skirt_{'L' if sx < 0 else 'R'}{k}", (0.03, seg_len - 0.025, 0.10), mats["armor"], pr, col,
                    loc=(sx * (W / 2 + 0.005), yc, 0.335), rot=(0, sx * math.radians(-8), 0), bevel=0.008)
            # 车头灯（暖黄功能灯）+ 灯罩
            box(f"hull_light_housing_{'L' if sx < 0 else 'R'}", (0.09, 0.06, 0.06), mats["dark"], pr, col,
                loc=(sx * (inner / 2 - 0.02), half - 0.07, 0.40), bevel=0.01)
            box(f"hull_light_{'L' if sx < 0 else 'R'}", (0.06, 0.02, 0.04), mats["light"], pr, col,
                loc=(sx * (inner / 2 - 0.02), half - 0.035, 0.40), bevel=0.0)
        # 发动机舱：散热格栅 + 排气
        box("hull_engine_deck", (inner * 0.95, 0.62, 0.025), mats["deck"], pr, col, loc=(0, -half + 0.52, top + 0.01), bevel=0.006)
        for k in range(6):
            box(f"hull_grille_{k}", (inner * 0.8, 0.035, 0.02), mats["dark"], pr, col, loc=(0, -half + 0.30 + k * 0.08, top + 0.03), bevel=0.0)
        for sx in (-1, 1):
            box(f"hull_exhaust_{'L' if sx < 0 else 'R'}", (0.16, 0.06, 0.08), mats["steel"], pr, col,
                loc=(sx * 0.22, -half + 0.0, 0.40), bevel=0.012)
            box(f"hull_stowage_{'L' if sx < 0 else 'R'}", (0.26, 0.4, 0.10), mats["armor_dk"], pr, col,
                loc=(sx * tx, -half + 0.42, 0.42), bevel=0.015)
        # 驾驶员舱口 + 潜望镜（玻璃）
        cyl("hull_driver_hatch", 0.085, 0.03, mats["armor_lt"], pr, col, loc=(-0.18, half - 0.52, top + 0.02), seg=16)
        box("hull_driver_periscope", (0.10, 0.03, 0.025), mats["glass"], pr, col, loc=(-0.18, half - 0.43, top + 0.035), bevel=0.0)
    else:
        # 苏军：更宽、更厚、首上装甲加挂附加装甲块，焊缝感（分块拼接）
        hull("hull_upper", [
            (sx * (W / 2 - st["track_w"] * 0.5), y, z) for sx in (-1, 1) for (y, z) in (
                (half, 0.30), (half - 0.50, top + 0.0), (-half + 0.35, top + 0.02), (-half + 0.0, top - 0.10), (-half + 0.02, 0.30), (half - 0.10, 0.28))
        ], mats["armor"], pr, col, bevel=0.03)
        for k, xo in enumerate((-0.33, 0.0, 0.33)):
            frustum(f"hull_applique_{k}", (0.30, 0.26), (0.26, 0.22), 0.0, 0.05, mats["team"] if k == 1 else mats["armor_lt"], pr, col,
                    loc=(xo, half - 0.27, 0.40), rot=(math.radians(-24), 0, 0), bevel=0.012)
        for sx in (-1, 1):
            box(f"hull_fender_team_{'L' if sx < 0 else 'R'}", (st["track_w"] + 0.06, 0.30, 0.035), mats["team"], pr, col,
                loc=(sx * tx, half - 0.10, 0.395), rot=(math.radians(-16), 0, 0), bevel=0.008)
            box(f"hull_fender_{'L' if sx < 0 else 'R'}", (st["track_w"] * 0.5 + 0.03, st["length"] - 0.45, 0.03), mats["armor_dk"], pr, col,
                loc=(sx * (W / 2 - st["track_w"] * 0.25 + 0.015), -0.10, 0.40), bevel=0.008)
            box(f"hull_light_housing_{'L' if sx < 0 else 'R'}", (0.08, 0.07, 0.07), mats["dark"], pr, col,
                loc=(sx * (inner / 2 + 0.02), half - 0.18, 0.47), bevel=0.012)
            box(f"hull_light_{'L' if sx < 0 else 'R'}", (0.05, 0.02, 0.045), make_mat("GF_soviet_headlight", PAL["light_warm"], metal=0.1, smooth=0.8, emit=0.9, emit_color=PAL["light_warm"], bevel=0.0, char_ok=False),
                pr, col, loc=(sx * (inner / 2 + 0.02), half - 0.14, 0.47), bevel=0.0)
            # 后部外挂油桶（苏军标志性剪影）
            cyl(f"hull_drum_{'L' if sx < 0 else 'R'}", 0.105, 0.36, mats["armor_dk"], pr, col,
                loc=(sx * 0.24, -half - 0.03, top + 0.06), rot=(0, math.pi / 2, 0), seg=18, bevel=0.012)
            for rr in (-0.1, 0.1):
                ring(f"hull_drum_band_{'L' if sx < 0 else 'R'}{'a' if rr < 0 else 'b'}", 0.112, 0.1, 0.02, mats["dark"], pr, col,
                     loc=(sx * 0.24 + rr, -half - 0.03, top + 0.06), rot=(0, math.pi / 2, 0), seg=18)
        box("hull_engine_deck", (inner * 1.05, 0.55, 0.03), mats["deck"], pr, col, loc=(0, -half + 0.55, top + 0.02), bevel=0.006)
        for k in range(4):
            box(f"hull_louver_{k}", (inner * 0.9, 0.05, 0.025), mats["dark"], pr, col, loc=(0, -half + 0.36 + k * 0.11, top + 0.045), bevel=0.0)
        box("hull_exhaust", (0.5, 0.07, 0.07), mats["steel"], pr, col, loc=(0, -half + 0.06, 0.36), bevel=0.012)
        cyl("hull_driver_hatch", 0.09, 0.035, mats["armor_lt"], pr, col, loc=(0.2, half - 0.62, top + 0.02), seg=16)
        box("hull_driver_periscope", (0.10, 0.03, 0.025), mats["glass"], pr, col, loc=(0.2, half - 0.52, top + 0.04), bevel=0.0)
        # 牵引钩/工具箱
        box("hull_toolbox", (0.12, 0.6, 0.07), mats["armor_dk"], pr, col, loc=(W / 2 - 0.14, -0.15, 0.45), bevel=0.012)
    ring("hull_turret_ring", st["ring_r"] + 0.03, st["ring_r"] - 0.03, 0.05, mats["dark"], pr, col, loc=(0, 0, top + 0.03), seg=28)
    # move：履带相位交替 + 轮子转动（2 帧循环）
    for t, f, n in M.frames("hull", "idle"):
        for ph in phases:
            key(ph[0], t, hide=False)
            key(ph[1], t, hide=True)
        for e, period in spin:
            key(e, t, rot=(0, 0, 0))
    for t, f, n in M.frames("hull", "move"):
        for ph in phases:
            key(ph[0], t, hide=(f == 1))
            key(ph[1], t, hide=(f == 0))
        for e, period in spin:
            key(e, t, rot=(-period * 0.5 * f, 0, 0))
    M.attach("hull", "exhaust_0", (0.0, -half - 0.02, 0.42))
    M.attach("hull", "fx_smoke_0", (0.0, -0.3, top + 0.15))
    M.attach("hull", "overhead", (0.0, 0.0, 1.5))
    M.attach("hull", "turret_mount", (0.0, 0.0, top + 0.05))


def build_turret(M, mats, st):
    pr = M.part_root["turret"]
    col = M.col["turret"]
    al = st["side"] == "allies"
    z0 = st["hull_top"] + 0.04
    if al:
        # 楔形焊接炮塔：前窄后宽，侧面内倾；尾舱外伸
        k_ = st.get("turret_k", 1.12)
        bot = [(-0.40 * k_, -0.55 * k_), (0.40 * k_, -0.55 * k_), (0.43 * k_, 0.05), (0.26 * k_, 0.46 * k_), (-0.26 * k_, 0.46 * k_), (-0.43 * k_, 0.05)]
        topp = [(-0.33 * k_, -0.50 * k_), (0.33 * k_, -0.50 * k_), (0.35 * k_, 0.02), (0.19 * k_, 0.34 * k_), (-0.19 * k_, 0.34 * k_), (-0.35 * k_, 0.02)]
        h = 0.29
        hull("turret_body", [(x, y, z0) for x, y in bot] + [(x, y, z0 + h) for x, y in topp], mats["armor_lt"], pr, col, bevel=0.028)
        for k in range(3):
            box(f"turret_panel_line_{k}", (0.012, 0.5, 0.004), mats["dark"], pr, col, loc=((k - 1) * 0.18, -0.12, z0 + h + 0.001), bevel=0.0)
        # 阵营色顶板（左右两块，中间留缝 = 面板线）
        for sx in (-1, 1):
            hull(f"turret_roof_team_{'L' if sx < 0 else 'R'}", [
                (sx * 0.05, -0.50, z0 + h), (sx * 0.30, -0.50, z0 + h), (sx * 0.30, -0.22, z0 + h), (sx * 0.05, -0.22, z0 + h),
                (sx * 0.05, -0.50, z0 + h + 0.02), (sx * 0.30, -0.50, z0 + h + 0.02), (sx * 0.30, -0.22, z0 + h + 0.02), (sx * 0.05, -0.22, z0 + h + 0.02)],
                mats["team"], pr, col, bevel=0.005)
        # 尾舱储物筐
        box("turret_bustle_rack", (0.66, 0.12, 0.12), mats["armor_dk"], pr, col, loc=(0, -0.66, z0 + 0.12), bevel=0.012)
        # 车长指挥塔 + 潜望镜
        cyl("turret_cupola", 0.10, 0.08, mats["armor_lt"], pr, col, loc=(0.16, -0.18, z0 + h + 0.05), seg=18)
        cyl("turret_cupola_hatch", 0.075, 0.025, mats["armor_dk"], pr, col, loc=(0.16, -0.18, z0 + h + 0.10), seg=16)
        for k in range(3):
            a = math.radians(60 + k * 30)
            box(f"turret_cupola_glass_{k}", (0.035, 0.02, 0.025), mats["glass"], pr, col,
                loc=(0.16 + math.cos(a) * 0.09, -0.18 + math.sin(a) * 0.09, z0 + h + 0.06), rot=(0, 0, a - math.pi / 2), bevel=0.0)
        box("turret_sight", (0.10, 0.10, 0.07), mats["armor_dk"], pr, col, loc=(-0.22, 0.12, z0 + h + 0.03), bevel=0.012)
        box("turret_sight_glass", (0.07, 0.02, 0.04), mats["glass"], pr, col, loc=(-0.22, 0.175, z0 + h + 0.035), bevel=0.0)
        # 烟幕弹发射器
        for sx in (-1, 1):
            for k in range(2):
                cyl(f"turret_smoke_{'L' if sx < 0 else 'R'}{k}", 0.025, 0.09, mats["dark"], pr, col,
                    loc=(sx * 0.34, 0.12 + k * 0.06, z0 + 0.18), rot=(math.radians(-60), 0, sx * math.radians(30)), seg=8, bevel=0.0)
        mantlet_y, mantlet = 0.50, (0.32, 0.10, 0.17)
    else:
        # 铸造圆炮塔：扁球体 + 前部厚装甲
        tk_ = st.get("turret_k", 1.0)
        sphere("turret_body", 0.5, mats["armor"], pr, col, loc=(0, -0.05, z0 + 0.02), scale=(0.98 * tk_, 1.08 * tk_, 0.44 * tk_), seg=12, rings_=6)   # A2：低分段铸造炮塔，块面感
        # 阵营色：炮塔顶部弧形顶盖（按规格：炮塔顶部 + 车体前斜甲）
        sphere("turret_roof_team", 0.5, mats["team"], pr, col, loc=(0, -0.05, z0 + 0.035), scale=(0.62 * tk_, 0.70 * tk_, 0.44 * tk_), seg=12, rings_=6)
        # 侧面附加装甲盒（焊接感）
        for sx in (-1, 1):
            hull(f"turret_side_armor_{'L' if sx < 0 else 'R'}", [
                (sx * 0.40, -0.30, z0 + 0.03), (sx * 0.40, 0.18, z0 + 0.03), (sx * 0.47, -0.25, z0 + 0.10), (sx * 0.47, 0.12, z0 + 0.10),
                (sx * 0.36, -0.28, z0 + 0.20), (sx * 0.36, 0.14, z0 + 0.20)], mats["armor_dk"], pr, col, bevel=0.012)
        cyl("turret_base", 0.46, 0.06, mats["armor_dk"], pr, col, loc=(0, -0.02, z0 + 0.0), seg=28)
        # 车长塔 + 机枪座
        cyl("turret_cupola", 0.11, 0.09, mats["armor_lt"], pr, col, loc=(-0.15, -0.20, z0 + 0.25), seg=18)
        cyl("turret_cupola_hatch", 0.085, 0.025, mats["armor_dk"], pr, col, loc=(-0.15, -0.20, z0 + 0.30), seg=16)
        box("turret_hmg", (0.03, 0.30, 0.03), mats["gun"] if "gun" in mats else mats["dark"], pr, col, loc=(-0.15, -0.02, z0 + 0.33), bevel=0.0)
        box("turret_hatch_r", (0.16, 0.16, 0.03), mats["armor_dk"], pr, col, loc=(0.16, -0.15, z0 + 0.25), bevel=0.01)
        box("turret_sight_glass", (0.06, 0.02, 0.035), mats["glass"], pr, col, loc=(0.16, 0.06, z0 + 0.24), bevel=0.0)
        # 尾部储物箱
        box("turret_stowage", (0.5, 0.14, 0.12), mats["armor_dk"], pr, col, loc=(0, -0.62, z0 + 0.10), bevel=0.015)
        mantlet_y, mantlet = 0.43, (0.30, 0.14, 0.18)
    box("turret_mantlet", mantlet, mats["armor_dk"], pr, col, loc=(0, mantlet_y, z0 + 0.13), bevel=0.025)
    # 炮管（父级空物体，fire 时后坐）
    gun = empty("turret_gun", pr, col, loc=(0, mantlet_y + mantlet[1] / 2, z0 + 0.13))
    r = st["barrel_r"]
    Lb = st["barrel_len"]
    cyl("turret_barrel", r, Lb, mats["steel"] if al else mats["armor_dk"], gun, col, loc=(0, Lb / 2, 0), rot=(math.pi / 2, 0, 0), seg=16, bevel=0.0)
    cyl("turret_barrel_root", r * 1.6, 0.16, mats["armor_dk"], gun, col, loc=(0, 0.08, 0), rot=(math.pi / 2, 0, 0), seg=16, bevel=0.01)
    cyl("turret_evacuator", r * 1.35, 0.16, mats["dark"], gun, col, loc=(0, Lb * 0.55, 0), rot=(math.pi / 2, 0, 0), seg=16, bevel=0.01)
    if al:
        cyl("turret_muzzle", r * 1.25, 0.06, mats["dark"], gun, col, loc=(0, Lb - 0.03, 0), rot=(math.pi / 2, 0, 0), seg=16, bevel=0.006)
    else:
        box("turret_muzzle_brake", (r * 3.2, 0.10, r * 2.2), mats["dark"], gun, col, loc=(0, Lb - 0.03, 0), bevel=0.01)
    flash_mat = make_mat("GF_muzzle_flash", "#FFD27A", metal=0.0, smooth=0.5, emit=1.0, emit_color="#FFC04D", bevel=0.0, char_ok=False)
    flash = cyl("turret_muzzle_flash", r * 2.4, 0.22, flash_mat, gun, col, loc=(0, Lb + 0.10, 0), rot=(math.pi / 2, 0, 0), seg=10, r2=r * 0.6, bevel=0.0)
    rest = gun.location.copy()
    for t, f, n in M.frames("turret", "idle"):
        key(gun, t, loc=rest)
        key(flash, t, hide=True)
    for t, f, n in M.frames("turret", "fire"):
        rec = (-0.13, -0.06, 0.0)[f]
        key(gun, t, loc=(rest.x, rest.y + rec, rest.z))
        key(flash, t, hide=(f != 0))
    M.attach("turret", "muzzle_0", (0.0, rest.y + Lb + 0.02, rest.z))


def build(M):
    st = STYLE[M.did]
    mats = standard_materials(st["side"])
    build_hull(M, mats, st)
    build_turret(M, mats, st)
    return {"notes": "参数化主战坦克（hull+turret），CC0 材质包 + GF_MasterSurface"}
