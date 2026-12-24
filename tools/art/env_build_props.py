#!/usr/bin/env python3
"""Poly Haven CC0 模型 → 经典模式环境道具（减面 3D FBX）与斜视角精灵（树木 / 灌木）。

前置：python3 -B tools/art/fetch_polyhaven_env.py（下载到 art/environment/polyhaven/，不入库）
输出：Assets/Art/Environment/Resources/Env/Props/<asset>.fbx + <asset>_albedo.jpg / _normal.png
      Assets/Art/Environment/Resources/Env/Sprites/<asset>_<i>_albedo.png / _normal.png
      art/environment/env_assets.json（尺寸 / 三角面 / 精灵枢轴）+ Assets/Art/Environment/Resources/Env/env_assets_runtime.json（C# 运行时读取的扁平表）

    python3 -B tools/art/env_build_props.py [asset ...]
"""
from __future__ import annotations

import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "art/environment/polyhaven"
OUT = ROOT / "Assets/Art/Environment/Resources/Env"
SCRIPT = ROOT / "tools/art/blender/env/gf_env_export.py"

# asset -> (mode, 参数, join|split, 贴图尺寸)
MESHES = {
    "namaqualand_cliff_01": (3200, "join", 1024),
    "rock_face_02": (2400, "join", 1024),
    "namaqualand_boulder_02": (2400, "join", 1024),
    "boulder_01": (1600, "join", 1024),
    "rock_moss_set_01": (3600, "split", 1024),
    "dead_tree_trunk": (900, "join", 512),
    "tree_stump_01": (900, "join", 512),
    "old_tyre": (700, "join", 256),
    "barrel_03": (800, "join", 512),
    "wooden_crate_01": (900, "join", 512),
    "old_military_crate": (1600, "join", 512),
    "concrete_road_barrier": (700, "join", 512),
}
SPRITES = {
    "jacaranda_tree": (256, "join"),
    "island_tree_02": (256, "join"),
    "tree_small_02": (256, "join"),
}


def blender(*args):
    cmd = ["blender", "-b", "--factory-startup", "-noaudio", "-P", str(SCRIPT), "--", *map(str, args)]
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0 or ("MESH_OK" not in r.stdout and "SPRITE_OK" not in r.stdout):
        print(r.stdout[-3000:], r.stderr[-3000:])
        raise SystemExit(f"blender failed: {args[:2]}")
    return r.stdout


def find_tex(asset: str, kind: str) -> Path:
    d = SRC / asset / "textures"
    exact = d / f"{asset}_{kind}_1k.jpg"
    if exact.exists():
        return exact
    return sorted(d.glob(f"*_{kind}_1k.jpg"))[0]


def main(argv):
    only = set(argv)
    manifest_path = ROOT / "art/environment/env_assets.json"
    man = json.loads(manifest_path.read_text()) if manifest_path.exists() else {"meshes": {}, "sprites": {}}
    (OUT / "Props").mkdir(parents=True, exist_ok=True)
    (OUT / "Sprites").mkdir(parents=True, exist_ok=True)
    for asset, (tris, mode, tex) in MESHES.items():
        if only and asset not in only:
            continue
        with tempfile.TemporaryDirectory() as td:
            blender(asset, "mesh", td, SRC / asset, tris, mode)
            shutil.copy(Path(td) / f"{asset}.fbx", OUT / "Props" / f"{asset}.fbx")
            info = json.loads((Path(td) / f"{asset}_mesh.json").read_text())
        Image.open(find_tex(asset, "diff")).convert("RGB").resize((tex, tex), Image.LANCZOS).save(OUT / "Props" / f"{asset}_albedo.jpg", quality=92)
        Image.open(find_tex(asset, "nor_gl")).convert("RGB").resize((tex, tex), Image.LANCZOS).save(OUT / "Props" / f"{asset}_normal.png", optimize=True)
        man["meshes"][asset] = info["objects"]
        print("mesh", asset, sum(o["tris"] for o in info["objects"]), "tris")
    for asset, (px, mode) in SPRITES.items():
        if only and asset not in only:
            continue
        with tempfile.TemporaryDirectory() as td:
            blender(asset, "sprite", td, SRC / asset, px, mode)
            info = json.loads((Path(td) / f"{asset}_sprites.json").read_text())
            for sp in info["sprites"]:
                for k in ("albedo", "normal"):
                    shutil.copy(Path(td) / f"{sp['name']}_{k}.png", OUT / "Sprites" / f"{sp['name']}_{k}.png")
        man["sprites"][asset] = [{k: v for k, v in sp.items() if k in ("name", "px", "orthoM", "pivotUV", "sizeM")} for sp in info["sprites"]]
        print("sprite", asset, len(info["sprites"]))
    manifest_path.write_text(json.dumps(man, indent=1, sort_keys=True) + "\n")
    # Unity JsonUtility 只认数组：另写一份扁平表供运行时读取
    flat = {"meshes": [{"asset": a, "name": o["name"], "tris": o["tris"], "sizeM": o["size_m"]}
                       for a in sorted(man["meshes"]) for o in man["meshes"][a]],
            "sprites": [dict(asset=a, **sp) for a in sorted(man["sprites"]) for sp in man["sprites"][a]]}
    (OUT / "env_assets_runtime.json").write_text(json.dumps(flat, indent=1) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
