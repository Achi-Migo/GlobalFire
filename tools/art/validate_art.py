#!/usr/bin/env python3
"""GlobalFire 正式美术交付校验：按 art/spec_sheets.json 检查任何已交付的图集 / 母版 / 来源登记。

    python3 -B tools/art/validate_art.py                 # 全部定义；占位/灰模允许但标记
    python3 -B tools/art/validate_art.py --def ra2_grizzly
    python3 -B tools/art/validate_art.py --strict        # 发布门禁：占位、灰模、未登记来源都算错误
    python3 -B tools/art/validate_art.py --json /tmp/art_report.json

检查项：尺寸/POT/上限、方向数与帧数、pivot、通道齐全与图像模式、阵营色遮罩有效性、法线朝向、命名、
单文件与单定义体积预算、挂点、Def 接入、母版存在、来源登记（art/provenance.json）完整性、可发布资产的审批字段。
退出码：0 = 无错误（可能有警告）；1 = 有错误。
"""
from __future__ import annotations

import argparse
import fnmatch
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = ROOT / "art/spec_sheets.json"
PROV = ROOT / "art/provenance.json"
MANIFEST = ROOT / "tools/art/hd2d_ra2_asset_manifest.json"
DEFS = ROOT / "Assets/Resources/HD2D/Defs"
REPO_LIMIT_MIB = 100.0
REQ_PROV = ["author", "tool", "sourceFiles", "license", "aiTools", "date"]
CHANNELS = {"Albedo": "RGBA", "Normal": "RGB", "MSTE": "RGBA"}


def is_pot(n: int) -> bool:
    return n > 0 and (n & (n - 1)) == 0


class Result:
    def __init__(self):
        self.errors: list[str] = []
        self.warnings: list[str] = []
        self.flags: list[str] = []
        self.defs: dict[str, str] = {}

    def err(self, m):
        self.errors.append(m)

    def warn(self, m):
        self.warnings.append(m)


def load_prov():
    return json.loads(PROV.read_text(encoding="utf-8")) if PROV.is_file() else {"entries": []}


def prov_for(path: str, prov) -> dict | None:
    for e in prov["entries"]:
        for p in e.get("paths", []):
            if fnmatch.fnmatch(path, p) or path == p:
                return e
    return None


def prov_missing(e: dict) -> list[str]:
    miss = [k for k in REQ_PROV if e.get(k) in (None, "", [], "unknown", "未知", "未记录") and k != "sourceFiles"]
    ai = e.get("aiTools") or {}
    if ai.get("used") is None:
        miss.append("aiTools.used")
    elif ai.get("used"):
        for t in ai.get("tools", []):
            for k in ("name", "plan", "termsUrl", "termsCheckedAt"):
                if t.get(k) in (None, "", "待补充"):
                    miss.append(f"aiTools.tools.{k}")
    return sorted(set(miss))


def meta_guid(p: Path) -> str | None:
    m = Path(str(p) + ".meta")
    if not m.is_file():
        return None
    g = re.search(r"^guid:\s*(\w+)", m.read_text(encoding="utf-8"), re.M)
    return g.group(1) if g else None


def def_layer_guids(did: str) -> dict:
    a = DEFS / f"{did}.asset"
    if not a.is_file():
        return {}
    txt = a.read_text(encoding="utf-8")
    out = {}
    for layer in ("Hull", "Turret"):
        m = re.search(rf"^  {layer}:\n    Albedo: \{{fileID: \d+(?:, guid: (\w+))?", txt, re.M)
        out[layer] = m.group(1) if m and m.group(1) else None
    return out


