"""步兵参数化母版：ra2_gi（盟军大兵：头盔+背心、紧凑步枪、可部署沙袋掩体）/ ra2_conscript（苏军动员兵：厚大衣下摆、护耳帽、长步枪）。

分层刚体骨骼（空物体关节 + 胶囊/台体网格），不用蒙皮，动画全部按帧写旋转/位移关键帧（常量插值），确定性。
身高约 0.83 m（规格单体积 0.24 × 0.41 × 0.83，±10%）；头部略放大（1/6.3 身高）以保证 720p 下可读。
Phase A2（红警2式厚重手绘感）：整体按可读性规则放大 READABILITY_SCALE = 1.3 倍（部件根缩放，挂点同步），
四肢/躯干加粗 LIMB = 1.3、头盔/帽子 HEAD = 1.22、武器加粗 GUN = 1.5，轮廓更敦实、斜视角下一眼可读。
动画按规格单：idle 4@6、walk 6@12、fire 4@12、die 8@12；GI 另有 deploy 6@12、deployed_fire 4@12。
"""
import math

from gf_kit import PAL, box, capsule, cyl, empty, frustum, key, make_mat, sphere, standard_materials

READABILITY_SCALE = 1.3   # docs/art/art-bible.md §3：步兵按 1.3 倍建模（红警2式夸张比例，斜视角 720p 下约 40 px 高）
LIMB, HEAD, GUN = 1.3, 1.22, 1.5

STYLE = {
    "ra2_gi": dict(side="allies", coat=False),
    "ra2_conscript": dict(side="soviets", coat=True),
}


def mats_for(st):
    base = standard_materials(st["side"])
    al = st["side"] == "allies"
    m = dict(base)
    m["uniform"] = make_mat("GF_inf_uniform_" + st["side"], PAL["uniform_allied"] if al else PAL["coat_soviet"], kit="concrete",
                            metal=0.0, smooth=0.22, detail=0.35, tex_scale=3.0, bevel=0.0, ao=0.1)
    m["uniform_dk"] = make_mat("GF_inf_uniform_dk_" + st["side"], "#566052" if al else "#52492F", kit="concrete",
                               metal=0.0, smooth=0.2, detail=0.3, tex_scale=3.0, bevel=0.0)
    m["webbing"] = make_mat("GF_inf_webbing", PAL["webbing"], metal=0.0, smooth=0.25, bevel=0.0)
    m["skin"] = make_mat("GF_inf_skin", PAL["skin"], metal=0.0, smooth=0.35, bevel=0.0, ao=0.05)
    m["boot"] = make_mat("GF_inf_boot", PAL["boot"], metal=0.0, smooth=0.35, bevel=0.0)
    m["gun"] = make_mat("GF_inf_gun", PAL["gun"], kit="worn_steel", metal=0.75, smooth=0.5, detail=0.3, bevel=0.0)
    m["wood"] = make_mat("GF_inf_wood", PAL["wood"], metal=0.0, smooth=0.4, bevel=0.0)
    m["team_cloth"] = make_mat("GF_inf_team_cloth_" + st["side"], PAL["team_grey"], kit="concrete", metal=0.05, smooth=0.3,
                               team=1.0, detail=0.25, tex_scale=3.0, bevel=0.0)
    m["sandbag"] = make_mat("GF_inf_sandbag", PAL["sandbag"], kit="concrete", metal=0.0, smooth=0.15, detail=0.5, tex_scale=2.5, bevel=0.0)
    m["flash"] = make_mat("GF_muzzle_flash_inf", "#FFD27A", metal=0.0, smooth=0.5, emit=1.0, emit_color="#FFC04D", bevel=0.0, char_ok=False)
    return m


class Body:
    pass


