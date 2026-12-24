#!/usr/bin/env python3
"""GF-P1-17：把 gen_ra2_procedural_sprites.py 产出的原创程序化 HD-2D 图集接入 Unity。

幂等：为 Assets/Art/Units/HD2D_RA2 下的目录/贴图/JSON 生成 .meta（确定性 guid），
写 Assets/Resources/HD2D/Defs/<defId>.asset（含 Frames/Fps），追加到 UnitSpriteCatalog.asset，
登记 harness/asset-ledger.json，并在资产清单中记录代理图集（status 保持 spec_only，完整动作集待产出）。

用法: python3 -B tools/art/wire_ra2_hd2d_assets.py --report /tmp/gf_ra2_report.json
"""
import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import d4_to_hd2d_converter as conv  # noqa: E402  复用 meta 模板

ART = ROOT / "Assets/Art/Units/HD2D_RA2"
DEFS = ROOT / "Assets/Resources/HD2D/Defs"
CATALOG = ROOT / "Assets/Resources/HD2D/UnitSpriteCatalog.asset"
LEDGER = ROOT / "harness/asset-ledger.json"
MANIFEST = ROOT / "tools/art/hd2d_ra2_asset_manifest.json"
GEN = "tools/art/gen_ra2_procedural_sprites.py"


def guid_for(key: str) -> str:
    return hashlib.md5(("globalfire-hd2d-ra2:" + key).encode("utf-8")).hexdigest()


# 与 d4 转换器共用 meta 模板，但使用独立 guid 盐，避免与 D4Pack 冲突
conv.guid_for = guid_for


def layer_yaml(name, part, guids, offset, scale=(1, 1)):
    if part is None:
        return (f"  {name}:\n    Albedo: {{fileID: 0}}\n    Normal: {{fileID: 0}}\n    Mste: {{fileID: 0}}\n"
                f"    Cols: 1\n    Rows: 1\n    Directions: 1\n    LocalOffset: {{x: 0, y: 0, z: 0}}\n"
                f"    Frames: 1\n    Fps: 0\n    SizeScale: {{x: 0, y: 0}}\n    PivotShift: {{x: 0, y: 0}}\n")
    a, n, m = guids
    return (f"  {name}:\n"
            f"    Albedo: {{fileID: 2800000, guid: {a}, type: 3}}\n"
            f"    Normal: {{fileID: 2800000, guid: {n}, type: 3}}\n"
            f"    Mste: {{fileID: 2800000, guid: {m}, type: 3}}\n"
            f"    Cols: {part['cols']}\n    Rows: {part['rows']}\n    Directions: {part['directions']}\n"
            f"    LocalOffset: {{x: {offset[0]}, y: {offset[1]}, z: {offset[2]}}}\n"
            f"    Frames: {part['frames']}\n    Fps: {part['fps'] if part['frames'] > 1 else 0}\n"
            f"    SizeScale: {{x: {scale[0]}, y: {scale[1]}}}\n"
            f"    PivotShift: {{x: {part['pivotShift'][0]}, y: {part['pivotShift'][1]}}}\n")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--report", required=True)
    args = ap.parse_args()
    report = json.loads(Path(args.report).read_text(encoding="utf-8"))

    conv.write_folder_meta(ART)
    ledger = json.loads(LEDGER.read_text(encoding="utf-8"))
    known = {e["path"] for e in ledger}
    manifest_raw = MANIFEST.read_text(encoding="utf-8")
    manifest = json.loads(manifest_raw)
    by_id = {a["defId"]: a for a in manifest["assets"]}
    cat = CATALOG.read_text(encoding="utf-8")
    new_entries = []

    for item in report:
        did = item["defId"]
        folder = ART / did
        conv.write_folder_meta(folder)
        part_guids = {}
        for pname, part in item["parts"].items():
            files = part["files"]
            ga = conv.write_texture_meta(folder / files["albedo"])
            gn = conv.write_texture_meta(folder / files["normal"], is_normal=True)
            gm = conv.write_texture_meta(folder / files["mste"], is_mste=True)
            meta_json = folder / files["albedo"].replace("_Albedo.png", "_meta.json")
            if meta_json.is_file():
                conv.write_text_meta(meta_json)
            part_guids[pname] = (ga, gn, gm)
            for key in ("albedo", "normal", "mste"):
                rel = str((folder / files[key]).relative_to(ROOT))
                if rel in known:
                    continue
                ledger.append({
                    "path": rel,
                    "source": f"Procedural original render via {GEN} (numpy ray caster, no third-party input)",
                    "license": "project-owned-procedural",
                    "shippable": False,
                    "status": "original",
                    "notes": f"GF-P1-17 原创程序化代理图集（{pname}:{part['anim']}，{part['directions']} 方向 x {part['frames']} 帧）；美术主观验收前不可发布，见 BLOCKERS.md。",
                })
                known.add(rel)

        hull_key = "body" if "body" in item["parts"] else ("hull" if "hull" in item["parts"] else "building")
        hull = item["parts"][hull_key]
        turret = item["parts"].get("turret")
        ws = item["worldSize"]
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
        body += layer_yaml("Hull", hull, part_guids[hull_key], (0, 0, 0))
        tscale = (1, 1)
        if turret:
            tscale = (round(turret["worldSize"][0] / ws[0], 4), round(turret["worldSize"][1] / ws[1], 4))
        body += layer_yaml("Turret", turret, part_guids.get("turret"), (0, 0, -0.05), tscale)
        asset = DEFS / f"{did}.asset"
        asset.write_text(body, encoding="utf-8")
        gdef = conv.write_native_asset_meta(asset)
        line = f"  - {{fileID: 11400000, guid: {gdef}, type: 2}}"
        if gdef not in cat:
            new_entries.append(line)

        if did in by_id:
            by_id[did]["proxyAtlas"] = {
                "generator": GEN,
                "path": str(folder.relative_to(ROOT)),
                "anims": {p: v["anim"] for p, v in item["parts"].items()},
                "note": "原创程序化代理（每部件 1 个主动作）；完整动作集仍待 Blender 母版产出",
            }

    if new_entries:
        idx = cat.index("  Player0TeamColor:")
        cat = cat[:idx] + "\n".join(new_entries) + "\n" + cat[idx:]
        CATALOG.write_text(cat, encoding="utf-8")
    LEDGER.write_text(json.dumps(ledger, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    MANIFEST.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[GF RA2 Wire] defs={len(report)} catalogNew={len(new_entries)} ledger={len(ledger)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