def check_image_set(did, part, an, out_dir: Path, sd: dict, prov, res: Result, strict_scale=True):
    import numpy as np
    from PIL import Image
    files = {ch: out_dir / f"{did}_{part['part']}_{an['name']}_{ch}.png" for ch in CHANNELS}
    meta_p = out_dir / f"{did}_{part['part']}_{an['name']}_meta.json"
    tag = f"{did}/{part['part']}/{an['name']}"
    missing = [str(p.name) for p in [*files.values(), meta_p] if not p.is_file()]
    if missing:
        (res.err if an["required"] else res.warn)(f"{tag}: 缺少 {', '.join(missing)}")
        return 0
    meta = json.loads(meta_p.read_text(encoding="utf-8"))
    if meta.get("directions") != part["dirs"] or meta.get("frames") != an["frames"]:
        res.err(f"{tag}: 方向×帧 {meta.get('directions')}×{meta.get('frames')} != 规格 {part['dirs']}×{an['frames']}")
    if meta.get("pivot") != [0.5, 0.5]:
        res.err(f"{tag}: pivot {meta.get('pivot')} != [0.5, 0.5]")
    if meta.get("cols", 0) * meta.get("rows", 0) < part["dirs"] * an["frames"]:
        res.err(f"{tag}: cols×rows 容纳不下全部单元")
    cw, ch_ = meta.get("cellWidth", 0), meta.get("cellHeight", 0)
    if strict_scale and (cw < part["frameSize"] - 4 or ch_ < part["frameSize"] - 4):
        res.err(f"{tag}: 单元 {cw}×{ch_} 小于规格单帧 {part['frameSize']} px（冒烟缩放产物不能交付）")
    if meta.get("layout") != "index=dir*frames+frame,row-major,top-left":
        res.err(f"{tag}: layout 字段不符")
    total = meta_p.stat().st_size
    alpha = None
    for chn, mode in CHANNELS.items():
        p = files[chn]
        rel = str(p.relative_to(ROOT))
        size = p.stat().st_size
        total += size
        if size > sd["budget"]["maxBytesPerFile"]:
            res.err(f"{rel}: {size} 字节超过单文件上限 {sd['budget']['maxBytesPerFile']}")
        im = Image.open(p)
        if im.mode != mode:
            res.err(f"{rel}: 图像模式 {im.mode} != {mode}")
        w, h = im.size
        if (w, h) != (meta.get("atlasWidth"), meta.get("atlasHeight")):
            res.err(f"{rel}: 尺寸 {w}×{h} 与 meta {meta.get('atlasWidth')}×{meta.get('atlasHeight')} 不符")
        if not (is_pot(w) and is_pot(h)) or max(w, h) > 4096:
            res.err(f"{rel}: 尺寸 {w}×{h} 非 2 的幂或超过 4096")
        if meta.get("files", {}).get(chn.lower()) != p.name:
            res.err(f"{tag}: meta.files.{chn.lower()} != {p.name}")
        e = prov_for(rel, prov)
        if e is None:
            res.err(f"{rel}: art/provenance.json 无来源条目")
        elif prov_missing(e):
            res.err(f"{rel}: 来源条目 {e['id']} 缺字段 {prov_missing(e)}")
        arr = np.asarray(im.convert(mode))
        if chn == "Albedo":
            alpha = arr[..., 3]
        elif chn == "MSTE" and alpha is not None:
            empty = alpha == 0
            leak = float((arr[..., 2][empty] > 2).mean()) if empty.any() else 0.0
            # 打包重采样会让 1px 抗锯齿边缘轻微外溢（着色器按 alpha 裁剪，无害）；大面积外溢才是遮罩画错
            if leak > 0.02:
                res.err(f"{rel}: 阵营色遮罩溢出到透明区 {leak:.2%}")
            elif leak > 0.005:
                res.warn(f"{rel}: 阵营色遮罩轻微溢出到透明区 {leak:.2%}")
            opaque = alpha > 200
            cover = float((arr[..., 2][opaque] > 127).mean()) if opaque.any() else 0.0
            neutral = sd["teamColorAreas"].startswith("无")
            if neutral and cover > 0.002:
                res.warn(f"{rel}: 中立定义却有阵营色遮罩 {cover:.2%}")
            if not neutral and cover < 0.005:
                res.warn(f"{rel}: 阵营色遮罩覆盖率 {cover:.2%} < 0.5%（规格要求：{sd['teamColorAreas']}）")
            mid = ((arr[..., 2] > 40) & (arr[..., 2] < 215) & opaque)
            if opaque.any() and float(mid.mean() / max(1e-9, opaque.mean())) > 0.10:
                res.warn(f"{rel}: 阵营色遮罩中间值过多（应为 0/255 二值，抗锯齿边缘除外）")
            if int(arr[..., 3].min()) < 1:
                res.warn(f"{rel}: MSTE.A 存在 0 值（约定背景 A=1）")
        elif chn == "Normal" and alpha is not None:
            opaque = alpha > 200
            if opaque.any():
                n = arr[..., :3][opaque].astype(np.float32) / 127.5 - 1.0
                away = float((n[:, 2] < -0.05).mean())
                if away > 0.2:
                    res.err(f"{rel}: {away:.0%} 不透明像素法线背向相机（视空间 z<0），通道可能未按约定编码")
                elif away > 0.05:
                    res.warn(f"{rel}: {away:.1%} 不透明像素法线背向相机")
                ln = float(np.abs(np.linalg.norm(n, axis=1) - 1.0).mean())
                if ln > 0.2:
                    res.warn(f"{rel}: 法线长度偏离 1（平均 {ln:.2f}）")
    tr = float((alpha == 0).mean()) if alpha is not None else 0.0
    if tr > 0.72:
        res.warn(f"{tag}: Albedo 透明占比 {tr:.0%} > 72%（texture-policy 软门禁）")
    return total


