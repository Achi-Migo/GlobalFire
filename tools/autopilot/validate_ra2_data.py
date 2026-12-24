#!/usr/bin/env python3
"""GlobalFire classic_ra2 数据校验（GF-P1-02）。

检查：
  1. Assets/Data 与 Assets/Resources/Data 下所有 JSON 合法，且两目录文件集合与内容逐字节一致；
  2. gamemodes.json 含 classic_ra2（默认）与 globalfire_original；
  3. factions.json 中 classic_ra2 阵营恰为 allies / soviets，原创 8 国保持无 gameMode；
  4. power.json 字段完整、数值合法、曲线严格降序、side 合法、每个阵营至少一个发电建筑；
  5. 数据中不得出现被禁用的第三阵营（按 id/名称/文本匹配）。
退出码 0 = 通过，1 = 失败。所有数值只读自 JSON，本脚本不写死任何玩法数值。
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent
DATA = ROOT / "Assets/Data"
RES = ROOT / "Assets/Resources/Data"
CLASSIC = "classic_ra2"
ORIGINAL = "globalfire_original"
CLASSIC_SIDES = {"allies", "soviets"}
ORIGINAL_FACTION_COUNT = 8
FORBIDDEN_RE = re.compile(r"yuri|尤里", re.IGNORECASE)
POWER_FIELDS = ("lowPowerRatio", "productionSpeedCurve", "radarMinRatio", "defenseMinRatio", "buildings")
BUILDING_FIELDS = ("defId", "side", "powerOutput", "powerDrain", "category")
CATEGORIES = {"base", "power", "production", "economy", "radar", "tech", "defense"}


def main() -> int:
    errs: list[str] = []
    data_files = sorted(p.name for p in DATA.glob("*.json"))
    res_files = sorted(p.name for p in RES.glob("*.json"))
    if data_files != res_files:
        errs.append(f"双目录文件集合不一致: Data={data_files} Resources={res_files}")
    parsed: dict[str, object] = {}
    for name in data_files:
        a = (DATA / name).read_bytes()
        b = (RES / name).read_bytes() if (RES / name).is_file() else None
        if a != b:
            errs.append(f"{name}: Assets/Data 与 Assets/Resources/Data 内容不一致")
        try:
            parsed[name] = json.loads(a.decode("utf-8-sig"))
        except Exception as exc:  # noqa: BLE001
            errs.append(f"{name}: JSON 非法: {exc}")
        text = a.decode("utf-8", errors="replace")
        for ln, line in enumerate(text.splitlines(), 1):
            if FORBIDDEN_RE.search(line):
                errs.append(f"{name}:{ln}: 出现禁用阵营引用")

    modes = parsed.get("gamemodes.json")
    if not isinstance(modes, dict):
        errs.append("gamemodes.json 缺失或不是对象")
    else:
        ids = {m.get("id") for m in modes.get("modes", [])}
        if not {CLASSIC, ORIGINAL} <= ids:
            errs.append(f"gamemodes.json 缺少模式: {sorted({CLASSIC, ORIGINAL} - ids)}")
        if modes.get("defaultMode") != CLASSIC:
            errs.append("gamemodes.json defaultMode 应为 classic_ra2")

    factions = parsed.get("factions.json")
    if not isinstance(factions, list):
        errs.append("factions.json 缺失或不是数组")
    else:
        classic = [f for f in factions if f.get("gameMode") == CLASSIC]
        original = [f for f in factions if not f.get("gameMode")]
        other = [f.get("id") for f in factions if f.get("gameMode") not in (None, "", CLASSIC)]
        if {f.get("id") for f in classic} != CLASSIC_SIDES or len(classic) != len(CLASSIC_SIDES):
            errs.append(f"classic_ra2 阵营必须恰为 allies/soviets，实际 {[f.get('id') for f in classic]}")
        if len(original) != ORIGINAL_FACTION_COUNT:
            errs.append(f"原创阵营应保持 {ORIGINAL_FACTION_COUNT} 个，实际 {len(original)}")
        if other:
            errs.append(f"未知 gameMode 阵营: {other}")
        for f in classic:
            for k in ("id", "name", "gameMode"):
                if not f.get(k):
                    errs.append(f"classic 阵营 {f.get('id')} 缺少字段 {k}")

    power = parsed.get("power.json")
    if not isinstance(power, dict):
        errs.append("power.json 缺失或不是对象")
    else:
        for k in POWER_FIELDS:
            if k not in power:
                errs.append(f"power.json 缺少字段 {k}")
        if not power.get("lowPowerRatio", 0) > 0:
            errs.append("power.json lowPowerRatio 必须 > 0")
        for k in ("radarMinRatio", "defenseMinRatio"):
            if power.get(k, -1) < 0:
                errs.append(f"power.json {k} 不得为负")
        curve = power.get("productionSpeedCurve") or []
        if not curve:
            errs.append("power.json productionSpeedCurve 为空")
        prev = None
        for i, pt in enumerate(curve):
            r, m = pt.get("ratio"), pt.get("multiplier")
            if not isinstance(r, (int, float)) or not isinstance(m, (int, float)):
                errs.append(f"曲线点 {i} 缺少 ratio/multiplier")
                continue
            if not 0 < m <= 1:
                errs.append(f"曲线点 {i} multiplier 必须在 (0,1]")
            if prev is not None and r >= prev:
                errs.append("productionSpeedCurve 必须按 ratio 严格降序")
            prev = r
        seen: set[str] = set()
        producers = {s: 0 for s in CLASSIC_SIDES}
        for b in power.get("buildings") or []:
            for k in BUILDING_FIELDS:
                if k not in b:
                    errs.append(f"power.json 建筑 {b.get('defId')} 缺少字段 {k}")
            did = b.get("defId")
            if did in seen:
                errs.append(f"power.json 重复 defId {did}")
            seen.add(did)
            if b.get("side") not in CLASSIC_SIDES | {"both"}:
                errs.append(f"power.json {did} side 非法: {b.get('side')}")
            if b.get("category") not in CATEGORIES:
                errs.append(f"power.json {did} category 非法: {b.get('category')}")
            if not (isinstance(b.get("powerOutput"), int) and b["powerOutput"] >= 0 and
                    isinstance(b.get("powerDrain"), int) and b["powerDrain"] >= 0):
                errs.append(f"power.json {did} 电力数值必须为非负整数")
            if b.get("powerOutput", 0) > 0:
                for s in (CLASSIC_SIDES if b.get("side") == "both" else {b.get("side")}):
                    if s in producers:
                        producers[s] += 1
        for s, n in producers.items():
            if n == 0:
                errs.append(f"{s} 没有任何发电建筑")

    print(f"validate_ra2_data  root={ROOT}  files={len(data_files)}")
    for e in errs:
        print("  FAIL " + e)
    print("RA2_DATA_RESULT: " + ("FAIL" if errs else "PASS"))
    return 1 if errs else 0


if __name__ == "__main__":
    sys.exit(main())
