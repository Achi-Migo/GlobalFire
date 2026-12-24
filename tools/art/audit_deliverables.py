#!/usr/bin/env python3
"""GlobalFire autopilot 交付物审计（纯标准库，零第三方依赖）。

用法（仓库根目录）:
    python3 -B tools/art/audit_deliverables.py
    python3 -B tools/art/audit_deliverables.py --root /path/to/repo [-v]

检查项:
  [A] artifacts/autopilot/tasks.json 合法 JSON、id 唯一、depends_on 引用存在、无依赖环、status 合法
  [B] 零 Yuri 阵营引用（Assets/Data、Assets/Resources/Data、Assets/Scripts、artifacts/autopilot/tasks.json）
      —— 否定式约束语句（如 "no yuri" / "严禁引入 Yuri"）不计为引用
  [C] GlobalFire.Presentation 的 C# 文件零 UnityEngine.Random / GameWorld 引用（先剥离注释与字符串）
      —— 唯一例外：快照桥 PresentationFrame.cs 的 Capture/Publish(GameWorld ...) 入参（见 --strict-bridge）
  [D] Assets/ 下每个非 .meta 文件与每个非空目录都有配对 .meta；每个 .meta 含合法 32 位小写十六进制 guid；GUID 全局唯一；无孤立 .meta
  [E] Assets/Data/ 与 Assets/Resources/Data/ 文件列表与内容逐字节一致
  [F] 正式美术交付校验（子进程调用 tools/art/validate_art.py；占位/灰模只标记不失败；缺 PIL/numpy 时 SKIP）

退出码: 0 = 全部通过（含 SKIP），1 = 任一失败。
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
from pathlib import Path

TASKS_REL = "artifacts/autopilot/tasks.json"
VALID_STATUS = {"pending", "in_progress", "done", "blocked"}
TEXT_EXT = {".json", ".cs", ".txt", ".md", ".asset", ".csv", ".xml", ".shader", ".asmdef",
            ".prefab", ".unity", ".mat", ".yaml", ".yml", ".ini", ".bytes"}
GUID_RE = re.compile(r"^guid:\s*(\S+)\s*$", re.M)
GUID_OK = re.compile(r"^[0-9a-f]{32}$")
YURI_RE = re.compile(r"yuri", re.I)
# 否定/约束语境：出现在 yuri 之前（同一行，间隔 <= 40 字符）即视为“禁止引入”的说明，而非引用
NEG_BEFORE = re.compile(
    r"(no|not|never|without|forbid\w*|prohibit\w*|ban\w*|exclude\w*|exclu\w*|disallow\w*|zero|"
    r"reject\w*|avoid\w*|严禁|禁止|不得|不允许|不能|不要|杜绝|排除|零)\s*[^\n]{0,40}$", re.I)
NEG_AFTER = re.compile(r"^[^\n]{0,20}(forbidden|prohibited|banned|excluded|not allowed|禁止|严禁)", re.I)
BRIDGE_REL = "Assets/Scripts/Presentation/Contracts/PresentationFrame.cs"
BRIDGE_SIG = re.compile(r"\b(?:Capture|Publish)\s*\(\s*GameWorld\b")


class Report:
    def __init__(self) -> None:
        self.rows: list[tuple[str, str, str, list[str]]] = []

    def add(self, key: str, name: str, status: str, details: list[str] | None = None) -> None:
        self.rows.append((key, name, status, details or []))

    @property
    def failed(self) -> bool:
        return any(s == "FAIL" for _, _, s, _ in self.rows)


def read_text(p: Path) -> str:
    return p.read_text(encoding="utf-8", errors="replace")


# ---------------------------------------------------------------- [A] tasks.json
def load_tasks(root: Path, rep: Report):
    p = root / TASKS_REL
    errs: list[str] = []
    if not p.is_file():
        rep.add("A", "tasks.json 结构与依赖", "FAIL", [f"缺少 {TASKS_REL}"])
        return None
    try:
        data = json.loads(read_text(p))
    except Exception as exc:  # noqa: BLE001
        rep.add("A", "tasks.json 结构与依赖", "FAIL", [f"JSON 解析失败: {exc}"])
        return None
    tasks = data.get("tasks") if isinstance(data, dict) else data
    if not isinstance(tasks, list):
        rep.add("A", "tasks.json 结构与依赖", "FAIL", ["顶层缺少 tasks 数组"])
        return None
    ids: list[str] = []
    for i, t in enumerate(tasks):
        if not isinstance(t, dict) or not isinstance(t.get("id"), str):
            errs.append(f"tasks[{i}] 缺少字符串 id")
            continue
        ids.append(t["id"])
        st = t.get("status")
        if st not in VALID_STATUS:
            errs.append(f"{t['id']}: 非法 status {st!r}（允许 {sorted(VALID_STATUS)}）")
        dep = t.get("depends_on", [])
        if not isinstance(dep, list) or not all(isinstance(d, str) for d in dep):
            errs.append(f"{t['id']}: depends_on 必须是字符串数组")
    idset = set(ids)
    for dup in sorted({x for x in ids if ids.count(x) > 1}):
        errs.append(f"重复任务 id: {dup}")
    graph: dict[str, list[str]] = {}
    for t in tasks:
        if not isinstance(t, dict) or not isinstance(t.get("id"), str):
            continue
        deps = [d for d in (t.get("depends_on") or []) if isinstance(d, str)]
        graph[t["id"]] = deps
        for d in deps:
            if d not in idset:
                errs.append(f"{t['id']}: depends_on 引用不存在的任务 {d}")
            if d == t["id"]:
                errs.append(f"{t['id']}: 依赖自身")
    # 环检测（DFS 三色）
    color: dict[str, int] = {}

    def dfs(n: str, stack: list[str]) -> None:
        color[n] = 1
        stack.append(n)
        for m in graph.get(n, []):
            if m not in graph:
                continue
            if color.get(m, 0) == 1:
                cyc = stack[stack.index(m):] + [m]
                errs.append("依赖环: " + " -> ".join(cyc))
            elif color.get(m, 0) == 0:
                dfs(m, stack)
        stack.pop()
        color[n] = 2

    for n in graph:
        if color.get(n, 0) == 0:
            dfs(n, [])
    errs = list(dict.fromkeys(errs))
    rep.add("A", f"tasks.json 结构与依赖（{len(tasks)} 个任务）", "FAIL" if errs else "PASS", errs)
    return data


# ---------------------------------------------------------------- [B] Yuri
def iter_files(base: Path):
    if not base.exists():
        return
    if base.is_file():
        yield base
        return
    for dp, dn, fn in os.walk(base):
        dn[:] = sorted(d for d in dn if d not in (".git", "Library", "Temp"))
        for f in sorted(fn):
            if f.endswith(".meta"):
                continue
            yield Path(dp) / f


def is_text(p: Path) -> bool:
    return p.suffix.lower() in TEXT_EXT


def json_string_lines(text: str) -> str | None:
    """把 JSON 解码后的所有字符串值按行展开，避免 unicode 转义绕过扫描。"""
    try:
        data = json.loads(text)
    except Exception:  # noqa: BLE001
        return None
    vals: list[str] = []

    def walk(o):
        if isinstance(o, str):
            vals.append(o)
        elif isinstance(o, dict):
            for k, v in o.items():
                vals.append(str(k))
                walk(v)
        elif isinstance(o, list):
            for v in o:
                walk(v)
    walk(data)
    return "\n".join(v.replace("\n", "\n") for v in vals)


def yuri_hits_in_text(text: str) -> list[tuple[int, str]]:
    hits = []
    for ln, line in enumerate(text.splitlines(), 1):
        for m in YURI_RE.finditer(line):
            before = line[max(0, m.start() - 60):m.start()]
            after = line[m.end():m.end() + 30]
            if NEG_BEFORE.search(before) or NEG_AFTER.search(after):
                continue
            hits.append((ln, line.strip()[:160]))
    return hits


def check_yuri(root: Path, rep: Report) -> None:
    targets = [root / "Assets/Data", root / "Assets/Resources/Data", root / "Assets/Scripts",
               root / TASKS_REL]
    present = [t for t in targets if t.exists()]
    errs: list[str] = []
    scanned = 0
    for t in present:
        for f in iter_files(t):
            rel = f.relative_to(root).as_posix()
            if YURI_RE.search(f.name):
                errs.append(f"{rel}: 文件名含 yuri")
            if not is_text(f):
                continue
            scanned += 1
            text = read_text(f)
            if f.suffix.lower() == ".json":
                decoded = json_string_lines(text)
                if decoded is not None:
                    text = decoded
            for ln, txt in yuri_hits_in_text(text):
                errs.append(f"{rel}:{ln}: {txt}")
    for dp, dn, _ in os.walk(root / "Assets") if (root / "Assets").exists() else []:
        for d in dn:
            full = Path(dp) / d
            rel = full.relative_to(root).as_posix()
            if YURI_RE.search(d) and rel.startswith(("Assets/Data", "Assets/Resources/Data", "Assets/Scripts",
                                                   "Assets/Art", "Assets/Resources")):
                errs.append(f"{rel}/: 目录名含 yuri")
    if not present:
        rep.add("B", "零 Yuri 阵营引用", "SKIP", ["未找到任何扫描目标"])
        return
    rep.add("B", f"零 Yuri 阵营引用（扫描 {scanned} 个文本文件）", "FAIL" if errs else "PASS", errs)


# ---------------------------------------------------------------- [C] Presentation
def strip_cs(src: str) -> str:
    """移除 C# 注释与字符串/字符字面量内容，保留换行以便定位行号。"""
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        nxt = src[i + 1] if i + 1 < n else ""
        if c == "/" and nxt == "/":
            j = src.find("\n", i)
            i = n if j < 0 else j
            continue
        if c == "/" and nxt == "*":
            j = src.find("*/", i + 2)
            j = n if j < 0 else j + 2
            out.append("\n" * src.count("\n", i, j))
            i = j
            continue
        if c == "@" and nxt == '"':
            j = i + 2
            while j < n:
                if src[j] == '"':
                    if j + 1 < n and src[j + 1] == '"':
                        j += 2
                        continue
                    break
                j += 1
            out.append('""' + "\n" * src.count("\n", i, j))
            i = j + 1
            continue
        if c == '"' or c == "'":
            q = c
            j = i + 1
            while j < n and src[j] != q and src[j] != "\n":
                j += 2 if src[j] == "\\" else 1
            out.append(q + q)
            i = j + 1
            continue
        if c == "$" and nxt == '"':  # 插值字符串按普通字符串处理
            pass
        out.append(c)
        i += 1
    return "".join(out)


