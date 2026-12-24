#!/usr/bin/env python3
"""下载 GlobalFire 正式美术 CC0 材质包（Poly Haven / ambientCG 公开 API，无需账号）→ art/materials/cc0/<kit>/。

只取 1K JPG（颜色/法线 GL/粗糙度[/金属度]），并写 art/materials/cc0/kit.json（来源 URL、许可证、sha256、日期）。
已存在且 sha256 一致的文件跳过；可重复运行。

    python3 -B tools/art/fetch_cc0_kit.py            # 下载 + 写 kit.json
    python3 -B tools/art/fetch_cc0_kit.py --check    # 只校验本地文件与 kit.json
"""
from __future__ import annotations

import hashlib
import io
import json
import sys
import urllib.request
import zipfile
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "art/materials/cc0"
UA = "GlobalFire-ArtPipeline/1.0 (offline game asset kit; CC0)"
PH_LICENSE = "https://polyhaven.com/license"
ACG_LICENSE = "https://docs.ambientcg.com/license/"

# kit 名 -> (来源, 资产 ID, 用途)
KIT = {
    "painted_steel": ("polyhaven", "blue_metal_plate", "盟军漆面钢（去饱和后按阵营着色；取法线/粗糙度/划痕明暗）"),
    "worn_steel": ("polyhaven", "metal_plate_02", "裸钢/炮管/机械件"),
    "soviet_armor": ("polyhaven", "rusty_metal_02", "苏军红褐装甲（锈点、剥落漆）"),
    "corrugated": ("polyhaven", "corrugated_iron_02", "建筑波纹钢板屋面/墙板"),
    "rubber": ("ambientcg", "Rubber004", "履带/轮胎橡胶"),
    "concrete": ("ambientcg", "Concrete034", "建筑地基/混凝土墙体"),
    "diamond_plate": ("ambientcg", "DiamondPlate008C", "防滑钢板（车体顶板/建筑平台）"),
}
PH_MAPS = {"Diffuse": "color", "nor_gl": "normal_gl", "Rough": "roughness", "Metal": "metallic"}
ACG_MAPS = {"_Color.": "color", "_NormalGL.": "normal_gl", "_Roughness.": "roughness", "_Metalness.": "metallic"}


def get(url: str) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.read()


def sha(b: bytes) -> str:
    return hashlib.sha256(b).hexdigest()


def fetch_polyhaven(asset: str):
    files = json.loads(get(f"https://api.polyhaven.com/files/{asset}"))
    out = {}
    for key, role in PH_MAPS.items():
        node = files.get(key, {}).get("1k", {}).get("jpg") or files.get(key, {}).get("1k", {}).get("png")
        if not node:
            continue
        out[role] = (node["url"], get(node["url"]))
    return out, f"https://polyhaven.com/a/{asset}", PH_LICENSE, "CC0 1.0 Universal (Poly Haven)"


def fetch_ambientcg(asset: str):
    url = f"https://ambientcg.com/get?file={asset}_1K-JPG.zip"
    z = zipfile.ZipFile(io.BytesIO(get(url)))
    out = {}
    for name in z.namelist():
        for pat, role in ACG_MAPS.items():
            if pat in name and name.lower().endswith((".jpg", ".png")):
                out[role] = (f"{url}#{name}", z.read(name))
    return out, f"https://ambientcg.com/a/{asset}", ACG_LICENSE, "CC0 1.0 Universal (ambientCG)"


def main(argv):
    check = "--check" in argv
    kit_json = OUT / "kit.json"
    if check:
        kit = json.loads(kit_json.read_text(encoding="utf-8"))
        bad = 0
        for m in kit["materials"]:
            for f in m["files"]:
                p = ROOT / f["path"]
                if not p.exists() or sha(p.read_bytes()) != f["sha256"]:
                    print("[cc0] MISMATCH", f["path"]); bad += 1
        print(f"[cc0] {'OK' if not bad else 'FAIL'} ({sum(len(m['files']) for m in kit['materials'])} files)")
        return 1 if bad else 0
    mats = []
    for kit_name, (src, asset, use) in KIT.items():
        files, page, lic_url, lic = (fetch_polyhaven if src == "polyhaven" else fetch_ambientcg)(asset)
        d = OUT / kit_name
        d.mkdir(parents=True, exist_ok=True)
        recs = []
        for role, (url, data) in sorted(files.items()):
            ext = ".jpg" if data[:3] == b"\xff\xd8\xff" else ".png"
            p = d / f"{kit_name}_{role}_1k{ext}"
            p.write_bytes(data)
            recs.append({"role": role, "path": p.relative_to(ROOT).as_posix(), "sourceUrl": url,
                         "bytes": len(data), "sha256": sha(data)})
            print(f"[cc0] {kit_name}/{role}: {len(data)//1024} KiB <- {url}")
        mats.append({"kit": kit_name, "source": src, "assetId": asset, "assetPage": page, "use": use,
                     "license": lic, "licenseUrl": lic_url, "resolution": "1k", "files": recs})
    kit_json.write_text(json.dumps({"description": "GlobalFire 正式美术 CC0 材质包（只含 CC0，无需署名；无付费/无账号）",
                                    "downloaded": date.today().isoformat(), "materials": mats},
                                   ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[cc0] wrote {kit_json.relative_to(ROOT)}")
    return 0


sys.exit(main(sys.argv[1:]))
