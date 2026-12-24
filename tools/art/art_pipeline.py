#!/usr/bin/env python3
"""GlobalFire 正式美术管线（母版 .blend -> 烘焙 -> 序列图集 -> Unity 接入）一键入口。

    # 0) 生成/重建母版模板与灰模母版
    python3 -B tools/art/art_pipeline.py template
    python3 -B tools/art/art_pipeline.py greybox --def ra2_grizzly        # 或 --all
    # 1) 烘焙单个定义（全部部件 × 全部动画 × 全部方向 × 通道），打包到 Assets/Art/Units/<defId>/，并接入游戏
    python3 -B tools/art/art_pipeline.py bake --def ra2_grizzly --wire
    # 2) 烘焙全部有母版的定义
    python3 -B tools/art/art_pipeline.py bake --all --wire
    # 3) 只烘焙到临时目录做检查（不碰 Assets/）
    python3 -B tools/art/art_pipeline.py bake --def ra2_gi --out /tmp/gf_gi --scale 0.5
    # 4) 校验交付物 / 生成规格单
    python3 -B tools/art/validate_art.py
    python3 -B tools/art/gen_art_specs.py

确定性：Cycles 固定种子、无降噪、无自适应采样；同一 Blender 版本与母版下，图集 PNG 与 meta.json 的 sha256 可复现。
母版位置约定：art/masters/<defId>/<defId>_master.blend（灰模由 greybox 子命令生成；美术交付的正式母版覆盖同一路径）。
"""
from __future__ import annotations

import argparse
import datetime as _dt
import hashlib
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
sys.path.insert(0, str(TOOLS))
import atlas_packer  # noqa: E402

MANIFEST = TOOLS / "hd2d_ra2_asset_manifest.json"
MASTERS = ROOT / "art/masters"
TEMPLATE = MASTERS / "_template/gf_master_template.blend"
BUILD = ROOT / "build/art"
UNITS = ROOT / "Assets/Art/Units"
DEFS = ROOT / "Assets/Resources/HD2D/Defs"
CATALOG = ROOT / "Assets/Resources/HD2D/UnitSpriteCatalog.asset"
LEDGER = ROOT / "harness/asset-ledger.json"
PROVENANCE = ROOT / "art/provenance.json"
WU_PER_M = 12.0
GUID_SALT = "globalfire-hd2d-formal:"
TOOL_ID = "tools/art/art_pipeline.py"


def blender_bin() -> str:
    b = os.environ.get("GF_BLENDER") or shutil.which("blender")
    if not b:
        raise SystemExit("未找到 Blender：安装 blender（apt install blender，已验证 4.3.2）或设置 GF_BLENDER=/path/to/blender")
    return b


def blender_version() -> str:
    out = subprocess.run([blender_bin(), "--version"], capture_output=True, text=True).stdout
    return out.splitlines()[0].replace("Blender ", "").strip() if out else "unknown"


def run_blender(args: list[str], log: Path) -> None:
    log.parent.mkdir(parents=True, exist_ok=True)
    with log.open("w", encoding="utf-8") as fh:
        rc = subprocess.run([blender_bin(), *args], stdout=fh, stderr=subprocess.STDOUT, cwd=ROOT).returncode
    text = log.read_text(encoding="utf-8", errors="replace")
    if rc != 0 or "Traceback" in text or "[GF Bake] ERROR" in text:
        tail = "\n".join(text.splitlines()[-25:])
        raise SystemExit(f"Blender 失败（exit={rc}），日志 {log}:\n{tail}")


def load_manifest() -> dict:
    return json.loads(MANIFEST.read_text(encoding="utf-8"))


def asset(def_id: str) -> dict:
    for a in load_manifest()["assets"]:
        if a["defId"] == def_id:
            return a
    raise SystemExit(f"未知 defId：{def_id}")


def all_ids() -> list[str]:
    return [a["defId"] for a in load_manifest()["assets"]]


BUILD_MASTERS = BUILD / "masters"   # 未入库的灰模母版（greybox --all --out build/art/masters），可随时重建


def master_path(def_id: str) -> Path:
    """优先 art/masters（入库：模板 + 已交付/示范母版），其次 build/art/masters（本地生成的灰模）。"""
    p = MASTERS / def_id / f"{def_id}_master.blend"
    b = BUILD_MASTERS / def_id / f"{def_id}_master.blend"
    return p if p.is_file() or not b.is_file() else b