def build_body(M, m, st):
    pr = M.part_root["body"]
    col = M.col["body"]
    al = not st["coat"]
    b = Body()
    # 关节层级：root(地面) -> pelvis -> spine -> chest -> neck/head, shoulders -> elbows ; pelvis -> hips -> knees
    b.root = empty("body_rig_root", pr, col)
    b.pelvis = empty("body_rig_pelvis", b.root, col, loc=(0, 0, 0.40))
    b.spine = empty("body_rig_spine", b.pelvis, col, loc=(0, 0, 0.02))
    # 骨盆 / 腿
    box("body_hips", (0.16 * LIMB, 0.10 * LIMB, 0.08), m["uniform_dk"], b.pelvis, col, loc=(0, 0, 0.0), bevel=0.02)
    b.hip, b.knee = {}, {}
    for s, sx in (("L", -1), ("R", 1)):
        h = empty(f"body_rig_hip_{s}", b.pelvis, col, loc=(sx * 0.048, 0, -0.02))
        capsule(f"body_thigh_{s}", 0.036 * LIMB, 0.15, m["uniform"], h, col, scale_xy=(1.0, 1.1))
        k = empty(f"body_rig_knee_{s}", h, col, loc=(0, 0, -0.18))
        capsule(f"body_shin_{s}", 0.031 * LIMB, 0.14, m["uniform"], k, col)
        box(f"body_boot_{s}", (0.055 * LIMB, 0.11, 0.06), m["boot"], k, col, loc=(0, 0.018, -0.185), bevel=0.015)
        b.hip[s], b.knee[s] = h, k
    # 躯干
    b.chest = empty("body_rig_chest", b.spine, col, loc=(0, 0, 0.0))
    if al:
        frustum("body_torso", (0.15 * LIMB, 0.10 * LIMB), (0.19 * LIMB, 0.11 * LIMB), 0.0, 0.22, m["uniform"], b.chest, col, bevel=0.03)
        # 阵营色战术背心（胸前 + 肩）
        frustum("body_vest", (0.165 * LIMB, 0.118 * LIMB), (0.20 * LIMB, 0.125 * LIMB), 0.04, 0.20, m["team_cloth"], b.chest, col, bevel=0.025)
        for k_ in range(3):
            box(f"body_pouch_{k_}", (0.035, 0.03, 0.04), m["webbing"], b.chest, col, loc=((k_ - 1) * 0.045, 0.07, 0.07), bevel=0.008)
        # 背负沙袋卷/背包（部署道具的来源）
        box("body_pack", (0.15 * LIMB, 0.08, 0.13), m["webbing"], b.chest, col, loc=(0, -0.10, 0.12), bevel=0.025)
        cyl("body_bedroll", 0.03, 0.16, m["sandbag"], b.chest, col, loc=(0, -0.10, 0.215), rot=(0, math.pi / 2, 0), seg=12)
    else:
        frustum("body_torso", (0.17 * LIMB, 0.12 * LIMB), (0.21 * LIMB, 0.13 * LIMB), 0.0, 0.22, m["uniform"], b.chest, col, bevel=0.035)
        # 大衣肩部（阵营色）+ 腰带
        frustum("body_shoulder_cape", (0.22 * LIMB, 0.135 * LIMB), (0.20 * LIMB, 0.12 * LIMB), 0.15, 0.215, m["team_cloth"], b.chest, col, bevel=0.025)
        box("body_belt", (0.18 * LIMB, 0.13 * LIMB, 0.03), m["webbing"], b.chest, col, loc=(0, 0, 0.02), bevel=0.008)
        box("body_satchel", (0.06, 0.04, 0.06), m["webbing"], b.chest, col, loc=(0.10, 0.02, -0.01), bevel=0.012)
        # 大衣下摆：挂在骨盆上，外扩成裙摆（区分轮廓的关键）
        frustum("body_coat_skirt_main", (0.25 * LIMB, 0.19 * LIMB), (0.18 * LIMB, 0.13 * LIMB), -0.20, 0.02, m["uniform"], b.pelvis, col, bevel=0.03)
    # 头
    b.neck = empty("body_rig_neck", b.chest, col, loc=(0, 0, 0.23))
    sphere("body_head", 0.052 * HEAD, m["skin"], b.neck, col, loc=(0, 0.005, 0.06), scale=(0.95, 1.0, 1.1), seg=14, rings_=8)
    if al:
        # 圆顶钢盔（阵营色）+ 帽檐
        sphere("body_helmet", 0.066 * HEAD, m["team_cloth"], b.neck, col, loc=(0, -0.003, 0.085), scale=(1.0, 1.08, 0.78), seg=16, rings_=8)
        cyl("body_helmet_brim", 0.07 * HEAD, 0.014, m["uniform_dk"], b.neck, col, loc=(0, -0.003, 0.068), seg=16, bevel=0.0)
    else:
        # 护耳毛帽：方顶 + 前翻檐 + 两侧护耳（阵营色帽身）
        box("body_hat", (0.12 * HEAD, 0.12 * HEAD, 0.075), m["team_cloth"], b.neck, col, loc=(0, 0, 0.10), bevel=0.025)
        box("body_hat_fold", (0.13 * HEAD, 0.035, 0.045), make_mat("GF_inf_fur", PAL["fur"], metal=0.0, smooth=0.1, bevel=0.0), b.neck, col,
            loc=(0, 0.06, 0.10), bevel=0.012)
        for sx in (-1, 1):
            box(f"body_hat_flap_{'L' if sx < 0 else 'R'}", (0.02, 0.07, 0.06), make_mat("GF_inf_fur", PAL["fur"]), b.neck, col,
                loc=(sx * 0.062 * HEAD, 0, 0.065), bevel=0.008)
    # 手臂（持枪姿态）
    b.sh, b.el = {}, {}
    for s, sx in (("L", -1), ("R", 1)):
        sh = empty(f"body_rig_shoulder_{s}", b.chest, col, loc=(sx * (0.11 if al else 0.12) * LIMB, 0, 0.19))
        capsule(f"body_upperarm_{s}", 0.03 * LIMB, 0.10, m["uniform"], sh, col)
        el = empty(f"body_rig_elbow_{s}", sh, col, loc=(0, 0, -0.125))
        capsule(f"body_forearm_{s}", 0.026 * LIMB, 0.09, m["uniform"], el, col)
        sphere(f"body_hand_{s}", 0.022 * LIMB, m["skin"], el, col, loc=(0, 0, -0.115), seg=10, rings_=6)
        b.sh[s], b.el[s] = sh, el
    # 步枪：挂在胸部的“持枪点”上（动画转动它来举枪/后坐）
    b.gun = empty("body_rig_gun", b.chest, col, loc=(0.03, 0.10, 0.10))
    if al:
        box("body_rifle_body", (0.03 * GUN, 0.22, 0.045 * GUN), m["gun"], b.gun, col, loc=(0, 0.04, 0), bevel=0.006)
        box("body_rifle_mag", (0.022 * GUN, 0.035, 0.06), m["gun"], b.gun, col, loc=(0, 0.06, -0.045), bevel=0.004)
        box("body_rifle_stock", (0.028 * GUN, 0.08, 0.04 * GUN), m["dark"], b.gun, col, loc=(0, -0.10, -0.01), bevel=0.006)
        cyl("body_rifle_barrel", 0.012 * GUN, 0.12, m["gun"], b.gun, col, loc=(0, 0.21, 0.008), rot=(math.pi / 2, 0, 0), seg=8, bevel=0.0)
        muzzle_y = 0.28
    else:
        box("body_rifle_stock", (0.03 * GUN, 0.26, 0.04 * GUN), m["wood"], b.gun, col, loc=(0, -0.02, -0.005), bevel=0.008)
        cyl("body_rifle_barrel", 0.012 * GUN, 0.24, m["gun"], b.gun, col, loc=(0, 0.20, 0.012), rot=(math.pi / 2, 0, 0), seg=8, bevel=0.0)
        box("body_rifle_bolt", (0.04, 0.02, 0.02), m["gun"], b.gun, col, loc=(0.02, 0.05, 0.02), bevel=0.0)
        muzzle_y = 0.32
    b.flash = cyl("body_muzzle_flash", 0.035, 0.08, m["flash"], b.gun, col, loc=(0, muzzle_y + 0.04, 0.008), rot=(math.pi / 2, 0, 0),
                  seg=8, r2=0.008, bevel=0.0)
    b.muzzle_y = muzzle_y
    return b