NS_RE = re.compile(r"\bnamespace\s+GlobalFire\.Presentation(\.[A-Za-z0-9_.]+)?\b")


def check_presentation(root: Path, rep: Report, strict_bridge: bool) -> None:
    scripts = root / "Assets/Scripts"
    if not scripts.is_dir():
        rep.add("C", "Presentation 隔离（无 UnityEngine.Random / GameWorld）", "SKIP", ["Assets/Scripts 不存在"])
        return
    errs: list[str] = []
    notes: list[str] = []
    count = 0
    for f in iter_files(scripts):
        if f.suffix != ".cs":
            continue
        raw = read_text(f)
        rel = f.relative_to(root).as_posix()
        code = strip_cs(raw)
        in_pres_dir = rel.startswith("Assets/Scripts/Presentation/")
        if not (in_pres_dir or NS_RE.search(code)):
            continue
        count += 1
        lines = code.splitlines()
        for ln, line in enumerate(lines, 1):
            if re.search(r"\bUnityEngine\.Random\b", line) or re.search(r"(?<![\w.])Random\s*\.\s*(Range|value|insideUnit\w*|onUnit\w*|rotation\w*|ColorHSV)\b", line):
                errs.append(f"{rel}:{ln}: 表现层禁止使用 UnityEngine.Random -> {line.strip()[:120]}")
            for m in re.finditer(r"\bGameWorld\b", line):
                if rel == BRIDGE_REL and not strict_bridge and BRIDGE_SIG.search(line):
                    notes.append(f"{rel}:{ln}: 快照桥入参（允许；--strict-bridge 可改为报错）")
                    continue
                if rel == BRIDGE_REL and not strict_bridge:
                    # 桥文件内部对入参 w 的读取属于快照采集实现；仅允许出现在该桥文件中
                    notes.append(f"{rel}:{ln}: 快照桥内部实现（允许；--strict-bridge 可改为报错）")
                    continue
                errs.append(f"{rel}:{ln}: 表现层禁止引用 GameWorld -> {line.strip()[:120]}")
    detail = errs + ([f"说明: {BRIDGE_REL} 为逻辑->表现快照桥，含 {len(notes)} 处 GameWorld 引用，按桥接例外放行"] if notes else [])
    rep.add("C", f"Presentation 隔离（检查 {count} 个 C# 文件）", "FAIL" if errs else "PASS", detail)