def rel(p: Path) -> str:
    try:
        return str(p.resolve().relative_to(ROOT))
    except ValueError:
        return str(p)


def sha(p: Path, n: int = 16) -> str:
    return hashlib.sha256(p.read_bytes()).hexdigest()[:n]


def today() -> str:
    return _dt.date.today().isoformat()


# ------------------------------------------------------------------ provenance

def upsert_provenance(entry: dict) -> None:
    prov = json.loads(PROVENANCE.read_text(encoding="utf-8"))
    entries = [e for e in prov["entries"] if e.get("id") != entry["id"]]
    # 管线条目覆盖同路径的自动扫描条目
    for e in entries:
        if str(e.get("id", "")).startswith("unregistered:"):
            e["paths"] = [p for p in e["paths"] if not any(Path(p).match(q) or p == q for q in entry["paths"])]
    entries = [e for e in entries if not (str(e.get("id", "")).startswith("unregistered:") and not e["paths"])]
    entries.append(entry)
    entries.sort(key=lambda e: e["id"])
    prov["entries"] = entries
    PROVENANCE.write_text(json.dumps(prov, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def master_entry(did: str, path: Path, stage: str) -> dict:
    return {
        "id": f"master:{did}", "category": "blender-master", "stage": stage,
        "paths": [f"{rel(path.parent)}/*.blend"],
        "author": "GlobalFire 项目（脚本生成）", "tool": f"Blender {blender_version()} + {TOOL_ID}",
        "sourceFiles": ["tools/art/blender/gf_master_lib.py",
                        "tools/art/blender/gf_make_master_template.py" if stage == "template" else "tools/art/blender/gf_make_greybox_master.py",
                        *([] if stage == "template" else ["tools/art/art_greybox_spec.py", "tools/art/gen_ra2_procedural_sprites.py"])],
        "license": "project-owned", "aiTools": {"used": False, "tools": []}, "thirdPartyInputs": [],
        "date": today(), "shippable": False, "approvedBy": None, "approvedAt": None,
        "notes": "母版模板（相机/光照/通道/命名约定）" if stage == "template" else "灰模母版：尺度/占地/枢轴/炮塔拆分/挂点/占位动画，供美术在其上建模；交付正式母版时更新本条目（stage=wip/final、author、aiTools）。",
    }


# ------------------------------------------------------------------ template / greybox

def cmd_template(a) -> int:
    out = Path(a.out) if a.out else TEMPLATE
    run_blender(["--background", "--factory-startup", "--python", str(TOOLS / "blender/gf_make_master_template.py"),
                 "--", "--out", str(out)], BUILD / "logs/template.log")
    print(f"[GF Art] template -> {rel(out)} ({out.stat().st_size} bytes, Blender {blender_version()})")
    if not a.out:
        upsert_provenance(master_entry("_template", out, "template"))
    return 0


def cmd_greybox(a) -> int:
    import art_greybox_spec as gs
    ids = all_ids() if a.all else [a.def_id]
    for did in ids:
        spec_path = BUILD / "specs" / f"{did}_greybox.json"
        spec_path.parent.mkdir(parents=True, exist_ok=True)
        spec_path.write_text(json.dumps(gs.build_spec(did), ensure_ascii=False) + "\n", encoding="utf-8")
        out = (MASTERS / did / f"{did}_master.blend") if not a.out else Path(a.out) / did / f"{did}_master.blend"
        run_blender(["--background", "--factory-startup", "--python", str(TOOLS / "blender/gf_make_greybox_master.py"),
                     "--", "--spec", str(spec_path), "--out", str(out)], BUILD / "logs" / f"greybox_{did}.log")
        print(f"[GF Art] greybox {did} -> {rel(out)} ({out.stat().st_size} bytes)")
        if not a.out:  # 只登记入库的 art/masters；build/ 下的本地灰模不入库、不登记
            upsert_provenance(master_entry(did, out, "greybox"))
    return 0


# ------------------------------------------------------------------ master（正式母版：程序化/参数化建模，Phase A 风格样张）

FORMAL_SCRIPTS = ["tools/art/blender/masters/gf_build_master.py", "tools/art/blender/masters/gf_kit.py"]
FORMAL_BUILDERS = {"ra2_grizzly": "gf_tanks.py", "ra2_rhino": "gf_tanks.py", "ra2_gi": "gf_infantry.py",
                   "ra2_conscript": "gf_infantry.py", "ra2_allied_power_plant": "gf_buildings.py",
                   "ra2_tesla_reactor": "gf_buildings.py"}


# 2026-12-24 核对：消费者条款 §4“You Own Your User Content”（输入与输出归用户），同时授予服务方广泛使用许可；
# 使用输出或其品牌时有“取得许可并注明由该服务生成”的要求（见条款与 Brand Guidelines），正式发布前需复核。
XAI_TERMS = "https://x.ai/legal/terms-of-service"


def ai3d_config(did: str) -> dict | None:
    """Phase A3：art/ai3d/<defId>/ai3d.json 存在时，正式母版由 AI 图生3D 网格构建（gf_ai_mesh.py）。"""
    p = ROOT / "art/ai3d" / did / "ai3d.json"
    return json.loads(p.read_text(encoding="utf-8")) if p.is_file() else None


def ai3d_provenance(did: str, c: dict) -> dict:
    base = f"art/ai3d/{did}/"
    return {
        "author": "GlobalFire 项目（AI 概念图 + AI 图生3D + AI 代理编写的 Blender 清理/拆件/阵营色脚本，无人工手绘/外包）",
        "tool": f"Blender {blender_version()} + tools/art/blender/masters/gf_ai_mesh.py；3D：{c['tool']}",
        "sourceFiles": FORMAL_SCRIPTS + ["tools/art/blender/masters/gf_ai_mesh.py", base + "ai3d.json", base + c["glb"], base + c["concept"]],
        "aiTools": {"used": True, "tools": [
            {"name": "Grok Bot GenerateImage（AI 概念图，图生3D 的输入）", "plan": "SuperGrok / Grok Bot 订阅", "termsUrl": XAI_TERMS,
             "termsCheckedAt": "2026-12-24", "inputs": [base + "ai3d.json conceptPrompt（文字提示词，无参考图）"]},
            {"name": c["tool"], "plan": "免费：Hugging Face ZeroGPU 公共 Space 匿名调用（无账号/无付费）", "termsUrl": c["space"],
             "license": c["license"], "termsCheckedAt": "2026-12-24", "inputs": [base + c["concept"]],
             "params": c.get("params", {}), "generatedAt": c.get("date")},
            {"name": "Grok Bot 代理（编写导入/清理/拆件/动画脚本）", "plan": "SuperGrok / Grok Bot 订阅", "termsUrl": XAI_TERMS,
             "termsCheckedAt": "2026-12-24", "inputs": ["docs/art/art-bible.md", f"docs/art/specs/{did}.md"]}]},
        "thirdPartyInputs": [f"{c['space']}（Space 代码 + {c['license']}）"],
        "notes": "Phase A3 试验（wip）：AI 概念图 -> TRELLIS 图生3D（MIT）-> Blender 清理/拆件/阵营色遮罩 -> 斜视角烘焙（paint-style ai3d）。"
                 "原创设计，未使用红警2/Westwood/EA 素材，概念图只用文字提示生成。待用户签收母版风格后转 final。"
                 "AI 条款：x.ai 消费者条款 §4 输出归用户，但服务方获广泛许可、并有注明 AI 生成的要求，发布前复核。",
    }


def formal_provenance(did: str) -> dict:
    """正式母版的来源信息（写进母版场景属性 gf_provenance，烘焙 --wire 时带到 formal:<defId> 条目）。"""
    c = ai3d_config(did)
    if c:
        return ai3d_provenance(did, c)
    kit = json.loads((ROOT / "art/materials/cc0/kit.json").read_text(encoding="utf-8"))
    concept = f"art/concepts/{did}_concept.jpg"
    return {
        "author": "GlobalFire 项目（AI 代理编写的参数化 Blender 建模脚本，无人工手绘/外包）",
        "tool": f"Blender {blender_version()} + tools/art/blender/masters/{FORMAL_BUILDERS[did]}",
        "sourceFiles": FORMAL_SCRIPTS + [f"tools/art/blender/masters/{FORMAL_BUILDERS[did]}", "art/materials/cc0/kit.json"]
                       + ([concept] if (ROOT / concept).is_file() else []),
        "aiTools": {"used": True, "tools": [
            {"name": "Grok Bot 代理（编写建模/动画脚本）", "plan": "SuperGrok / Grok Bot 订阅", "termsUrl": XAI_TERMS, "termsCheckedAt": "2026-12-24",
             "inputs": ["docs/art/art-bible.md", f"docs/art/specs/{did}.md"]},
            {"name": "Grok Bot GenerateImage（AI 概念图，仅作造型参考，不进游戏）", "plan": "SuperGrok / Grok Bot 订阅", "termsUrl": XAI_TERMS,
             "termsCheckedAt": "2026-12-24", "inputs": [f"art/concepts/README.md（文字提示词，无参考图）"]}]},
        "thirdPartyInputs": [f"{m['assetPage']}（{m['license']}）" for m in kit["materials"]],
        "notes": "Phase A 风格样张（wip）：参数化建模 + CC0 材质（Poly Haven / ambientCG）+ 规格单动画；"
                 "原创设计，未使用红警2/Westwood/EA 素材，AI 概念图只用文字提示生成。待用户签收母版风格后转 final。"
                 "AI 条款：x.ai 消费者条款 §4 输出归用户，但服务方获广泛许可、并有注明 AI 生成的要求，发布前复核。",
    }


def cmd_master(a) -> int:
    import art_greybox_spec as gs
    ids = sorted(FORMAL_BUILDERS) if a.all else [a.def_id]
    for did in ids:
        if did not in FORMAL_BUILDERS and not ai3d_config(did):
            raise SystemExit(f"{did} 还没有正式母版脚本（Phase A：{sorted(FORMAL_BUILDERS)}）")
        spec_path = BUILD / "specs" / f"{did}_greybox.json"
        spec_path.parent.mkdir(parents=True, exist_ok=True)
        spec_path.write_text(json.dumps(gs.build_spec(did), ensure_ascii=False) + "\n", encoding="utf-8")
        out = (MASTERS / did / f"{did}_master.blend") if not a.out else Path(a.out) / did / f"{did}_master.blend"
        prov = formal_provenance(did)
        run_blender(["--background", "--factory-startup", "--python", str(TOOLS / "blender/masters/gf_build_master.py"),
                     "--", "--spec", str(spec_path), "--out", str(out), "--provenance", json.dumps(prov, ensure_ascii=False)]
                    + (["--builder", "gf_ai_mesh"] if ai3d_config(did) else []),
                    BUILD / "logs" / f"master_{did}.log")
        print(f"[GF Art] master {did} -> {rel(out)} ({out.stat().st_size} bytes)")
        if not a.out:
            e = master_entry(did, out, "wip")
            e.update({k: prov[k] for k in ("author", "tool", "sourceFiles", "aiTools", "thirdPartyInputs", "notes")})
            if ai3d_config(did):   # A3：母版引用的处理后贴图（albedo/team/emit）随母版登记
                e["paths"] = list(e.get("paths", [])) + [f"art/masters/{did}/textures/*.png"]
            upsert_provenance(e)
    return 0


# ------------------------------------------------------------------ bake

def compose_frames(raw: Path, frames: Path, anim: str, dirs: int, nframes: int, px_per_m: float | None = None,
                   paint_style: str = "a2") -> None:
    """Blender 原始通道 -> 交付约定单帧：albedo RGBA（直通 alpha）、normal RGB（背景 128,128,255）、
    MSTE RGBA（R=M G=S B=Team A=Emissive，背景 A=1），shadow L（阴影不透明度，仅评审/接触阴影参考，不进精灵）。"""
    frames.mkdir(parents=True, exist_ok=True)
    for d in range(dirs):
        for f in range(nframes):
            sfx = f"{anim}_d{d:02d}_f{f:02d}.png"
            alpha = np.asarray(Image.open(raw / f"alpha_{sfx}").convert("L"))
            alb = np.asarray(Image.open(raw / f"albedo_{sfx}").convert("RGBA")).copy()
            nrm = np.asarray(Image.open(raw / f"normal_{sfx}").convert("RGB")).copy()
            mst = np.asarray(Image.open(raw / f"mst_{sfx}").convert("RGB"))
            emit = np.asarray(Image.open(raw / f"emit_{sfx}").convert("L"))
            empty = alpha < 2
            alb[..., 3] = alpha
            alb[empty, :3] = 0
            nrm[empty] = (128, 128, 255)
            ms = np.zeros(alb.shape, np.uint8)
            ms[..., 0] = mst[..., 0]
            ms[..., 1] = mst[..., 1]
            ms[..., 2] = np.where(mst[..., 2] <= 2, 0, mst[..., 2])
            ms[..., 3] = np.maximum(emit, 1)
            ms[empty] = (0, 0, 0, 1)
            if px_per_m:
                # Phase A2：红警2式手绘预渲染后处理（tools/art/paint_post.py，确定性）
                import paint_post
                aop = raw / f"ao_{sfx}"
                ao = np.asarray(Image.open(aop).convert("L")) if aop.is_file() else None
                alb, nrm, ms = paint_post.paint(alb, nrm, ao, alpha, ms, px_per_m, st=paint_post.STYLES[paint_style])
            Image.fromarray(alb, "RGBA").save(frames / f"albedo_{sfx}")
            Image.fromarray(nrm, "RGB").save(frames / f"normal_{sfx}")
            Image.fromarray(ms, "RGBA").save(frames / f"mste_{sfx}")
            sh = raw / f"shadow_{sfx}"
            if sh.is_file():
                s = 255 - np.asarray(Image.open(sh).convert("L")).astype(np.int16)
                Image.fromarray(np.clip(s, 0, 255).astype(np.uint8), "L").save(frames / f"shadow_{sfx}")


def primary_anim(kind: str, part: dict) -> dict:
    names = [x["name"] for x in part["anims"]]
    if kind == "infantry":
        want = "fly" if "fly" in names else "walk"
    elif part["part"] == "hull":
        want = "move"
    else:
        want = "idle"
    return next(x for x in part["anims"] if x["name"] == want)


def bake_def(did: str, a) -> dict:
    spec = asset(did)
    master = Path(a.master) if a.master else master_path(did)
    if not master.is_file():
        raise SystemExit(f"缺少母版 {rel(master)}（先运行 greybox 或放入美术交付的母版）")
    raw = BUILD / "raw" / did
    frames_root = BUILD / "frames" / did
    for d in (raw, frames_root):
        if d.exists():
            shutil.rmtree(d)
    bake_spec = BUILD / "specs" / f"{did}_bake.json"
    bake_spec.parent.mkdir(parents=True, exist_ok=True)
    bake_spec.write_text(json.dumps({"defId": did, "parts": spec["parts"]}, ensure_ascii=False) + "\n", encoding="utf-8")
    args = ["--background", str(master), "--python", str(TOOLS / "blender/gf_bake_master.py"), "--",
            "--out", str(raw), "--spec", str(bake_spec), "--samples", str(a.samples), "--scale", str(a.scale)]
    if a.no_shadow:
        args.append("--no-shadow")
    run_blender(args, BUILD / "logs" / f"bake_{did}.log")
    info = json.loads((raw / "bake_info.json").read_text(encoding="utf-8"))
    out_dir = Path(a.out) / did if a.out else UNITS / did
    out_dir.mkdir(parents=True, exist_ok=True)
    for old in out_dir.glob(f"{did}_*"):
        if old.suffix in (".png", ".json"):
            old.unlink()
    parts_out = {}
    hull_part = spec["parts"][0]
    for part in spec["parts"]:
        pname = part["part"]
        size = info["parts"][pname]["frameSize"]
        fdir = frames_root / pname
        for an in part["anims"]:
            compose_frames(raw / pname, fdir, an["name"], part["dirs"], an["frames"],
                           px_per_m=None if a.no_paint else size / float(part["orthoScale"]),
                           paint_style=getattr(a, "paint_style", "a2"))
        all_albedo = [Image.open(p).convert("RGBA") for p in sorted(fdir.glob("albedo_*.png"))]
        # 同部件全部动画共用一个非对称紧致裁切（与 GF-P1-17 程序化代理同一算法），枢轴偏移由 pivotShift 补偿：
        # 切换动画时锚点不跳，且炮塔等偏心部件不会因对称裁切浪费大量透明像素
        bbox = _gen().tight_bbox(all_albedo)
        k = float(part["orthoScale"]) / float(size) * WU_PER_M
        c = size * 0.5
        world = [round((bbox[2] - bbox[0]) * k, 3), round((bbox[3] - bbox[1]) * k, 3)]
        pivot_shift = [round(((bbox[0] + bbox[2]) * 0.5 - c) * k, 3), round((c - (bbox[1] + bbox[3]) * 0.5) * k, 3)]
        anims = {}
        for an in part["anims"]:
            meta = atlas_packer.pack_sequence_atlas(fdir, out_dir, did, pname, an["name"], part["dirs"], an["frames"],
                                                    cell_size=size, bbox=bbox)
            meta.update({"fps": an["fps"], "loop": an.get("loop", True), "worldSize": world, "pivotShift": pivot_shift,
                         "frameSize": size, "orthoScale": part["orthoScale"], "bboxPx": list(bbox),
                         "source": {"master": rel(master), "stage": info.get("stage"), "blender": info.get("blender"),
                                    "samples": info.get("samples"), "pipeline": TOOL_ID}})
            (out_dir / f"{did}_{pname}_{an['name']}_meta.json").write_text(
                json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
            anims[an["name"]] = meta
        parts_out[pname] = {"anims": anims, "worldSize": world, "pivotShift": pivot_shift,
                            "primary": primary_anim(spec["kind"], part)["name"],
                            "attachments": info["parts"][pname].get("attachments", {})}
    hull_ws = parts_out[hull_part["part"]]["worldSize"]
    rig = {
        "$schema": "globalfire.hd2d_formal_rig.v1",
        "defId": did, "kind": spec["kind"], "stage": info.get("stage"),
        "master": rel(master), "masterSha256": sha(master),
        "blender": info.get("blender"), "samples": info.get("samples"), "scale": a.scale,
        "worldSize": hull_ws,
        "attachmentsNote": "挂点为精灵平面坐标（Unity 世界单位，原点=地面枢轴=帧中心，x 右 y 上），每方向一项",
        "parts": {p: {"primary": v["primary"], "worldSize": v["worldSize"], "pivotShift": v["pivotShift"],
                      "anims": {n: {"frames": m["frames"], "fps": m["fps"], "cols": m["cols"], "rows": m["rows"],
                                    "files": m["files"]} for n, m in v["anims"].items()},
                      "attachments": v["attachments"]} for p, v in parts_out.items()},
    }
    (out_dir / f"{did}_rig.json").write_text(json.dumps(rig, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    n_frames = sum(len(m["files"]) for v in parts_out.values() for m in v["anims"].values())
    print(f"[GF Art] bake {did}: parts={list(parts_out)} atlases={n_frames} world={hull_ws} -> {rel(out_dir)}")
    return {"defId": did, "outDir": out_dir, "rig": rig, "parts": parts_out, "master": master, "info": info}


# ------------------------------------------------------------------ wire (Unity)

def _gen():
    import gen_ra2_procedural_sprites as gen
    return gen


def _conv():
    import d4_to_hd2d_converter as conv
    conv.guid_for = lambda key: hashlib.md5((GUID_SALT + key).encode("utf-8")).hexdigest()
    return conv


def _layer_yaml(name, part, guids, offset, scale=(1, 1)):
    if part is None:
        return (f"  {name}:\n    Albedo: {{fileID: 0}}\n    Normal: {{fileID: 0}}\n    Mste: {{fileID: 0}}\n"
                f"    Cols: 1\n    Rows: 1\n    Directions: 1\n    LocalOffset: {{x: 0, y: 0, z: 0}}\n"
                f"    Frames: 1\n    Fps: 0\n    SizeScale: {{x: 0, y: 0}}\n    PivotShift: {{x: 0, y: 0}}\n")
    ga, gn, gm = guids
    return (f"  {name}:\n"
            f"    Albedo: {{fileID: 2800000, guid: {ga}, type: 3}}\n"
            f"    Normal: {{fileID: 2800000, guid: {gn}, type: 3}}\n"
            f"    Mste: {{fileID: 2800000, guid: {gm}, type: 3}}\n"
            f"    Cols: {part['cols']}\n    Rows: {part['rows']}\n    Directions: {part['directions']}\n"
            f"    LocalOffset: {{x: {offset[0]}, y: {offset[1]}, z: {offset[2]}}}\n"
            f"    Frames: {part['frames']}\n    Fps: {part['fps'] if part['frames'] > 1 else 0}\n"
            f"    SizeScale: {{x: {scale[0]}, y: {scale[1]}}}\n"
            f"    PivotShift: {{x: {part['pivotShift'][0]}, y: {part['pivotShift'][1]}}}\n")


def wire_def(res: dict) -> None:
    conv = _conv()
    did, out_dir, parts = res["defId"], res["outDir"], res["parts"]
    if UNITS not in out_dir.resolve().parents:
        raise SystemExit("--wire 只能用于 Assets/Art/Units/<defId>/ 输出")
    conv.write_folder_meta(out_dir)
    guids = {}
    files = []
    for pname, pv in parts.items():
        for an, m in pv["anims"].items():
            fa, fn, fm = (out_dir / m["files"][k] for k in ("albedo", "normal", "mste"))
            g = (conv.write_texture_meta(fa), conv.write_texture_meta(fn, is_normal=True),
                 conv.write_texture_meta(fm, is_mste=True))
            conv.write_text_meta(out_dir / f"{did}_{pname}_{an}_meta.json")
            files += [fa, fn, fm, out_dir / f"{did}_{pname}_{an}_meta.json"]
            if an == pv["primary"]:
                guids[pname] = g
    conv.write_text_meta(out_dir / f"{did}_rig.json")
    files.append(out_dir / f"{did}_rig.json")
    hull_key = next(iter(parts))
    turret = parts.get("turret")
    hp = parts[hull_key]["anims"][parts[hull_key]["primary"]]
    tp = turret["anims"][turret["primary"]] if turret else None
    ws = parts[hull_key]["worldSize"]
    body = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 0}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {conv.UNIT_SPRITE_DEF_SCRIPT_GUID}, type: 3}}
  m_Name: {did}
  m_EditorClassIdentifier: 
  DefId: {did}
  WorldSize: {{x: {ws[0]}, y: {ws[1]}}}
  GroundOffset: 0.25
  HasTurret: {1 if turret else 0}
"""
    body += _layer_yaml("Hull", hp, guids[hull_key], (0, 0, 0))
    tscale = (1, 1)
    if turret:
        tw = turret["worldSize"]
        tscale = (round(tw[0] / ws[0], 4), round(tw[1] / ws[1], 4))
    body += _layer_yaml("Turret", tp, guids.get("turret"), (0, 0, -0.05), tscale)
    asset_path = DEFS / f"{did}.asset"
    asset_path.write_text(body, encoding="utf-8")
    meta = Path(str(asset_path) + ".meta")
    if not meta.is_file():  # 新定义才生成 .meta；已存在则保持 GUID（UnitSpriteCatalog 引用不变）
        g = conv.write_native_asset_meta(asset_path)
        cat = CATALOG.read_text(encoding="utf-8")
        if g not in cat:
            idx = cat.index("  Player0TeamColor:")
            cat = cat[:idx] + f"  - {{fileID: 11400000, guid: {g}, type: 2}}\n" + cat[idx:]
            CATALOG.write_text(cat, encoding="utf-8")
    stage = res["rig"]["stage"]
    master = res["master"]
    # 资产台账（harness/asset-ledger.json）：沿用既有约定，逐文件登记
    ledger = json.loads(LEDGER.read_text(encoding="utf-8"))
    paths = {rel(p) for p in files if p.suffix == ".png"}
    ledger = [e for e in ledger if e.get("path") not in paths]
    for p in sorted(paths):
        ledger.append({
            "path": p,
            "source": f"Blender {res['info'].get('blender')} 烘焙自 {rel(master)}（{stage}）via {TOOL_ID}",
            "license": "project-owned-greybox" if stage == "greybox" else "project-owned",
            "shippable": False,
            "status": "placeholder" if stage == "greybox" else "original",
            "notes": f"正式美术管线产物（{stage}）；来源与授权见 art/provenance.json formal:{did}；美术签收前不可发布。",
        })
    LEDGER.write_text(json.dumps(ledger, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    # 来源登记（art/provenance.json）
    prov = json.loads(PROVENANCE.read_text(encoding="utf-8"))
    mprov = res["info"].get("provenance") or {}
    entries = [e for e in prov["entries"] if e.get("id") != f"formal:{did}"]
    entries.append({
        "id": f"formal:{did}",
        "category": "unit-sprite-atlas",
        "stage": stage,
        "paths": [f"{rel(out_dir)}/{did}_*"],
        "author": "GlobalFire 项目（灰模由 tools/art/art_greybox_spec.py 程序化生成）" if stage == "greybox" else mprov.get("author", "待填写（美术交付者）"),
        "tool": f"Blender {res['info'].get('blender')} + {TOOL_ID}",
        "sourceFiles": [rel(master), "tools/art/art_greybox_spec.py", "tools/art/gen_ra2_procedural_sprites.py"]
        if stage == "greybox" else [rel(master)] + mprov.get("sourceFiles", []),
        "license": "project-owned",
        "aiTools": mprov.get("aiTools") or {"used": False, "tools": []},
        "thirdPartyInputs": mprov.get("thirdPartyInputs", []),
        "date": today(),
        "shippable": False,
        "approvedBy": None,
        "approvedAt": None,
        "notes": "灰模烘焙用于验证正式美术管线，非最终美术。" if stage == "greybox" else mprov.get("notes", ""),
    })
    entries.sort(key=lambda e: e["id"])
    prov["entries"] = entries
    PROVENANCE.write_text(json.dumps(prov, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    # 资产清单：记录正式管线状态（status 保持 spec_only，直到完整动作集经美术签收）
    man = json.loads(MANIFEST.read_text(encoding="utf-8"))
    for a in man["assets"]:
        if a["defId"] == did:
            a["formalArt"] = {"stage": stage, "master": rel(master), "atlasDir": rel(out_dir),
                              "rig": f"{rel(out_dir)}/{did}_rig.json",
                              "wired": {p: v["primary"] for p, v in parts.items()},
                              "bakedAnims": {p: list(v["anims"]) for p, v in parts.items()},
                              "pipeline": TOOL_ID}
    MANIFEST.write_text(json.dumps(man, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[GF Art] wire {did}: Def={rel(asset_path)} ledger+{len(paths)} provenance=formal:{did}")


def cmd_bake(a) -> int:
    if a.all:
        ids = [d for d in all_ids() if master_path(d).is_file()]
    else:
        ids = [a.def_id]
    for did in ids:
        res = bake_def(did, a)
        if a.wire:
            wire_def(res)
    return 0


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    t = sub.add_parser("template", help="生成母版模板 .blend")
    t.add_argument("--out", default="")
    fm = sub.add_parser("master", help="生成正式母版 .blend（Phase A 风格样张：参数化建模 + CC0 材质）")
    fmx = fm.add_mutually_exclusive_group(required=True)
    fmx.add_argument("--def", dest="def_id")
    fmx.add_argument("--all", action="store_true", help="全部已有正式母版脚本的定义")
    fm.add_argument("--out", default="", help="输出根目录（默认 art/masters）")
    g = sub.add_parser("greybox", help="生成灰模母版 .blend")
    gx = g.add_mutually_exclusive_group(required=True)
    gx.add_argument("--def", dest="def_id")
    gx.add_argument("--all", action="store_true")
    g.add_argument("--out", default="", help="输出根目录（默认 art/masters）")
    b = sub.add_parser("bake", help="母版 -> 单帧 -> 序列图集（-> Unity）")
    bx = b.add_mutually_exclusive_group(required=True)
    bx.add_argument("--def", dest="def_id")
    bx.add_argument("--all", action="store_true", help="烘焙 art/masters 下所有存在母版的定义")
    b.add_argument("--master", default="", help="指定母版路径（默认 art/masters/<defId>/<defId>_master.blend）")
    b.add_argument("--out", default="", help="图集输出根目录（默认 Assets/Art/Units）")
    b.add_argument("--samples", type=int, default=16)
    b.add_argument("--scale", type=float, default=1.0, help="单帧尺寸缩放（冒烟用；正式交付必须 1.0）")
    b.add_argument("--no-shadow", action="store_true")
    b.add_argument("--no-paint", action="store_true", help="跳过 Phase A2 手绘后处理（tools/art/paint_post.py），只做通道整理")
    b.add_argument("--paint-style", dest="paint_style", default="a2", choices=["a2", "ai3d"],
                   help="手绘后处理预设：a2（程序化母版，默认）/ ai3d（Phase A3 AI 图生3D 母版，轻量）")
    b.add_argument("--wire", action="store_true", help="写 .meta / Def 资产 / 台账 / 来源登记 / 清单")
    a = ap.parse_args(argv)
    return {"template": cmd_template, "greybox": cmd_greybox, "master": cmd_master, "bake": cmd_bake}[a.cmd](a)


if __name__ == "__main__":
    sys.exit(main())
