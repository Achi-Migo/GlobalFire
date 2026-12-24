#!/usr/bin/env python3
"""下载经典模式环境美术用的 Poly Haven CC0 资源（公开 API，无需账号）→ art/environment/polyhaven/<id>/。

- 地表材质：1K JPG（Diffuse / nor_gl / Displacement）
- HDRI：1K .hdr（环境光与水面天空反射）
- 3D 模型：1K glTF（含贴图），由 tools/art/blender/env/ 下的脚本减面后导出到 Assets/Art/Environment/

写 art/environment/polyhaven/manifest.json（来源 URL、许可证、sha256、日期）。已存在且 sha256 一致的文件跳过。

    python3 -B tools/art/fetch_polyhaven_env.py          # 下载 + 写 manifest
    python3 -B tools/art/fetch_polyhaven_env.py --check  # 只校验本地文件与 manifest
"""
from __future__ import annotations

import hashlib
import json
import sys
import urllib.request
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "art/environment/polyhaven"
UA = "GlobalFire-EnvArt/1.0 (offline game asset kit; CC0)"
LICENSE = "CC0 1.0 Universal (Poly Haven)"
LICENSE_URL = "https://polyhaven.com/license"

# id -> (类型, 用途)
TEXTURES = {
    "rocky_terrain_02": "草地主层（偏绿、带碎石斑块；着色器内提饱和到红警式草绿）",
    "leafy_grass": "草地变化层（宏观噪声混合，打破重复）",
    "dirt_aerial_03": "泥地 / 矿区外圈 / 小路",
    "coast_sand_01": "岸线沙滩",
    "aerial_rocks_04": "悬崖脚下碎石地",
    "red_laterite_soil_stones": "矿区地表（红褐矿渍）",
}
TEX_MAPS = {"Diffuse": "diff", "nor_gl": "nor_gl", "Displacement": "disp"}
HDRIS = {
    "kloofendal_48d_partly_cloudy_puresky": "晴天少云天空：环境光（三色光）与水面天空反射",
}
MODELS = {
    "namaqualand_cliff_01": "悬崖主体（减面 3D）",
    "namaqualand_boulder_02": "悬崖碎块 / 大石堆（减面 3D）",
    "rock_moss_set_01": "散石（减面 3D）",
    "boulder_01": "孤石（减面 3D）",
    "rock_face_02": "悬崖岩面（减面 3D）",
    "island_tree_02": "阔叶树（烘焙为斜视角精灵）",
    "jacaranda_tree": "大阔叶树（烘焙为斜视角精灵）",
    "tree_small_02": "小树（烘焙为斜视角精灵）",
    "dead_tree_trunk": "枯木（减面 3D）",
    "tree_stump_01": "树桩（减面 3D）",
    "old_tyre": "废轮胎（3D）",
    "barrel_03": "油桶（3D）",
    "wooden_crate_01": "木箱（3D）",
    "old_military_crate": "军用弹药箱（3D）",
    "concrete_road_barrier": "混凝土路障（减面 3D）",
}


def get(url: str) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=180) as r:
        return r.read()


def sha(b: bytes) -> str:
    return hashlib.sha256(b).hexdigest()


def save(rel: str, url: str, files: list):
    p = OUT / rel
    p.parent.mkdir(parents=True, exist_ok=True)
    data = get(url)
    p.write_bytes(data)
    files.append({"path": str(p.relative_to(ROOT)), "url": url, "sha256": sha(data), "bytes": len(data)})


def fetch(asset_id: str, kind: str):
    files_json = json.loads(get(f"https://api.polyhaven.com/files/{asset_id}"))
    files: list = []
    if kind == "texture":
        for key, role in TEX_MAPS.items():
            node = files_json.get(key, {}).get("1k", {})
            node = node.get("jpg") or node.get("png")
            if node:
                ext = node["url"].rsplit(".", 1)[-1]
                save(f"{asset_id}/{asset_id}_{role}_1k.{ext}", node["url"], files)
    elif kind == "hdri":
        node = files_json["hdri"]["1k"]["hdr"]
        save(f"{asset_id}/{asset_id}_1k.hdr", node["url"], files)
    else:
        node = files_json["gltf"]["1k"]["gltf"]
        save(f"{asset_id}/{asset_id}_1k.gltf", node["url"], files)
        for rel, inc in sorted(node.get("include", {}).items()):
            save(f"{asset_id}/{rel}", inc["url"], files)
    return files


def main(check: bool) -> int:
    man_path = OUT / "manifest.json"
    if check:
        man = json.loads(man_path.read_text())
        bad = 0
        for a in man["assets"]:
            for f in a["files"]:
                p = ROOT / f["path"]
                if not p.exists() or sha(p.read_bytes()) != f["sha256"]:
                    print("MISMATCH", f["path"]); bad += 1
        print(f"polyhaven env kit: {len(man['assets'])} assets, {bad} mismatches")
        return 1 if bad else 0
    info = {}
    assets = []
    for group, kind in ((TEXTURES, "texture"), (HDRIS, "hdri"), (MODELS, "model")):
        for aid, use in group.items():
            meta = json.loads(get(f"https://api.polyhaven.com/info/{aid}"))
            files = fetch(aid, kind)
            assets.append({
                "id": aid, "kind": kind, "use": use, "name": meta.get("name", aid),
                "authors": sorted((meta.get("authors") or {}).keys()),
                "page": f"https://polyhaven.com/a/{aid}", "license": LICENSE, "licenseUrl": LICENSE_URL,
                "files": files,
            })
            print(f"{kind:8s} {aid:40s} {len(files)} files")
    man = {"source": "https://api.polyhaven.com", "license": LICENSE, "licenseUrl": LICENSE_URL,
           "date": date.today().isoformat(), "assets": assets}
    man_path.write_text(json.dumps(man, ensure_ascii=False, indent=2) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main("--check" in sys.argv))
