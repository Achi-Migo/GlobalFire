"""构建正式母版（Phase A 风格样张）：程序化/参数化建模 + CC0 材质 + 规格单动画。

    blender --background --factory-startup --python tools/art/blender/masters/gf_build_master.py -- \
        --spec build/art/specs/ra2_grizzly_greybox.json --out art/masters/ra2_grizzly/ra2_grizzly_master.blend

一般通过：python3 -B tools/art/art_pipeline.py master --def ra2_grizzly
规格（部件/方向/帧数/fps/正交尺度/占地）来自 tools/art/art_greybox_spec.py build_spec（与灰模同源）；
造型与动画由 gf_tanks.py / gf_infantry.py / gf_buildings.py 生成，确定性（无随机数）。
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gf_kit  # noqa: E402

BUILDERS = {
    "ra2_grizzly": "gf_tanks", "ra2_rhino": "gf_tanks",
    "ra2_gi": "gf_infantry", "ra2_conscript": "gf_infantry",
    "ra2_allied_power_plant": "gf_buildings", "ra2_tesla_reactor": "gf_buildings",
}


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    spec = json.loads(Path(argv[argv.index("--spec") + 1]).read_text(encoding="utf-8"))
    out = Path(argv[argv.index("--out") + 1])
    prov = json.loads(argv[argv.index("--provenance") + 1]) if "--provenance" in argv else {}
    did = spec["defId"]
    builder = argv[argv.index("--builder") + 1] if "--builder" in argv else BUILDERS.get(did)
    if "--builder" not in argv and did not in BUILDERS:
        raise SystemExit(f"[GF Master] 没有 {did} 的正式母版脚本（Phase A 只有 6 个样张：{sorted(BUILDERS)}）")
    mod = __import__(builder)   # Phase A3：--builder gf_ai_mesh（AI 图生3D 网格，art/ai3d/<defId>/ai3d.json）
    M = gf_kit.Master(spec, stage="wip")
    info = mod.build(M) or {}
    prov = dict(prov)
    prov.setdefault("notes", info.get("notes", ""))
    M.finish(out, prov)


main()
