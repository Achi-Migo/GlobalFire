#!/usr/bin/env python3
"""生成 / 刷新 art/provenance.json（美术与音频资产来源 & 授权登记）。

- 以 harness/asset-ledger.json（既有逐文件台账）为基础，补齐 author / tool / sourceFiles / license / aiTools / date 等字段；
  程序化代理图集与 D4Pack 按定义目录合并为通配条目。
- 扫描 Assets/Art、Assets/Resources/HD2D/Cameos、Assets/Audio、Assets/Fonts、art/masters，未登记文件生成 "unregistered:" 条目（validate_art 会标红/标黄）。
- 保留手工与管线条目（id 前缀 formal: / master: / manual:），只重建 ledger: / unregistered: 前缀条目。

    python3 -B tools/art/gen_provenance.py            # 写 art/provenance.json
    python3 -B tools/art/gen_provenance.py --check    # 只检查是否需要刷新（不写）
"""
from __future__ import annotations

import argparse
import fnmatch
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LEDGER = ROOT / "harness/asset-ledger.json"
OUT = ROOT / "art/provenance.json"
SCAN = ["Assets/Art", "Assets/Resources/HD2D/Cameos", "Assets/Audio", "Assets/Fonts", "art/masters"]
ASSET_EXT = {".png", ".jpg", ".jpeg", ".tga", ".psd", ".exr", ".wav", ".ogg", ".mp3", ".otf", ".ttf", ".fbx", ".obj", ".blend", ".zip"}
KEEP_PREFIX = ("formal:", "master:", "manual:")
REQUIRED = ["id", "category", "stage", "paths", "author", "tool", "sourceFiles", "license", "aiTools", "date", "shippable"]


def git_date(path: str) -> str | None:
    out = subprocess.run(["git", "log", "--diff-filter=A", "--format=%as", "--", path], cwd=ROOT,
                         capture_output=True, text=True).stdout.strip().splitlines()
    return out[-1] if out else None


def classify(e: dict) -> dict:
    lic = e.get("license", "unknown")
    src = e.get("source", "")
    p = e["path"]
    ai_used = "AI" in lic or "AI 生成" in src or "AI-generated" in src
    if lic.startswith("project-owned-procedural"):
        stage, author = ("placeholder-procedural" if not e.get("shippable") else "procedural-final"), "GlobalFire 项目（程序化生成，无第三方输入）"
    elif lic.startswith("internal-test-only"):
        stage, author = "placeholder-thirdparty", "第三方素材包（作者/授权未确认）"
    elif "EA proprietary" in lic:
        stage, author = "reference-only", "Westwood/EA（版权方）"
    elif lic == "unknown":
        stage, author = "quarantine", "未知"
    elif lic.startswith("SIL-OFL"):
        stage, author = "licensed-final", "Google / Adobe（Noto Sans CJK）"
    elif "CEO" in lic:
        stage, author = "reference-project-owned", "GlobalFire 项目（CEO 提供/批准）"
    else:
        stage, author = "unclassified", "未知"
    if p.startswith("Assets/Audio"):
        cat = "audio"
    elif p.startswith("Assets/Fonts"):
        cat = "font"
    elif p.startswith("harness/visual-anchors"):
        cat = "reference-image"
    elif p.endswith(".zip"):
        cat = "third-party-pack"
    else:
        cat = "unit-sprite-atlas"
    tool = src.split(" via ")[-1].split(" (")[0] if " via " in src else ("AI 图像生成（工具名待补）" if ai_used else "未记录")
    return {"category": cat, "stage": stage, "author": author, "tool": tool, "license": lic,
            "aiTools": {"used": bool(ai_used), "tools": ([{"name": "待补充", "plan": "待补充", "termsUrl": None, "termsCheckedAt": None}]
                                                          if ai_used else [])},
            "shippable": bool(e.get("shippable") is True)}


def group_key(p: str) -> str | None:
    parts = p.split("/")
    if len(parts) >= 5 and parts[:3] == ["Assets", "Art", "Units"] and parts[3] in ("HD2D_RA2", "D4Pack", "SampleTank"):
        return "/".join(parts[:5]) if parts[3] != "SampleTank" else "/".join(parts[:4])
    return None