def check_def(did: str, sd: dict, prov, manifest_asset: dict, res: Result):
    out_dir = ROOT / sd["outputDir"].rstrip("/")
    rig_p = out_dir / f"{did}_rig.json"
    master = ROOT / sd["master"]
    if not master.is_file() and (ROOT / "build/art/masters" / did / f"{did}_master.blend").is_file():
        master = ROOT / "build/art/masters" / did / f"{did}_master.blend"
    status = "spec_only"
    if rig_p.is_file():
        rig = json.loads(rig_p.read_text(encoding="utf-8"))
        stage = rig.get("stage", "unknown")
        status = f"formal:{stage}"
        total = rig_p.stat().st_size
        for part in sd["parts"]:
            rp = rig.get("parts", {}).get(part["part"])
            if rp is None:
                res.err(f"{did}: rig.json 缺少部件 {part['part']}")
                continue
            for an in part["anims"]:
                total += check_image_set(did, part, an, out_dir, sd, prov, res, strict_scale=rig.get("scale", 1.0) >= 1.0)
            have = {f"ATT_{part['part']}_{k}" for k in rp.get("attachments", {})}
            need = {a for a in sd["attachments"] if a.startswith(f"ATT_{part['part']}_")}
            if need - have:
                res.warn(f"{did}/{part['part']}: 母版缺少挂点 {sorted(need - have)}")
        if rig.get("scale", 1.0) < 1.0:
            res.err(f"{did}: 以 --scale {rig.get('scale')} 冒烟烘焙，不能作为交付")
        budget = sd["budget"]["maxMiBTotal"] * 1024 * 1024
        if total > budget:
            res.warn(f"{did}: 图集合计 {total / 1048576:.2f} MiB 超过预算 {sd['budget']['maxMiBTotal']} MiB")
        lg = def_layer_guids(did)
        prim = rig["parts"][sd["parts"][0]["part"]]["primary"]
        want = meta_guid(out_dir / f"{did}_{sd['parts'][0]['part']}_{prim}_Albedo.png")
        if lg.get("Hull") != want:
            res.warn(f"{did}: Def 资产未接入正式图集（Hull.Albedo guid {lg.get('Hull')} != {want}；运行 art_pipeline.py bake --wire）")
        if stage in ("greybox", "template", "unknown"):
            res.flags.append(f"{did}: 灰模管线验证图集（stage={stage}），非最终美术")
        if not master.is_file():
            res.warn(f"{did}: 缺少母版 {sd['master']}（rig 记录：{rig.get('master')}）")
    else:
        g = def_layer_guids(did).get("Hull")
        status = "placeholder" if g else "missing"
        res.flags.append(f"{did}: 仍使用 GF-P1-17 程序化占位图集" if g else f"{did}: 无任何图集")
    if master.is_file():
        mrel = str(master.relative_to(ROOT))
        e = prov_for(mrel, prov)
        if e is None and not mrel.startswith("build/"):  # build/ 下为本地可重建灰模，不入库、不要求登记
            res.err(f"{mrel}: art/provenance.json 无来源条目")
        mstage = (e or {}).get("stage", "greybox-local" if mrel.startswith("build/") else "?")
        status += f" | master:{mstage}"
    else:
        status += " | master:none"
    if manifest_asset.get("shippable"):
        entry = prov_for(f"{sd['outputDir']}{did}_x", prov) or {}
        if entry.get("stage") != "final" or not entry.get("approvedBy") or not entry.get("approvedAt") or prov_missing(entry):
            res.err(f"{did}: 清单标记 shippable=true，但来源条目未达到 stage=final + approvedBy/approvedAt + 字段完整")
    res.defs[did] = status