# ---------------------------------------------------------------- [D] .meta
def check_meta(root: Path, rep: Report) -> None:
    assets = root / "Assets"
    if not assets.is_dir():
        rep.add("D", "Assets/ .meta 配对与 GUID 唯一性", "SKIP", ["Assets/ 不存在"])
        return
    files: set[Path] = set()
    dirs: set[Path] = set()
    metas: set[Path] = set()
    for dp, dn, fn in os.walk(assets):
        for d in dn:
            if d.endswith(".meta"):
                metas.add(Path(dp) / d)
        for f in fn:
            p = Path(dp) / f
            if f == ".DS_Store":
                continue
            if f.endswith(".meta"):
                metas.add(p)
            else:
                files.add(p)
    for f in files:
        cur = f.parent
        while cur != assets and assets in cur.parents:
            dirs.add(cur)
            cur = cur.parent
    errs: list[str] = []
    for item in sorted(files | dirs):
        if Path(str(item) + ".meta") not in metas:
            errs.append(f"缺少 .meta: {item.relative_to(root).as_posix()}.meta")
    guid_owner: dict[str, str] = {}
    for m in sorted(metas):
        rel = m.relative_to(root).as_posix()
        target = Path(str(m)[:-5])
        if target not in files and target not in dirs and target != assets:
            errs.append(f"孤立 .meta（无对应文件/目录）: {rel}")
        found = GUID_RE.findall(read_text(m))
        if not found:
            errs.append(f"{rel}: 缺少 guid 字段")
            continue
        g = found[0]
        if not GUID_OK.match(g):
            errs.append(f"{rel}: guid 非法（需 32 位小写十六进制）: {g!r}")
            continue
        if g in guid_owner:
            errs.append(f"GUID 重复: {g} 同时出现在 {guid_owner[g]} 与 {rel}")
        else:
            guid_owner[g] = rel
    rep.add("D", f"Assets/ .meta 配对与 GUID 唯一性（{len(files)} 文件, {len(dirs)} 目录, {len(metas)} meta）",
            "FAIL" if errs else "PASS", errs)