def pose(b, t, *, root=(0, 0, 0), pelvis_z=0.40, pelvis_rot=(0, 0, 0), spine=(0, 0, 0), head=(0, 0, 0),
         hipL=(0, 0, 0), hipR=(0, 0, 0), kneeL=0.0, kneeR=0.0, shL=None, shR=None, elL=None, elR=None,
         gun=None, gun_loc=None, flash=False):
    """一帧完整姿态（角度为弧度；手臂默认持枪：右手握把、左手托护木）。"""
    key(b.root, t, loc=root)
    key(b.pelvis, t, loc=(0, 0, pelvis_z), rot=pelvis_rot)
    key(b.spine, t, rot=spine)
    key(b.neck, t, rot=head)
    key(b.hip["L"], t, rot=hipL)
    key(b.hip["R"], t, rot=hipR)
    key(b.knee["L"], t, rot=(-kneeL, 0, 0))
    key(b.knee["R"], t, rot=(-kneeR, 0, 0))
    key(b.sh["L"], t, rot=shL if shL is not None else (1.05, 0, -0.35))
    key(b.sh["R"], t, rot=shR if shR is not None else (0.55, 0, 0.25))
    key(b.el["L"], t, rot=elL if elL is not None else (0.55, 0, 0))
    key(b.el["R"], t, rot=elR if elR is not None else (1.05, 0, 0))
    key(b.gun, t, rot=gun if gun is not None else (0.0, 0, 0.0), loc=gun_loc if gun_loc is not None else (0.03, 0.10, 0.10))
    key(b.flash, t, hide=not flash)


