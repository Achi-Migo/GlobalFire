#!/usr/bin/env python3
"""GlobalFire classic_ra2 数据校验（GF-P1-02）。

检查：
  1. Assets/Data 与 Assets/Resources/Data 下所有 JSON 合法，且两目录文件集合与内容逐字节一致；
  2. gamemodes.json 含 classic_ra2（默认）与 globalfire_original；
  3. factions.json 中 classic_ra2 阵营恰为 allies / soviets，原创 8 国保持无 gameMode；
  4. power.json 字段完整、数值合法、曲线严格降序、side 合法、每个阵营至少一个发电建筑；
  5. 数据中不得出现被禁用的第三阵营（按 id/名称/文本匹配）；
  6. （GF-P1-07）经典名册：units/buildings 的 faction/side、producer、requires、ra2Armor、warhead 引用完整，
     buildings.json 与 power.json 建筑集合一致，counters.json classic_ra2 矩阵覆盖全部护甲。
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

    # ---- GF-P1-07：经典名册 / 建筑 / 护甲×弹头矩阵引用完整性 ----
    errs.extend(check_classic_roster(parsed, power if isinstance(power, dict) else {}))

    print(f"validate_ra2_data  root={ROOT}  files={len(data_files)}")
    for e in errs:
        print("  FAIL " + e)
    print("RA2_DATA_RESULT: " + ("FAIL" if errs else "PASS"))
    return 1 if errs else 0


def _side_of_building(bid: str, buildings: dict) -> str | None:
    b = buildings.get(bid)
    return b.get("side") if b else None


def check_classic_roster(parsed: dict, power: dict) -> list[str]:
    """faction/side、producer、requires、ra2Armor、warhead 引用完整性（GF-P1-07）。"""
    errs: list[str] = []
    counters = parsed.get("counters.json")
    units = parsed.get("units.json")
    btab = parsed.get("buildings.json")
    if not isinstance(counters, dict) or not isinstance(counters.get(CLASSIC), dict):
        return ["counters.json 缺少 classic_ra2 护甲×弹头矩阵"]
    if not isinstance(units, list) or not isinstance(btab, dict):
        return ["units.json / buildings.json 缺失或格式错误"]
    # 结构：classic_ra2 = { 弹头: { 护甲: 倍率 } }（游戏内 SimpleJson 不支持数组，护甲集合取自各行键）
    warheads = {k: v for k, v in counters[CLASSIC].items()}
    for wh, row in warheads.items():
        if not isinstance(row, dict):
            errs.append(f"弹头 {wh} 必须为对象")
    warheads = {k: v for k, v in warheads.items() if isinstance(v, dict)}
    armors = sorted(next(iter(warheads.values())).keys()) if warheads else []
    if not armors:
        errs.append("classic_ra2 护甲集合为空")
    if not warheads:
        errs.append("classic_ra2 warheads 为空")
    for wh, row in warheads.items():
        if set(row) != set(armors):
            errs.append(f"弹头 {wh} 未覆盖全部护甲（缺 {sorted(set(armors) - set(row))}，多 {sorted(set(row) - set(armors))}）")
        for a, v in row.items():
            if not isinstance(v, (int, float)) or not 0 < v <= 2:
                errs.append(f"弹头 {wh} × {a} 倍率必须在 (0,2]: {v}")

    blist = btab.get("buildings") or []
    buildings = {b.get("id"): b for b in blist}
    power_ids = {b.get("defId") for b in power.get("buildings") or []}
    if set(buildings) != power_ids:
        errs.append(f"buildings.json 与 power.json 建筑集合不一致: 仅建筑={sorted(set(buildings) - power_ids)} 仅电力={sorted(power_ids - set(buildings))}")
    unit_ids = {u.get("id") for u in units}
    dup = unit_ids & set(buildings)
    if dup:
        errs.append(f"units.json 与 buildings.json id 冲突: {sorted(dup)}")

    def check_refs(eid: str, side: str, reqs, producer, kind: str):
        if not isinstance(reqs, list):
            errs.append(f"{eid} requires 必须为数组")
            return
        for group in reqs:
            alts = str(group).split("|")
            for alt in alts:
                if alt not in buildings:
                    errs.append(f"{eid} 前置 {alt} 不在 buildings.json")
                elif side in CLASSIC_SIDES and len(alts) == 1 and _side_of_building(alt, buildings) not in (side, "both"):
                    errs.append(f"{eid}（{side}）前置 {alt} 属于另一阵营")
        if kind == "unit":
            if not producer:
                errs.append(f"{eid} 缺少 producer")
            elif producer not in reqs:
                errs.append(f"{eid} producer {producer} 必须同时列在 requires 中")
            else:
                for alt in producer.split("|"):
                    pb = buildings.get(alt)
                    if not pb or "barracks" not in alt and "war_factory" not in alt:
                        errs.append(f"{eid} producer {alt} 不是兵营/战车工厂")

    for b in blist:
        bid = b.get("id")
        side = b.get("side")
        if side not in CLASSIC_SIDES | {"both"}:
            errs.append(f"建筑 {bid} side 非法: {side}")
        if b.get("faction") != side:
            errs.append(f"建筑 {bid} faction 必须与 side 一致")
        if b.get("ra2Armor") not in armors:
            errs.append(f"建筑 {bid} ra2Armor 非法: {b.get('ra2Armor')}")
        if (b.get("damage") or 0) > 0 and b.get("warhead") not in warheads:
            errs.append(f"建筑 {bid} 有伤害但 warhead 非法: {b.get('warhead')}")
        check_refs(bid, side, b.get("requires") or [], None, "building")

    sides_seen = {s: {"infantry": 0, "vehicle": 0, "worker": 0} for s in CLASSIC_SIDES}
    for u in units:
        if u.get("gameMode") != CLASSIC:
            continue
        uid = u.get("id")
        side = u.get("faction")
        if side not in CLASSIC_SIDES | {"both"}:
            errs.append(f"单位 {uid} faction 非法: {side}")
        if u.get("ra2Armor") not in armors:
            errs.append(f"单位 {uid} ra2Armor 非法: {u.get('ra2Armor')}")
        if (u.get("damage") or 0) > 0 and u.get("warhead") not in warheads:
            errs.append(f"单位 {uid} 有伤害但 warhead 非法: {u.get('warhead')}")
        if (u.get("damage") or 0) == 0 and u.get("warhead"):
            errs.append(f"单位 {uid} 无伤害却声明 warhead")
        if u.get("ability", "") not in ("", "capture", "c4"):
            errs.append(f"单位 {uid} ability 非法: {u.get('ability')}")
        check_refs(uid, side, u.get("requires") or [], u.get("producer"), "unit")
        cat = u.get("category")
        if side in sides_seen and cat in sides_seen[side]:
            sides_seen[side][cat] += 1
    for s, cats in sides_seen.items():
        for cat, n in cats.items():
            if n == 0:
                errs.append(f"{s} 缺少 {cat} 类单位")
    return errs


if __name__ == "__main__":
    sys.exit(main())