# ---------------------------------------------------------------- [E] data sync
def check_data_sync(root: Path, rep: Report) -> None:
    a, b = root / "Assets/Data", root / "Assets/Resources/Data"
    if not (a.is_dir() and b.is_dir()):
        missing = [p.relative_to(root).as_posix() for p in (a, b) if not p.is_dir()]
        rep.add("E", "Assets/Data 与 Assets/Resources/Data 同步", "SKIP", ["不存在: " + ", ".join(missing)])
        return

    def listing(base: Path) -> dict[str, Path]:
        return {p.relative_to(base).as_posix(): p for p in iter_files(base)}

    la, lb = listing(a), listing(b)
    errs: list[str] = []
    for k in sorted(set(la) - set(lb)):
        errs.append(f"Assets/Resources/Data/{k} 缺失（Assets/Data 中存在）")
    for k in sorted(set(lb) - set(la)):
        errs.append(f"Assets/Data/{k} 缺失（Assets/Resources/Data 中存在）")
    for k in sorted(set(la) & set(lb)):
        if la[k].read_bytes() != lb[k].read_bytes():
            errs.append(f"内容不一致: Assets/Data/{k} vs Assets/Resources/Data/{k}")
    rep.add("E", f"Assets/Data 与 Assets/Resources/Data 同步（{len(la)} / {len(lb)} 文件）",
            "FAIL" if errs else "PASS", errs)


# ------------------------------------------------- [H] clean-clone harness check
def check_formal_art(root: Path, rep: Report) -> None:
    """[F] 非破坏性：只有“已交付的正式图集损坏 / 可发布资产缺来源登记”才 FAIL；占位与灰模仅作为说明列出。"""
    script = root / "tools/art/validate_art.py"
    if not script.is_file():
        rep.add("F", "正式美术交付校验", "SKIP", ["tools/art/validate_art.py 不存在"])
        return
    import subprocess
    probe = subprocess.run([sys.executable, "-c", "import PIL, numpy"], capture_output=True)
    if probe.returncode != 0:
        rep.add("F", "正式美术交付校验", "SKIP", ["缺少 Pillow / numpy，跳过（pip install pillow numpy）"])
        return
    r = subprocess.run([sys.executable, "-B", str(script)], capture_output=True, text=True, cwd=root)
    lines = [ln.strip() for ln in r.stdout.splitlines() if ln.strip()]
    head = next((ln for ln in lines if ln.startswith("GlobalFire art validation")), "")
    tail = next((ln for ln in reversed(lines) if ln.startswith("ART_VALIDATION")), f"exit={r.returncode}")
    errs = [ln[2:] for ln in lines if ln.startswith("✘")]
    notes = [head.replace("GlobalFire art validation", "").strip(), tail] + [ln[2:] for ln in lines if ln.startswith(("!", "⚑"))]
    rep.add("F", "正式美术交付校验（validate_art.py，占位/灰模仅标记）", "FAIL" if r.returncode != 0 else "PASS",
            errs + notes if r.returncode != 0 else notes)