AIM = dict(shL=(1.45, 0, -0.45), shR=(1.1, 0, 0.35), elL=(0.25, 0, 0), elR=(1.2, 0, 0), gun_loc=(0.03, 0.12, 0.17))


def build_anims(M, b, st):
    # idle：持枪站立，呼吸起伏 + 头部左右看（4 帧循环）
    for t, f, n in M.frames("body", "idle"):
        ph = 2 * math.pi * f / n
        pose(b, t, pelvis_z=0.40 + 0.003 * math.sin(ph), spine=(0.04 + 0.015 * math.sin(ph), 0, 0), head=(0, 0, 0.25 * math.sin(ph)))
    # walk：6 帧循环小跑（腿交替、膝盖弯曲、上身前倾、骨盆起伏）
    for t, f, n in M.frames("body", "walk"):
        ph = 2 * math.pi * f / n
        s = math.sin(ph)
        pose(b, t, pelvis_z=0.40 + 0.012 * abs(math.cos(ph)) - 0.01, spine=(0.22, 0, 0.05 * s),
             hipL=(-0.55 * s, 0, 0), hipR=(0.55 * s, 0, 0),
             kneeL=0.9 * max(0.0, math.sin(ph + 1.3)) + 0.1, kneeR=0.9 * max(0.0, math.sin(ph + 1.3 + math.pi)) + 0.1,
             gun=(0.1, 0, 0.0))
    # fire：举枪瞄准 -> 后坐（第 1 帧炮口焰）-> 回位
    for t, f, n in M.frames("body", "fire"):
        kick = (0.0, 0.10, 0.04, 0.0)[f]
        pose(b, t, spine=(0.08 - kick * 0.6, 0, 0), head=(0.1, 0, 0), hipL=(0.25, 0, 0), hipR=(-0.2, 0, 0), kneeL=0.15, kneeR=0.1,
             gun=(-kick * 0.8, 0, 0), flash=(f == 1), **AIM)
    # die：中弹后仰 -> 膝盖发软 -> 向后倒地（8 帧，末帧保持）
    for t, f, n in M.frames("body", "die"):
        p = f / (n - 1)
        fall = min(1.0, max(0.0, (p - 0.25) / 0.75))
        e = fall * fall * (3 - 2 * fall)
        pose(b, t, pelvis_z=0.40 - 0.31 * e - 0.05 * min(1, p * 3), pelvis_rot=(1.35 * e, 0, 0.15 * e), root=(0, -0.08 * e, 0),
             spine=(-0.25 * min(1, p * 4) + 0.1 * e, 0, 0), head=(-0.3 * min(1, p * 3), 0, 0.2 * e),
             hipL=(0.6 * min(1, p * 2) * (1 - 0.5 * e), 0, -0.1), hipR=(0.3 * min(1, p * 2), 0, 0.1),
             kneeL=1.2 * min(1, p * 2) * (1 - 0.6 * e), kneeR=0.8 * min(1, p * 2) * (1 - 0.5 * e),
             shL=(0.3 + 0.9 * e, 0, -0.8 * e), shR=(0.3 + 0.6 * e, 0, 0.9 * e), elL=(0.4, 0, 0), elR=(0.5, 0, 0),
             gun=(0.4 * e, 0, 0.6 * e), gun_loc=(0.03 + 0.12 * e, 0.10, 0.10))


