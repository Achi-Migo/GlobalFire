#!/usr/bin/env python3
"""从资产清单（hd2d_ra2_asset_manifest.json）+ 灰模几何 + 人工注释生成 36 份逐定义规格单。

输出：
  art/spec_sheets.json          机器可读（validate_art.py 读取）
  docs/art/specs/README.md      总表
  docs/art/specs/<defId>.md     逐定义规格单（中文）
    python3 -B tools/art/gen_art_specs.py [--check]
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import art_greybox_spec as gs  # noqa: E402
from art_def_notes import DEF_NOTES  # noqa: E402

OUT_JSON = ROOT / "art/spec_sheets.json"
OUT_DIR = ROOT / "docs/art/specs"
BT = chr(96)

# 实测自代码（见 docs/art/art-bible.md §2）：classic_ra2 用 CameraProjection.Ra2Dimetric（pitch 30°、yaw 45°、
# 正交 112；RtsCamera.MinHeight=56 为最大放大）、buildings.json cellWorldSize=12
import math  # noqa: E402
PITCH = 30.0
YAW = 45.0
WU_PER_M = 12.0
ORTHO_DEFAULT, ORTHO_MIN = 112.0, 56.0
INFANTRY_READABILITY_SCALE = 1.3   # tools/art/blender/masters/gf_infantry.py READABILITY_SCALE（Phase A2）
BUDGET_MIB = {"infantry": 2.0, "vehicle": 4.0, "building256": 2.0, "building512": 4.0}
MAX_FILE_BYTES = 4 * 1024 * 1024
ANIM_DESC = {
    "idle": "待机（循环）", "walk": "行走（循环，移动时播放）", "fly": "飞行（循环）", "fire": "开火（单次）",
    "die": "死亡（单次，末帧保持）", "deploy": "展开/部署（单次）", "deployed_fire": "部署后开火（单次）",
    "move": "行进（履带/轮胎循环）", "harvest": "采矿（循环）", "build_up": "建造升起（单次，放置后播放）",
    "damaged": "受损循环（HP<50%）", "offline": "断电（静止，熄灭自发光）", "destroyed": "废墟（静止）",
    "garrisoned": "驻军（窗口枪火闪烁）",
}


def code(s):
    return f"{BT}{s}{BT}"


def px_per_m(h_px, ortho):
    return h_px / (2.0 * ortho) * WU_PER_M


def size_m(spec):
    lo = [1e9] * 3
    hi = [-1e9] * 3
    for part, anims in spec["prims"].items():
        first = next(iter(anims.values()))[0]
        for p in first:
            c, h = p["c"], p["h"]
            ext = (h[0], h[0], h[2]) if p["kind"] == "cyl" else tuple(h)
            for i in range(3):
                lo[i] = min(lo[i], c[i] - ext[i])
                hi[i] = max(hi[i], c[i] + ext[i])
    return [round(hi[0] - lo[0], 2), round(hi[1] - lo[1], 2), round(hi[2] - max(0.0, lo[2]), 2)]


def screen_box_m(sz):
    """斜视角下体积 (x, y, 高) 在屏幕上的包围盒（游戏米）：宽 = x·cos(yaw)+y·sin(yaw)，
    高 = (x·sin(yaw)+y·cos(yaw))·sin(pitch) + 高·cos(pitch)。"""
    cy, sy = math.cos(math.radians(YAW)), math.sin(math.radians(YAW))
    sp, cp = math.sin(math.radians(PITCH)), math.cos(math.radians(PITCH))
    return (sz[0] * cy + sz[1] * sy, (sz[0] * sy + sz[1] * cy) * sp + sz[2] * cp)


def budget_key(a):
    if a["kind"] != "building":
        return a["kind"]
    return "building512" if a["parts"][0]["frameSize"] >= 512 else "building256"


def is_required(kind, part, anim, req):
    if part == "turret":
        return anim == "idle"
    return anim in req


def build():
    man = gs.load_manifest()
    defs = {}
    for a in man["assets"]:
        did = a["defId"]
        n = DEF_NOTES[did]
        spec = gs.build_spec(did)
        sz = size_m(spec)
        if a["kind"] == "infantry":
            sz = [round(v * INFANTRY_READABILITY_SCALE, 2) for v in sz]
        sb = screen_box_m(sz)
        req = set(man["rules"]["requiredAnims"].get(a["kind"], []))
        parts = []
        for p in a["parts"]:
            dens = p["frameSize"] / p["orthoScale"]
            parts.append({
                "part": p["part"], "dirs": p["dirs"], "frameSize": p["frameSize"], "orthoScale": p["orthoScale"],
                "bakePxPerMeter": round(dens, 1),
                "anims": [{"name": x["name"], "frames": x["frames"], "fps": x["fps"], "loop": x.get("loop", True),
                           "required": is_required(a["kind"], p["part"], x["name"], req)} for x in p["anims"]],
            })
        cells = sum(p["dirs"] * x["frames"] for p in a["parts"] for x in p["anims"])
        atts = sorted({f"ATT_{x['part']}_{x['name']}" for x in spec["attachments"]})
        f1080, f720, fmax = px_per_m(1080, ORTHO_DEFAULT), px_per_m(720, ORTHO_DEFAULT), px_per_m(1080, ORTHO_MIN)
        defs[did] = {
            "defId": did, "nameZh": n["name"], "kind": a["kind"], "side": a["side"], "role": n["role"],
            "footprintCells": a.get("footprint"), "sizeMeters": sz,
            "onScreenPx": {"default1080p": [round(sb[0] * f1080), round(sb[1] * f1080)],
                           "default720p": [round(sb[0] * f720), round(sb[1] * f720)],
                           "maxZoom1080p": [round(sb[0] * fmax), round(sb[1] * fmax)]},
            "pivot": {"model": "原点 (0,0,0) = 地面接触点" + ("（占地中心）" if a["kind"] == "building" else "（车体/人体中心投影）"),
                      "sprite": [0.5, 0.5],
                      "turretPivot": "炮塔环中心必须位于 x=y=0" if any(p["part"] == "turret" for p in a["parts"]) else None},
            "parts": parts, "totalCells": cells,
            "attachments": atts,
            "teamColorAreas": n["team"], "readability": n["read"], "ra2FeelReference": n["feel"],
            "budget": {"maxBytesPerFile": MAX_FILE_BYTES, "maxMiBTotal": BUDGET_MIB[budget_key(a)]},
            "master": f"art/masters/{did}/{did}_master.blend",
            "outputDir": f"Assets/Art/Units/{did}/",
        }
    return {
        "$schema": "globalfire.art_spec_sheets.v1",
        "generatedBy": "tools/art/gen_art_specs.py",
        "source": "tools/art/hd2d_ra2_asset_manifest.json + tools/art/art_greybox_spec.py + tools/art/art_def_notes.py",
        "camera": {"projection": "orthographic", "preset": "ra2_dimetric", "pitchDeg": PITCH, "yawDeg": YAW, "wuPerMeter": WU_PER_M,
                   "infantryReadabilityScale": INFANTRY_READABILITY_SCALE,
                   "orthoSizeDefault": ORTHO_DEFAULT, "orthoSizeMinZoom": ORTHO_MIN,
                   "screenPxPerMeter": {"default1080p": round(px_per_m(1080, ORTHO_DEFAULT), 2),
                                        "default720p": round(px_per_m(720, ORTHO_DEFAULT), 2),
                                        "maxZoom1080p": round(px_per_m(1080, ORTHO_MIN), 2)}},
        "budgetsMiB": BUDGET_MIB,
        "defs": defs,
    }


def md_for(d):
    o = d["onScreenPx"]
    L = [f"# {d['nameZh']}（{d['defId']}）", "",
         "> 自动生成：tools/art/gen_art_specs.py（改规格请改资产清单 / art_def_notes.py 后重新生成）。总规范见 [美术圣经](../art-bible.md)，交付流程见 [制作简报](../production-brief.md)。", "",
         "| 项 | 规格 |", "| --- | --- |",
         f"| 类别 / 阵营 | {d['kind']} / {d['side']} |",
         f"| 定位 | {d['role']} |",
         f"| 占地（格） | {d['footprintCells'] if d['footprintCells'] else '—（单位，无占地）'} |",
         f"| 体积（游戏米 x × y × 高） | {' × '.join(str(x) for x in d['sizeMeters'])}（1 m = 1 格 = 12 Unity 单位；取自已接受的占位尺度，允许 ±10%" + ("；步兵已含 1.3 倍可读性放大" if d['kind'] == 'infantry' else "") + "） |",
         f"| 屏幕尺寸（像素，斜视角包围盒宽 × 高） | 默认缩放 1080p ≈ {o['default1080p'][0]}×{o['default1080p'][1]}；720p ≈ {o['default720p'][0]}×{o['default720p'][1]}；最大放大 1080p ≈ {o['maxZoom1080p'][0]}×{o['maxZoom1080p'][1]} |",
         f"| 枢轴 | {d['pivot']['model']}；精灵 pivot (0.5, 0.5)" + (f"；{d['pivot']['turretPivot']}" if d['pivot']['turretPivot'] else "") + " |",
         f"| 母版 | {code(d['master'])} |",
         f"| 输出 | {code(d['outputDir'])} |",
         f"| 体积预算 | 单文件 ≤ 4 MiB；本定义全部图集合计 ≤ {d['budget']['maxMiBTotal']} MiB |",
         "", "## 部件与动画", ""]
    for p in d["parts"]:
        L += [f"### {p['part']}：{p['dirs']} 方向，单帧 {p['frameSize']} px，正交尺度 {p['orthoScale']} m（烘焙密度 {p['bakePxPerMeter']} px/m）", "",
              "| 动画 | 帧数 | fps | 循环 | 必需 | 说明 |", "| --- | --- | --- | --- | --- | --- |"]
        for x in p["anims"]:
            L.append(f"| {code(x['name'])} | {x['frames']} | {x['fps']} | {'是' if x['loop'] else '否'} | {'✔' if x['required'] else ''} | {ANIM_DESC.get(x['name'], '')} |")
        L += ["", f"图集：{code(d['defId'] + '_' + p['part'] + '_<anim>_{Albedo|Normal|MSTE}.png')} + {code('_meta.json')}", ""]
    L += ["## 挂点（GF_Attach 空物体）", "",
          f"烘焙时按方向投影写入 {code('<defId>_rig.json')}（精灵平面坐标，Unity 世界单位）。灰模已放好初始位置，美术按造型调整，**不得删除或改名**。", ""]
    L += [f"- {code(x)}" for x in d["attachments"]] or ["- （无）"]
    L += ["", "## 阵营色区域（MSTE.B = 255）", "", d["teamColorAreas"], "",
          "## 可读性要点（默认缩放）", "", d["readability"], "",
          "## 红警2 手感参考（文字描述，原创设计）", "", d["ra2FeelReference"], "",
          "> 只借“感觉”：轮廓比例、阵营配色语言、动作节奏。严禁复制、描摹或以原版模型/精灵/截图作为 AI 生成输入。", ""]
    return "\n".join(L)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args(argv)
    data = build()
    files = {OUT_JSON: json.dumps(data, ensure_ascii=False, indent=2) + "\n"}
    idx = ["# 逐定义美术规格单（36 个经典定义）", "",
           f"> 自动生成：{code('python3 -B tools/art/gen_art_specs.py')}。机器可读版本：{code('art/spec_sheets.json')}（validate_art.py 使用）。", "",
           "| defId | 名称 | 类别 | 阵营 | 部件（方向×单帧px） | 动画段 | 单元格总数 | 预算 MiB |",
           "| --- | --- | --- | --- | --- | --- | --- | --- |"]
    for did, d in data["defs"].items():
        files[OUT_DIR / f"{did}.md"] = md_for(d)
        parts = "、".join(f"{p['part']} {p['dirs']}×{p['frameSize']}" for p in d["parts"])
        nanim = sum(len(p["anims"]) for p in d["parts"])
        idx.append(f"| [{did}]({did}.md) | {d['nameZh']} | {d['kind']} | {d['side']} | {parts} | {nanim} | {d['totalCells']} | {d['budget']['maxMiBTotal']} |")
    tot = sum(d["totalCells"] for d in data["defs"].values())
    nan = sum(len(p["anims"]) for d in data["defs"].values() for p in d["parts"])
    idx += ["", f"合计：{len(data['defs'])} 个定义、{nan} 段动画、{tot} 个方向×帧单元（每单元 3 张通道图：Albedo / Normal / MSTE）。", ""]
    files[OUT_DIR / "README.md"] = "\n".join(idx)
    stale = [p for p, t in files.items() if not p.is_file() or p.read_text(encoding="utf-8") != t]
    if a.check:
        print("[GF Specs] up-to-date" if not stale else f"[GF Specs] {len(stale)} 个文件需要重新生成")
        return 1 if stale else 0
    for p, t in files.items():
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(t, encoding="utf-8")
    print(f"[GF Specs] {len(data['defs'])} defs, {nan} anims, {tot} cells -> {OUT_JSON.relative_to(ROOT)}, {OUT_DIR.relative_to(ROOT)}/")
    return 0


if __name__ == "__main__":
    sys.exit(main())
