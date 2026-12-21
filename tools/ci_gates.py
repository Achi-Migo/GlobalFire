#!/usr/bin/env python3
"""CI 覆盖率与性能基准的采集/解析/门禁工具。

覆盖率（软门禁，仅 EditMode）：
    python3 -B tools/coverage_gate.py parse   <coverage_xml_dir> <out_json>
        解析 codecoverage 包（OpenCover 格式）的 *.xml，汇总 line-rate，
        写 {line_rate, files, covered_lines, analyzable_lines} JSON。
    python3 -B tools/coverage_gate.py check    <coverage_json> <baseline_file>
        软门禁：首跑（无基线文件）记录基线并返回 0；低于基线仅打印警告，
        永远不阻塞（退出码恒为 0，除非用法错误）。

性能基准（硬门禁，阈值同构于 golden）：
    python3 -B tools/perf_gate.py parse       <junit_xml> <out_json>
        从 EditMode JUnit XML 的 <output> 中提取 ##performancetestresult2:
        JSON（com.unity.test-framework.performance 约定），汇总每个
        SampleGroup 的 mean，写 {group: mean_ms} JSON。
    python3 -B tools/perf_gate.py check       <perf_json> <baseline_file> [--threshold 15]
        首跑记录基线；任一基准均值超过基线 (1+threshold/100) 倍即失败。
"""
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

PERF_MARKER = "##performancetestresult2:"
COV_TAG_RE = re.compile(r"<CoverageSession\b", re.IGNORECASE)


# ---------------------------------------------------------------- coverage

def parse_coverage(xml_dir: Path, out_json: Path) -> int:
    """汇总 codecoverage（OpenCover 格式）结果。

    每次运行会产生两个文件：`*_0000.xml`（FullEmpty 基线，全部可分析行、
    零覆盖）与 `*_0001.xml`（实际命中）。总覆盖率以 FullEmpty 的
    numSequencePoints 为分母、命中文件的 visitedSequencePoints 为分子，
    否则空报告会稀释百分比。
    """
    files = sorted(xml_dir.glob("*.xml"))
    if not files:
        sys.exit(f"coverage: no XML under {xml_dir}")
    full_empty_lines = 0
    total_covered = 0
    used = 0
    for f in files:
        try:
            text = f.read_text(errors="replace")
        except OSError:
            continue
        if not COV_TAG_RE.search(text[:2048]):
            continue
        root = ET.fromstring(text)
        summary = root.find("Summary")
        if summary is None:
            continue
        try:
            lines = int(float(summary.get("numSequencePoints", "0") or 0))
            covered = int(float(summary.get("visitedSequencePoints", "0") or 0))
        except ValueError:
            continue
        if covered == 0 and lines > 0:
            # FullEmpty 基线报告：只作分母
            full_empty_lines = max(full_empty_lines, lines)
            continue
        total_covered += covered
        used += 1
    total_analyzable = max(full_empty_lines, total_covered)
    if used == 0:
        sys.exit(f"coverage: no CoverageSession XML under {xml_dir}")
    rate = (total_covered / total_analyzable * 100.0) if total_analyzable else 0.0
    result = {
        "line_rate": round(rate, 2),
        "files": used,
        "covered_lines": total_covered,
        "analyzable_lines": total_analyzable,
    }
    out_json.parent.mkdir(parents=True, exist_ok=True)
    out_json.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n")
    print(f"coverage: line_rate={result['line_rate']}% "
          f"({total_covered}/{total_analyzable} lines, {used} files)")
    return 0


def check_coverage(cov_json: Path, baseline_file: Path) -> int:
    """软门禁：永不阻塞。首跑写基线；低于基线仅警告。"""
    data = json.loads(cov_json.read_text())
    rate = float(data["line_rate"])
    if not baseline_file.exists():
        baseline_file.parent.mkdir(parents=True, exist_ok=True)
        baseline_file.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n")
        print(f"coverage: baseline recorded -> {baseline_file} (line_rate={rate}%)")
        return 0
    base = json.loads(baseline_file.read_text())
    base_rate = float(base.get("line_rate", 0.0))
    if rate < base_rate:
        print(f"coverage: WARNING line_rate {rate}% below baseline {base_rate}% "
              f"(soft gate, non-blocking)")
    else:
        print(f"coverage: line_rate {rate}% >= baseline {base_rate}%")
    return 0


# -------------------------------------------------------------------- perf

def parse_perf(junit_xml: Path, out_json: Path) -> int:
    if not junit_xml.is_file():
        sys.exit(f"perf: missing {junit_xml}")
    root = ET.parse(junit_xml).getroot()
    means = {}
    for case in root.iter("test-case"):
        output = case.findtext("output") or ""
        for line in output.splitlines():
            idx = line.find(PERF_MARKER)
            if idx < 0:
                continue
            try:
                payload = json.loads(line[idx + len(PERF_MARKER):].strip())
            except json.JSONDecodeError:
                continue
            for group in payload.get("SampleGroups", []):
                samples = group.get("Samples") or []
                if not samples:
                    continue
                mean = sum(samples) / len(samples)
                means[group["Name"]] = round(mean, 6)
    if not means:
        sys.exit(f"perf: no {PERF_MARKER} samples in {junit_xml}")
    out_json.parent.mkdir(parents=True, exist_ok=True)
    out_json.write_text(json.dumps(means, indent=2, ensure_ascii=False) + "\n")
    for name, mean in sorted(means.items()):
        print(f"perf: {name} mean={mean}ms")
    return 0


def check_perf(perf_json: Path, baseline_file: Path, threshold_pct: float) -> int:
    """硬门禁：首跑记录基线；超过基线 (1+threshold) 倍即失败。"""
    data = json.loads(perf_json.read_text())
    if not baseline_file.exists():
        baseline_file.parent.mkdir(parents=True, exist_ok=True)
        baseline_file.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n")
        print(f"perf: baseline recorded -> {baseline_file}")
        return 0
    base = json.loads(baseline_file.read_text())
    limit = 1.0 + threshold_pct / 100.0
    failed = False
    for name, mean in sorted(data.items()):
        base_mean = base.get(name)
        if base_mean is None:
            print(f"perf: new benchmark {name} mean={mean}ms (no baseline, recorded next run)")
            continue
        if mean > base_mean * limit:
            print(f"perf: FAIL {name} mean={mean}ms > baseline {base_mean}ms "
                  f"x{limit:.2f} (+{threshold_pct}%)")
            failed = True
        else:
            print(f"perf: {name} mean={mean}ms <= baseline {base_mean}ms x{limit:.2f}")
    return 1 if failed else 0


def main(argv):
    if len(argv) < 3:
        sys.exit(__doc__)
    tool, cmd = argv[1], argv[2]
    if tool == "coverage":
        if cmd == "parse":
            return parse_coverage(Path(argv[3]), Path(argv[4]))
        if cmd == "check":
            return check_coverage(Path(argv[3]), Path(argv[4]))
    if tool == "perf":
        if cmd == "parse":
            return parse_perf(Path(argv[3]), Path(argv[4]))
        if cmd == "check":
            threshold = 15.0
            rest = argv[5:]
            if rest and rest[0] == "--threshold":
                threshold = float(rest[1])
                rest = rest[2:]
            if rest:
                return check_perf(Path(argv[3]), Path(rest[0]), threshold)
            return check_perf(Path(argv[3]), Path(argv[4]), threshold)
    sys.exit(__doc__)


if __name__ == "__main__":
    sys.exit(main(sys.argv))
