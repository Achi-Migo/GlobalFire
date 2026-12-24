#!/usr/bin/env python3
"""GlobalFire 灰模母版规格：把 GF-P1-17 程序化代理的几何体（与游戏内占位尺度一致）展开成
“每部件 × 每动画 × 每帧”的图元列表 + 挂点，供 Blender 端 gf_make_greybox_master.py 生成 .blend。

纯 Python（numpy），确定性；不读取任何外部图像。
    python3 -B tools/art/art_greybox_spec.py --def ra2_grizzly --out /tmp/ra2_grizzly_greybox.json
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import gen_ra2_procedural_sprites as gen  # noqa: E402

MANIFEST = ROOT / "tools/art/hd2d_ra2_asset_manifest.json"


def load_manifest():
    return json.loads(MANIFEST.read_text(encoding="utf-8"))


def asset_by_id(def_id: str):
    for a in load_manifest()["assets"]:
        if a["defId"] == def_id:
            return a
    raise KeyError(f"未知 defId: {def_id}")


def _prim_dict(p, kind_scale=1.0):
    h = [float(x) for x in p["h"]]
    if p["team"] and p["kind"] == "box" and h[2] <= 0.06:
        # 程序化代理里的阵营色薄板与车身顶面共面（光线投射取先命中者）；Cycles 会 z-fighting，略加厚使其凸出
        h[2] += 0.008
    return {"kind": p["kind"], "c": [round(float(x), 5) for x in p["c"]], "h": [round(x, 5) for x in h],
            "color": [round(float(x), 5) for x in p["color"]], "metal": float(p["metal"]), "smooth": float(p["smooth"]),
            "team": 1.0 if p["team"] else 0.0, "emit": round(float(p["emit"]), 4)}


def _modify(prims, anim, t, part_kind):
    """动画占位修饰（只改变换/颜色，图元数量不变）。t ∈ [0,1] 为动画进度。"""
    out = []
    for p in prims:
        q = json.loads(json.dumps(p))
        c, h, col = q["c"], q["h"], q["color"]
        if anim == "die":                      # 步兵倒地：压扁 + 下沉 + 变暗
            k = 1.0 - 0.85 * t
            c[2] *= k; h[2] *= max(0.15, k)
            q["color"] = [x * (1.0 - 0.4 * t) for x in col]
        elif anim == "build_up":               # 建筑升起：自下而上
            k = max(0.06, t)
            c[2] *= k; h[2] *= k
        elif anim == "damaged":                # 受损：变暗、减弱自发光
            q["color"] = [x * 0.62 for x in col]; q["emit"] *= 0.4
        elif anim == "destroyed":              # 废墟：压扁到 25% 并烧黑
            c[2] *= 0.25; h[2] *= 0.25
            q["color"] = [x * 0.35 for x in col]; q["emit"] = 0.0
        elif anim == "offline":                # 断电：熄灭自发光
            q["emit"] = 0.0
        elif anim in ("fire", "deployed_fire"):  # 开火：后坐（-Y）后回位
            c[1] -= 0.08 * (1.0 - t) if part_kind != "building" else 0.0
            if q["emit"] > 0 or part_kind == "building":
                q["emit"] = min(1.0, q["emit"] + 0.6 * (1.0 - t))
        elif anim == "deploy":                 # 展开：竖向舒展 / 步兵下蹲
            k = (1.0 + 0.35 * t) if part_kind == "hull" else (1.0 - 0.3 * t)
            c[2] *= k; h[2] *= k
        out.append(q)
    return out


def anim_prims(asset, part, anim):
    did, side, kind = asset["defId"], asset["side"], asset["kind"]
    frames = []
    n = anim["frames"]
    for f in range(n):
        t = (f + 1) / n if anim["name"] in ("build_up", "die", "deploy") else (f / max(1, n - 1) if n > 1 else 0.0)
        # 循环类动画沿用程序化代理的帧函数；其余动画用第 0 帧几何 + 修饰
        cyc = anim["name"] in ("walk", "fly", "move", "idle", "harvest", "garrisoned", "damaged")
        prims = gen.build_prims(asset, part["part"], f if cyc else 0, n if cyc else 1)
        mine = [_prim_dict(p) for p in prims if p["part"] == part["part"]]
        if anim["name"] == "idle" and kind == "infantry":
            # 步兵待机：只保留轻微呼吸起伏（腿不摆）
            base = [_prim_dict(p) for p in gen.build_prims(asset, part["part"], 0, 1) if p["part"] == part["part"]]
            bob = 0.012 * math.sin(2 * math.pi * f / n)
            for p in base:
                if p["c"][2] > 0.3:
                    p["c"][2] += bob
            mine = base
        frames.append(_modify(mine, anim["name"], t, part["part"]))
    return frames


def attachments(asset):
    did, kind = asset["defId"], asset["kind"]
    att = []
    if kind == "infantry":
        fly = did == "ra2_rocketeer"
        z0 = 0.25 if fly else 0.0
        if "engineer" not in did:
            att.append(("body", "muzzle_0", (0.10, 0.34, 0.46 + z0)))
        if fly:
            att.append(("body", "exhaust_0", (0.0, -0.02, -0.08 + z0)))
        att.append(("body", "overhead", (0.0, 0.0, 1.0 + z0)))
        return att
    if kind == "vehicle":
        big = {"ra2_apocalypse": 1.25, "ra2_mcv": 1.3, "ra2_war_miner": 1.15, "ra2_chrono_miner": 1.1}.get(did, 1.0)
        L = 1.15 * big
        att += [("hull", "exhaust_0", (0.0, -L, 0.42)), ("hull", "fx_smoke_0", (0.0, 0.0, 0.62)),
                ("hull", "overhead", (0.0, 0.0, 1.5 * big))]
        if did in gen.TURRET_UNITS:
            reach = 0.70 * big
            att.append(("hull", "turret_mount", (0.0, 0.0, 0.48)))
            if did == "ra2_apocalypse":
                att += [("turret", "muzzle_0", (-0.13, reach, 0.66)), ("turret", "muzzle_1", (0.13, reach, 0.66))]
            elif did == "ra2_ifv":
                att.append(("turret", "muzzle_0", (0.0, 0.38, 0.82)))
            else:
                att.append(("turret", "muzzle_0", (0.0, reach, 0.66)))
        if did == "ra2_v3":
            att.append(("hull", "muzzle_0", (0.0, 0.55, 0.78)))
        if did == "ra2_war_miner":
            att.append(("hull", "muzzle_0", (0.0, 0.85, 0.70)))
        if did in ("ra2_war_miner", "ra2_chrono_miner"):
            att.append(("hull", "dock", (0.0, -L, 0.3)))
        if did == "ra2_mcv":
            att.append(("hull", "deploy_center", (0.0, 0.0, 0.0)))
        return att
    fw, fh = asset["footprint"]
    hx, hy = fw * 0.5 * 0.95, fh * 0.5 * 0.95
    body_h = 0.55 if "barracks" not in did else 0.4
    top = 0.16 + 2 * body_h + 0.08
    att += [("building", "fx_smoke_0", (-0.5 * hx, -0.5 * hy, top)), ("building", "fx_smoke_1", (0.5 * hx, 0.4 * hy, top)),
            ("building", "fx_fire_0", (0.0, -hy * 0.8, top * 0.6)), ("building", "overhead", (0.0, 0.0, top + 0.8))]
    if any(k in did for k in ("barracks", "war_factory", "refinery", "service_depot", "construction_yard")):
        att.append(("building", "exit", (0.0, -hy - 0.4, 0.0)))
    if did == "ra2_pillbox":
        att.append(("building", "muzzle_0", (0.0, -hx * 0.75, 0.45)))
    elif did == "ra2_tesla_coil":
        att.append(("building", "muzzle_0", (0.0, 0.0, top + 1.55)))
    elif did == "ra2_prism_tower":
        att.append(("building", "muzzle_0", (0.0, 0.0, top + 1.75)))
        att.append(("turret", "muzzle_0", (0.0, 0.37, 0.72)))
    elif did == "ra2_sentry_gun":
        att.append(("turret", "muzzle_0", (0.0, 0.37, 0.72)))
    elif did == "ra2_civilian_building":
        att += [("building", "garrison_window_0", (-0.45 * hx, -hy * 0.8, 0.6)),
                ("building", "garrison_window_1", (0.45 * hx, -hy * 0.8, 0.6))]
    return att


def build_spec(def_id: str):
    asset = asset_by_id(def_id)
    parts = []
    prims = {}
    for part in asset["parts"]:
        parts.append({"part": part["part"], "dirs": part["dirs"], "frameSize": part["frameSize"],
                      "orthoScale": part["orthoScale"],
                      "anims": [{"name": a["name"], "frames": a["frames"], "fps": a["fps"], "loop": a.get("loop", True)}
                                for a in part["anims"]]})
        prims[part["part"]] = {a["name"]: anim_prims(asset, part, a) for a in part["anims"]}
    side_lin = None
    return {
        "defId": def_id, "kind": asset["kind"], "side": asset["side"], "footprint": asset.get("footprint"),
        "parts": parts, "prims": prims,
        "attachments": [{"part": p, "name": n, "location": list(loc)} for p, n, loc in attachments(asset)],
        "colorSpace": "sRGB(0..1) — Blender 端转线性",
        "source": "tools/art/art_greybox_spec.py（几何沿用 gen_ra2_procedural_sprites.py 原创程序化代理）",
        "_unused": side_lin,
    }


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--def", dest="def_id", required=True)
    ap.add_argument("--out", type=Path, required=True)
    a = ap.parse_args(argv)
    a.out.parent.mkdir(parents=True, exist_ok=True)
    a.out.write_text(json.dumps(build_spec(a.def_id), ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[GF Greybox Spec] {a.def_id} -> {a.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