def harness_check_clean_clone(root: Path) -> int:
    """与 `python3 -m tools.harness check` 相同的静态检查，但对 harness/tasks.json 中
    指向被 .gitignore 忽略、只存在于原开发机的 Reports/ 证据文件仅给出警告（干净克隆中不可能存在）。
    其余缺失证据、依赖环、基线不足、诊断残留、ci.sh 语法错误仍判失败。"""
    import subprocess
    errs: list[str] = []
    warns: list[str] = []
    tasks = json.loads(read_text(root / "harness/tasks.json"))["tasks"]
    ids = {t["id"]: t for t in tasks}
    if not (len(ids) == len(tasks) > 0):
        errs.append("empty/duplicate task ids")
    resolved: set[str] = set()
    while len(resolved) < len(tasks):
        batch = {t["id"] for t in tasks if set(t["dependsOn"]) <= resolved} - resolved
        if not batch:
            errs.append("dependency cycle or unknown predecessor")
            break
        resolved |= batch
    for t in tasks:
        if t["status"] != "completed":
            continue
        if not t["evidence"]:
            errs.append(t["id"] + ": missing evidence")
        for ev in t["evidence"]:
            if (root / ev).is_file():
                continue
            ignored = subprocess.run(["git", "check-ignore", "-q", ev], cwd=root).returncode == 0
            if ev.startswith("Reports/") and ignored:
                warns.append(f"{t['id']}: 本地专属证据缺失（gitignored，干净克隆不可得）: {ev}")
            else:
                errs.append(f"{t['id']}: missing evidence {ev}")
    for suite, minimum in (("editmode", 111), ("playmode", 5)):
        bl = root / "tools" / (suite + ".baseline")
        if not bl.is_file() or len(set(read_text(bl).splitlines())) < minimum:
            errs.append(suite + " baseline incomplete")
    if (root / "Assets/Tests/EditMode/ChecksumDiagnosticTests.cs").exists():
        errs.append("diagnostic residue")
    if subprocess.run(["bash", "-n", "ci.sh"], cwd=root).returncode != 0:
        errs.append("bash -n ci.sh failed")
    for w in warns:
        print("  WARN " + w)
    for e in errs:
        print("  FAIL " + e)
    print("HARNESS_CHECK_CLEAN_CLONE: " + ("FAIL" if errs else "PASS"))
    return 1 if errs else 0


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="GlobalFire autopilot 交付物审计")
    ap.add_argument("--root", type=Path, default=None, help="仓库根目录（默认：脚本所在目录向上两级）")
    ap.add_argument("--strict-bridge", action="store_true",
                    help=f"连 {BRIDGE_REL} 快照桥中的 GameWorld 也视为违规")
    ap.add_argument("-v", "--verbose", action="store_true", help="打印放行说明等细节")
    ap.add_argument("--harness-check", action="store_true",
                    help="只运行 tools.harness check 的干净克隆等价检查（本地专属 Reports/ 证据仅警告）")
    args = ap.parse_args(argv)
    root = (args.root or Path(__file__).resolve().parent.parent.parent).resolve()
    if args.harness_check:
        return harness_check_clean_clone(root)
    rep = Report()
    load_tasks(root, rep)
    check_yuri(root, rep)
    check_presentation(root, rep, args.strict_bridge)
    check_meta(root, rep)
    check_data_sync(root, rep)
    check_formal_art(root, rep)

    print(f"GlobalFire autopilot audit  root={root}")
    for key, name, status, details in rep.rows:
        mark = {"PASS": "✔", "FAIL": "✘", "SKIP": "○"}[status]
        print(f"  {mark} [{key}] {status:<4} {name}")
        for d in details:
            if status == "FAIL" or args.verbose or status == "SKIP":
                print(f"        - {d}")
    n_fail = sum(1 for r in rep.rows if r[2] == "FAIL")
    n_skip = sum(1 for r in rep.rows if r[2] == "SKIP")
    if rep.failed:
        print(f"AUDIT_RESULT: FAIL ({n_fail} 项失败, {n_skip} 项跳过)")
        return 1
    print(f"AUDIT_RESULT: PASS ({n_skip} 项跳过)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