def build_deploy(M, b, m):
    """GI 部署：蹲下，前方半圆沙袋掩体逐层升起（6 帧），deployed_fire 在掩体后蹲射（4 帧）。"""
    pr = M.part_root["body"]
    col = M.col["body"]
    bags = []
    nb = 6
    for layer in range(2):
        for i in range(nb - layer):
            a = math.radians(-80 + 160 * (i + 0.5 * layer) / (nb - 1))
            r = 0.29
            bag = capsule(f"body_sandbag_{layer}_{i}", 0.048, 0.035, m["sandbag"], pr, col,
                          loc=(math.sin(a) * r, math.cos(a) * r, 0.035 + layer * 0.065), rot=(0, math.pi / 2, -a), scale_xy=(0.75, 1.0), down=False, seg=10)
            bags.append((bag, layer, i))
    crouch = dict(pelvis_z=0.25, spine=(0.25, 0, 0), hipL=(1.3, 0, -0.1), hipR=(0.5, 0, 0.1), kneeL=1.9, kneeR=1.4)
    total = len(bags)
    for t, f, n in M.frames("body", "deploy"):
        p = f / (n - 1)
        c = min(1.0, p * 2)
        pose(b, t, pelvis_z=0.40 - 0.15 * c, spine=(0.25 * c, 0, 0), hipL=(1.3 * c, 0, -0.1 * c), hipR=(0.5 * c, 0, 0.1 * c),
             kneeL=1.9 * c, kneeR=1.4 * c, shL=(1.05 + 0.4 * c, 0, -0.35), shR=(0.55 + 0.5 * c, 0, 0.25))
        shown = int(round(total * p))
        for k, (bag, layer, i) in enumerate(bags):
            key(bag, t, hide=k >= shown)
    for t, f, n in M.frames("body", "deployed_fire"):
        kick = (0.0, 0.08, 0.03, 0.0)[f]
        pose(b, t, gun=(-kick, 0, 0), flash=(f == 1), **{**crouch, "spine": (0.12 - kick * 0.5, 0, 0)}, **AIM)
        for bag, layer, i in bags:
            key(bag, t, hide=False)
    # 其他动画里沙袋隐藏
    for an in ("idle", "walk", "fire", "die"):
        for t, f, n in M.frames("body", an):
            for bag, layer, i in bags:
                key(bag, t, hide=True)


def build(M):
    st = STYLE[M.did]
    m = mats_for(st)
    M.part_root["body"].scale = (READABILITY_SCALE,) * 3
    b = build_body(M, m, st)
    build_anims(M, b, st)
    if "deploy" in M.anim["body"]:
        build_deploy(M, b, m)
    # 挂点（idle 第 0 帧姿态下的炮口/头顶）
    M.attach("body", "muzzle_0", (0.03, 0.10 + b.muzzle_y, 0.52), parent=M.part_root["body"])
    M.attach("body", "overhead", (0.0, 0.0, 1.0))
    return {"notes": "分层刚体步兵（空物体关节 + 胶囊/台体），CC0 材质包 + GF_MasterSurface"}