def check_global(prov, res: Result):
    ledger = json.loads((ROOT / "harness/asset-ledger.json").read_text(encoding="utf-8"))
    for e in ledger:
        if e.get("shippable") is True:
            pe = prov_for(e["path"], prov)
            if pe is None:
                res.err(f"{e['path']}: 台账 shippable=true 但 art/provenance.json 无条目")
            elif prov_missing(pe):
                res.err(f"{e['path']}: 可发布资产来源条目 {pe['id']} 缺字段 {prov_missing(pe)}")
    unreg = [e["id"] for e in prov["entries"] if str(e.get("id", "")).startswith("unregistered:")]
    if unreg:
        res.warn(f"art/provenance.json 有 {len(unreg)} 组未登记资产：{unreg[:5]}")
    for e in prov["entries"]:
        if e.get("stage") in ("placeholder-thirdparty", "reference-only", "quarantine") and e.get("shippable"):
            res.err(f"{e['id']}: {e['stage']} 资产不得 shippable=true")
    try:
        r = subprocess.run([sys.executable, "-B", str(ROOT / "tools/art/gen_art_specs.py"), "--check"], capture_output=True, text=True, cwd=ROOT)
        if r.returncode != 0:
            res.warn("art/spec_sheets.json / docs/art/specs 与清单不同步：运行 python3 -B tools/art/gen_art_specs.py")
    except Exception as ex:  # noqa: BLE001
        res.warn(f"规格单同步检查失败：{ex}")
    try:
        out = subprocess.run(["git", "ls-files", "-z"], capture_output=True, cwd=ROOT).stdout.split(b"\0")
        # Git LFS 跟踪的文件不占 Git 对象库，只计非 LFS 体积（见 docs/art/pipeline.md §7）
        lfs = subprocess.run(["git", "lfs", "ls-files", "-n"], capture_output=True, text=True, cwd=ROOT)
        lfs_set = set(lfs.stdout.splitlines()) if lfs.returncode == 0 else set()
        files = [f.decode() for f in out if f]
        tracked = sum((ROOT / f).stat().st_size for f in files if f not in lfs_set and (ROOT / f).is_file())
        lfs_bytes = sum((ROOT / f).stat().st_size for f in files if f in lfs_set and (ROOT / f).is_file())
        atlas_attr = subprocess.run(["git", "check-attr", "filter", "--", "Assets/Art/Units/ra2_probe/x.png"],
                                    capture_output=True, text=True, cwd=ROOT).stdout
        spec = json.loads(SPEC.read_text(encoding="utf-8"))
        projected = 0.0 if "filter: lfs" in atlas_attr else sum(d["budget"]["maxMiBTotal"] for d in spec["defs"].values())
        mib = tracked / 1048576
        if mib + projected > REPO_LIMIT_MIB:
            res.warn(f"仓库体积：当前非 LFS 跟踪 {mib:.1f} MiB + 36 定义正式图集预算 {projected:.1f} MiB > {REPO_LIMIT_MIB:.0f} MiB 项目软上限；"
                     f"量产前需决定 Git LFS / 独立美术仓库（见 docs/art/production-brief.md §8）")
        elif lfs_bytes:
            print(f"  i 仓库体积：非 LFS 跟踪 {mib:.1f} MiB；LFS 跟踪 {lfs_bytes / 1048576:.1f} MiB（GitHub 免费额度 10 GiB 存储 + 10 GiB/月带宽）")
    except Exception as ex:  # noqa: BLE001
        res.warn(f"仓库体积估算失败：{ex}")


def run(def_ids=None, strict=False) -> Result:
    res = Result()
    if not SPEC.is_file():
        res.err("缺少 art/spec_sheets.json（运行 python3 -B tools/art/gen_art_specs.py）")
        return res
    spec = json.loads(SPEC.read_text(encoding="utf-8"))
    prov = load_prov()
    if not PROV.is_file():
        res.err("缺少 art/provenance.json（运行 python3 -B tools/art/gen_provenance.py）")
    man = {a["defId"]: a for a in json.loads(MANIFEST.read_text(encoding="utf-8"))["assets"]}
    if set(man) != set(spec["defs"]):
        res.err("art/spec_sheets.json 与资产清单定义集合不一致")
    for did, sd in spec["defs"].items():
        if def_ids and did not in def_ids:
            continue
        check_def(did, sd, prov, man.get(did, {}), res)
    if not def_ids:
        check_global(prov, res)
    if strict:
        res.errors += [f"[strict] {f}" for f in res.flags]
        res.errors += [f"[strict] {w}" for w in res.warnings if "未登记" in w]
    return res


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--def", dest="def_id", action="append")
    ap.add_argument("--strict", action="store_true")
    ap.add_argument("--json", type=Path)
    ap.add_argument("-v", "--verbose", action="store_true")
    a = ap.parse_args(argv)
    res = run(a.def_id, a.strict)
    counts: dict[str, int] = {}
    for s in res.defs.values():
        k = s.split(" |")[0]
        counts[k] = counts.get(k, 0) + 1
    print(f"GlobalFire art validation  defs={len(res.defs)}  " + "  ".join(f"{k}={v}" for k, v in sorted(counts.items())))
    for did, s in res.defs.items():
        if a.verbose or not s.startswith("placeholder"):
            print(f"  · {did:<28} {s}")
    for f in res.flags if a.verbose else [f for f in res.flags if "灰模" in f]:
        print(f"  ⚑ {f}")
    for w in res.warnings:
        print(f"  ! {w}")
    for e in res.errors:
        print(f"  ✘ {e}")
    if a.json:
        a.json.write_text(json.dumps({"defs": res.defs, "errors": res.errors, "warnings": res.warnings, "flags": res.flags},
                                     ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"ART_VALIDATION: {'FAIL' if res.errors else 'PASS'} (errors={len(res.errors)} warnings={len(res.warnings)} flags={len(res.flags)})")
    return 1 if res.errors else 0


if __name__ == "__main__":
    sys.exit(main())