def build(existing: dict | None) -> dict:
    ledger = json.loads(LEDGER.read_text(encoding="utf-8"))
    groups: dict[str, list[dict]] = {}
    singles: list[dict] = []
    for e in ledger:
        k = group_key(e["path"])
        (groups.setdefault(k, []) if k else singles).append(e)
    entries = []
    for k, es in sorted(groups.items()):
        c = classify(es[0])
        entries.append({"id": f"ledger:{k}", **c, "paths": [f"{k}/*"],
                        "sourceFiles": sorted({es[0]['source'].split(' via ')[-1].split(' (')[0]}) if " via " in es[0]["source"] else [],
                        "thirdPartyInputs": [es[0]["source"]] if c["stage"] == "placeholder-thirdparty" else [],
                        "date": git_date(k) or "unknown", "approvedBy": None, "approvedAt": None,
                        "notes": es[0].get("notes", "")[:300], "ledgerFiles": len(es)})
    for e in singles:
        c = classify(e)
        entries.append({"id": f"ledger:{e['path']}", **c, "paths": [e["path"]],
                        "sourceFiles": [e["source"].split(" via ")[-1].split(" (")[0]] if " via " in e["source"] else [],
                        "thirdPartyInputs": [e["source"]] if c["stage"] in ("placeholder-thirdparty", "quarantine", "reference-only", "licensed-final") else [],
                        "date": git_date(e["path"]) or "unknown", "approvedBy": None, "approvedAt": None,
                        "notes": (e.get("source", "") + "；" + e.get("notes", ""))[:300]})
    kept = [x for x in (existing or {}).get("entries", []) if str(x.get("id", "")).startswith(KEEP_PREFIX)]
    pats = [(x["id"], p) for x in entries + kept for p in x["paths"]]
    tracked = subprocess.run(["git", "ls-files", *SCAN], cwd=ROOT, capture_output=True, text=True).stdout.splitlines()
    on_disk = {f for f in tracked if (ROOT / f).is_file()}
    for base in SCAN:
        b = ROOT / base
        if b.is_dir():
            on_disk |= {str(p.relative_to(ROOT)) for p in b.rglob("*") if p.is_file()}
    unreg: dict[str, list[str]] = {}
    for f in sorted(on_disk):
        if Path(f).suffix.lower() not in ASSET_EXT:
            continue
        if any(fnmatch.fnmatch(f, p) for _, p in pats):
            continue
        unreg.setdefault(str(Path(f).parent), []).append(f)
    for d, fs in sorted(unreg.items()):
        entries.append({"id": f"unregistered:{d}", "category": "unknown", "stage": "unregistered", "paths": fs,
                        "author": None, "tool": None, "sourceFiles": [], "license": None,
                        "aiTools": {"used": None, "tools": []}, "thirdPartyInputs": [], "date": None, "shippable": False,
                        "approvedBy": None, "approvedAt": None, "notes": "自动扫描发现的未登记资产：补全来源与授权后改为 manual: 条目"})
    allx = sorted(entries + kept, key=lambda x: x["id"])
    return {
        "$schema": "globalfire.art_provenance.v1",
        "schemaDoc": "art/provenance.schema.json",
        "description": "GlobalFire 美术/音频/字体资产来源与授权登记。正式发布（shippable=true）的资产必须有完整条目并通过 python3 -B tools/art/validate_art.py --strict。",
        "requiredFields": REQUIRED,
        "stages": ["greybox", "wip", "final", "licensed-final", "procedural-final", "placeholder-procedural",
                   "placeholder-thirdparty", "reference-only", "reference-project-owned", "quarantine", "unregistered", "template"],
        "entries": allx,
    }


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args(argv)
    existing = json.loads(OUT.read_text(encoding="utf-8")) if OUT.is_file() else None
    data = build(existing)
    text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
    if a.check:
        same = existing is not None and json.dumps(existing, ensure_ascii=False, indent=2) + "\n" == text
        print("[GF Provenance] up-to-date" if same else "[GF Provenance] 需要刷新：python3 -B tools/art/gen_provenance.py")
        return 0 if same else 1
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(text, encoding="utf-8")
    n = len(data["entries"])
    unreg = sum(1 for e in data["entries"] if e["id"].startswith("unregistered:"))
    print(f"[GF Provenance] {n} entries ({unreg} unregistered groups) -> {OUT.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
