#!/usr/bin/env bash
# =============================================================================
#  GlobalFire 自闭环 CI 流水线
#
#  依次执行：数据校验 → 架构门禁 → EditMode 测试 → PlayMode 测试
#           → 三平台构建 → 构建产物实跑 → 汇总报告
#
#  任一环节失败即中止并保留全量日志与证据，退出码非 0。
#
#  用法：
#    ./ci.sh                # 全流程
#    ./ci.sh --fast         # 跳过构建，只跑测试与门禁
#    ./ci.sh --tests-only   # 只跑 EditMode + PlayMode
# =============================================================================

set -uo pipefail

PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
UNITY="${UNITY:-$HOME/Unity/2022.3.62f1/Editor/Unity}"
REPORTS="$PROJECT_DIR/Reports"
OUT="$REPORTS/ci-$(date +%Y%m%d-%H%M%S)"
MODEL="${MODEL:-fast}"

cd "$PROJECT_DIR" || exit 2
mkdir -p "$REPORTS" || exit 2
exec 9>"$REPORTS/ci.lock" || exit 2
flock -n 9 || { echo "CI 占用中"; exit 2; }
# 编译异常可能留下空文件；检查持有者，让 Unity 自行获取其原生锁。
if [[ -e Temp/UnityLockfile ]] && fuser -s Temp/UnityLockfile; then echo "Unity 正占用项目"; exit 2; fi
mkdir "$OUT" || exit 2
if [[ -e Assets/Tests/EditMode/ChecksumDiagnosticTests.cs ]]; then echo "临时诊断仍在工程中"; exit 2; fi

C_RESET='\033[0m'; C_OK='\033[32m'; C_FAIL='\033[31m'; C_INFO='\033[36m'; C_DIM='\033[90m'
pass=0; fail=0; skipped=0
declare -a RESULTS=()

log()  { printf "${C_INFO}▶ %s${C_RESET}\n" "$*"; }
ok()   { printf "${C_OK}  ✔ %s${C_RESET}\n" "$*"; pass=$((pass+1)); RESULTS+=("PASS|$*"); }
bad()  { printf "${C_FAIL}  ✘ %s${C_RESET}\n" "$*"; fail=$((fail+1)); RESULTS+=("FAIL|$*"); }
skip() { printf "${C_DIM}  ○ %s${C_RESET}\n" "$*"; skipped=$((skipped+1)); RESULTS+=("SKIP|$*"); }

# 解析 JUnit XML 的通过/失败数
parse_junit() {
    local xml="$1"
    [ -f "$xml" ] || { echo "0 0"; return; }
    python3 - "$xml" <<'PY' 2>/dev/null || echo "0 0"
import sys, xml.etree.ElementTree as ET
r = ET.parse(sys.argv[1]).getroot()
print(r.get('passed', '0'), r.get('failed', '0'))
PY
}

cleanup_display() {
    [ -n "${XVFB_PID:-}" ] && kill "$XVFB_PID" 2>/dev/null
    # 清理残留的测试玩家进程
    if [[ -n ${PLAYER_PID:-} ]]; then kill "$PLAYER_PID" 2>/dev/null; wait "$PLAYER_PID" 2>/dev/null; fi
    return 0
}
trap cleanup_display EXIT

MODE="full"
for a in "$@"; do
    case "$a" in
        --fast) MODE="fast" ;;
        --tests-only) MODE="tests" ;;
    esac
done

echo "=============================================="
echo " GlobalFire CI  |  模式: $MODE"
echo " 输出目录: $OUT"
echo "=============================================="

[ -x "$UNITY" ] || { echo "找不到 Unity: $UNITY"; exit 2; }

# ---------------------------------------------------------------- 0. 环境准备
# Unity 版权客户端需要正确的 XDG/DBus 会话变量，否则反复重连并抢占端口
export XDG_RUNTIME_DIR="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}"
export DBUS_SESSION_BUS_ADDRESS="${DBUS_SESSION_BUS_ADDRESS:-unix:path=$XDG_RUNTIME_DIR/bus}"
log "准备图形环境（PlayMode 需要 X 显示）"
if [ -z "${DISPLAY:-}" ] || ! xdpyinfo >/dev/null 2>&1; then
    export DISPLAY=:99
    if ! xdpyinfo >/dev/null 2>&1; then
        Xvfb :99 -screen 0 1920x1080x24 -ac +extension GLX +render -noreset \
            > "$OUT/xvfb.log" 2>&1 &
        XVFB_PID=$!
        sleep 2
    fi
fi
if xdpyinfo >/dev/null 2>&1; then
    ok "显示可用 (DISPLAY=$DISPLAY)"
else
    bad "无可用 X 显示，PlayMode 将无法运行"
fi

# ------------------------------------------------------------ 0.5 Fusion IVT 授权
# 自定义 asmdef（GlobalFire）不在 Fusion.Runtime 的硬编码 InternalsVisibleTo
# 名单内，[Rpc] 织入调用 internal 的 CheckInvokeRpc 会在运行时抛 MethodAccessException。
# 这里在任何 Unity 编译/织入前，幂等注入 IVT("GlobalFire")。SDK 重导覆盖 DLL 后自动修复。
log "Fusion InternalsVisibleTo 授权检查"
if "$PROJECT_DIR/tools/ivt/patch_fusion_ivt.sh"; then
    ok "Fusion IVT 就绪"
else
    bad "Fusion IVT 注入失败，Rpc 将无法运行"; exit 1
fi

# ------------------------------------------------------------ 1. 架构门禁
log "架构门禁（judge_mode / Random 白名单 / 写死数值）"
timeout 600 "$UNITY" -batchmode -nographics -quit -projectPath "$PROJECT_DIR" \
    -executeMethod GlobalFire.EditorTools.ArchitectureGate.Run \
    -logFile "$OUT/gate.log" >/dev/null 2>&1
gate_rc=$?
if [[ $gate_rc == 0 ]] && grep -q 'GATE_RESULT: PASS' "$OUT/gate.log"; then
    ok "架构门禁 PASS"
else
    bad "架构门禁 FAIL（详见 $OUT/gate.log）"
    echo "gate exit=$gate_rc"
fi

# ------------------------------------------------- 1.5 golden 基线完整性（静态）
log "golden 基线完整性（已批准锁定图防篡改）"
if python3 -B -m tools.harness.golden check > "$OUT/golden-check.log" 2>&1; then
    ok "golden 基线完整性 PASS"
else
    bad "golden 基线完整性 FAIL（详见 $OUT/golden-check.log）"
fi

# ------------------------------------------------- 1.6 Texture 门禁（静态，纯 Python）
# 首跑基线 2026-12-21：台账参考资产 3 项超体积上限（警告不阻塞）；
# Assets/Art 当前无游戏内纹理。--warn-only 语义同 coverage/perf 软门禁。
log "Texture 门禁（2 的幂 / 透明边缘孔洞 / 体积上限）"
if python3 -B tools/harness/texture_gate.py --warn-only > "$OUT/texture-gate.log" 2>&1; then
    ok "Texture 门禁 PASS（详见 $OUT/texture-gate.log）"
else
    bad "Texture 门禁 FAIL（详见 $OUT/texture-gate.log）"
fi

# ------------------------------------------------- 2. EditMode + 覆盖率（合并单次冷启）
# codecoverage 包：-enableCodeCoverage auto 产出 OpenCover XML；只统计项目
# 程序集（assemblyFilters:+globalfire），避免第三方 DLL 稀释百分比。
# 门禁语义：首跑记录基线到 tools/coverage.baseline；低于基线仅警告，不阻塞。
COV_DIR="$OUT/coverage"
COV_XML="$REPORTS/coverage.json"
log "EditMode 测试与覆盖率采集"
mkdir -p "$COV_DIR"
timeout 900 "$UNITY" -batchmode -nographics -projectPath "$PROJECT_DIR" \
    -runTests -testPlatform EditMode \
    -assemblyNames GlobalFire.Tests.EditMode \
    -testResults "$OUT/editmode.xml" \
    -enableCodeCoverage auto \
    -coverageResultsPath "$COV_DIR" \
    -coverageOptions "assemblyFilters:+globalfire" \
    -logFile "$OUT/editmode.log" >/dev/null 2>&1
test_rc=$?
read -r ep ef <<< "$(parse_junit "$OUT/editmode.xml")"
# XML 为套件结论；timeout 124 / 编辑器关机噪音不单独判红（见 tools/verify_suite.py）
if python3 tools/verify_suite.py "$OUT/editmode.xml" "$test_rc"; then
    ok "EditMode 通过 ($ep 项)"
else
    bad "EditMode 失败 (通过 $ep / 失败 $ef)"
    cp "$OUT/editmode.log" "$OUT/FAILED-editmode.log" 2>/dev/null
fi

COV_SUBDIR="$(find "$COV_DIR" -name '*.xml' -printf '%h\n' 2>/dev/null | head -1)"
if [[ -n "$COV_SUBDIR" ]] && python3 -B tools/ci_gates.py coverage parse "$COV_SUBDIR" "$COV_XML" > "$OUT/coverage-parse.log" 2>&1; then
    cp "$COV_XML" "$OUT/coverage.json"
    if python3 -B tools/ci_gates.py coverage check "$COV_XML" tools/coverage.baseline > "$OUT/coverage-gate.log" 2>&1; then
        rate=$(python3 -c "import json;print(json.load(open('$COV_XML'))['line_rate'])")
        ok "覆盖率 $rate%（软门禁，详见 $OUT/coverage-gate.log）"
    else
        ok "覆盖率已记录（软门禁异常，详见 $OUT/coverage-gate.log）"
    fi
else
    bad "覆盖率采集失败（详见 $OUT/editmode.log）"
fi

# ----------------------------------------------------------------- 3. PlayMode
log "PlayMode 测试（真实场景运行时）"

# EditMode 的 Unity 进程可能尚未释放 HTTP 端口区间，等它完全退出
# 直接探测 38000-38100 端口可用性，比 pgrep 更可靠（timeout 包装进程会残留）
wait_ports() {
    python3 -c '
import socket, sys
for p in range(38000, 38101):
    s = socket.socket()
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    try:
        s.bind(("127.0.0.1", p))
        s.close()
    except OSError:
        sys.exit(1)
sys.exit(0)
'
}

for _ in $(seq 1 40); do
    wait_ports && break
    sleep 1
done
if ! wait_ports; then echo "端口仍占用，保留其他进程，由测试返回码判定"; fi
timeout 900 "$UNITY" -batchmode -projectPath "$PROJECT_DIR" \
    -runTests -testPlatform PlayMode -assemblyNames GlobalFire.Tests.PlayMode \
    -testResults "$OUT/playmode.xml" \
    -logFile "$OUT/playmode.log" >/dev/null 2>&1
test_rc=$?
read -r pp pf <<< "$(parse_junit "$OUT/playmode.xml")"
# 同 EditMode：以 XML 为准，不因 Unity 关机码单独判红
if python3 tools/verify_suite.py "$OUT/playmode.xml" "$test_rc"; then
    ok "PlayMode 通过 ($pp 项)"
else
    bad "PlayMode 失败 (通过 $pp / 失败 $pf)"
    cp "$OUT/playmode.log" "$OUT/FAILED-playmode.log" 2>/dev/null
fi

# ------------------------------------------------- 3.5 性能基准（仅全量模式）
# com.unity.test-framework.performance 的 [Test, Performance] 约定：
# PerfBenchmarks.cs 用 Measure.Method 采样，JUnit XML 的 <output> 中携带
# ##performancetestresult2: JSON。阈值门禁同构于 golden：首跑记录基线到
# tools/perf.baseline，任一基准均值超过基线 (1+15%) 即失败。
PERF_JSON="$REPORTS/perf.json"
if [ "$MODE" != "full" ]; then
    skip "性能基准（--fast/--tests-only 跳过）"
elif ((fail)); then
    skip "性能基准（前置失败）"
else
    log "性能基准（EditMode [Performance] 基准测试）"
    timeout 900 "$UNITY" -batchmode -nographics -projectPath "$PROJECT_DIR" \
        -runTests -testPlatform EditMode \
        -testFilter "GlobalFire.Tests.PerfBenchmarks" \
        -testResults "$OUT/editmode-perf.xml" \
        -logFile "$OUT/editmode-perf.log" >/dev/null 2>&1
    perf_rc=$?
    if python3 -B tools/ci_gates.py perf parse "$OUT/editmode-perf.xml" "$PERF_JSON" > "$OUT/perf-parse.log" 2>&1; then
        cp "$PERF_JSON" "$OUT/perf.json"
        if python3 -B tools/ci_gates.py perf check "$PERF_JSON" tools/perf.baseline --threshold 15 > "$OUT/perf-gate.log" 2>&1; then
            ok "性能基准 PASS（阈值 +15%，详见 $OUT/perf-gate.log）"
        else
            bad "性能基准回归超阈值（详见 $OUT/perf-gate.log）"
        fi
    else
        bad "性能基准采集失败（详见 $OUT/editmode-perf.log）"
    fi
fi

# ----------------------------------------------------- 4/5. 构建 + 实跑（可选）
if [ "$MODE" != "full" ] || ((fail)); then
    skip "三平台构建（测试模式或前置失败）"
    skip "构建产物实跑（测试模式或前置失败）"
else
    log "三平台构建"
    if [[ -d Build ]]; then mv Build "$OUT/previous-build" || exit 2; fi
    timeout 1200 "$UNITY" -batchmode -nographics -quit -projectPath "$PROJECT_DIR" \
        -executeMethod GlobalFire.EditorTools.CiPipeline.BuildAll \
        -logFile "$OUT/build.log" >/dev/null 2>&1
    build_rc=$?
    if [[ $build_rc == 0 ]] && grep -q 'BUILD_RESULT: PASS' "$OUT/build.log"; then
        ok "三平台构建 PASS"
    else
        bad "三平台构建 FAIL（详见 $OUT/build.log）"
    fi

    # 构建产物实跑：验证发货版真的能起来并跑完整局
    log "构建产物实跑（Linux 二进制，验证发货版）"
    BIN="$PROJECT_DIR/Build/Linux/GlobalFire.x86_64"
    TRACE="$(python3 - "$PROJECT_DIR/ProjectSettings/ProjectSettings.asset" <<'PY'
import os, re, sys
txt = open(sys.argv[1], encoding="utf-8", errors="replace").read()
c = re.search(r"^\s*companyName:\s*(.+)$", txt, re.M)
p = re.search(r"^\s*productName:\s*(.+)$", txt, re.M)
company = c.group(1).strip() if c else "DefaultCompany"
product = p.group(1).strip() if p else "GlobalFire"
base = os.environ.get("XDG_CONFIG_HOME") or os.path.join(os.path.expanduser("~"), ".config")
print(os.path.join(base, "unity3d", company, product, "runtime_trace.log"))
PY
)"
    if ((fail == 0)) && [ -x "$BIN" ]; then
        rm -f "$TRACE"
        # 自然终局实跑沿用原创模式契约（信标/时限判胜，120 秒内可结束）；默认的 classic_ra2 只按全歼判胜，
        # 其对局推进由 harness capture 的 normal 场景验证（GF-P1-20）。
        timeout 150 "$BIN" -gfmode globalfire_original -screen-width 800 -screen-height 450 \
            -logFile "$OUT/player.log" >/dev/null 2>&1 &
        PLAYER_PID=$!

        # 轮询等待启动链或对局结束（最多 120 秒）
        deadline=$((SECONDS + 120))
        while [ $SECONDS -lt $deadline ]; do
            if [ -f "$TRACE" ] && grep -q 'GAME_ENDED' "$TRACE" 2>/dev/null; then
                break
            fi
            sleep 2
        done
        kill "$PLAYER_PID" 2>/dev/null
        wait "$PLAYER_PID" 2>/dev/null
        unset PLAYER_PID

        if [ -f "$TRACE" ]; then
            cp "$TRACE" "$OUT/runtime_trace.log"
            if ! grep -q LOGIC_THREAD_ERROR "$TRACE" && grep -q 'WORLD_READY' "$TRACE" && grep -qE 'TICK tick=[0-9]{3,}' "$TRACE"; then
                ticks=$(grep -oE 'tick=[0-9]+' "$TRACE" | tail -1)
                ok "发货版实跑成功（$ticks）"
            else
                bad "发货版实跑异常（启动链不完整）"
            fi
            if grep -q 'GAME_ENDED' "$TRACE"; then
                endline=$(grep 'GAME_ENDED' "$TRACE" | tail -1)
                ok "对局自然结束：$endline"
            else
                bad "未观察到自然终局"
            fi
        else
            bad "发货版未产出 runtime_trace.log"
        fi
    else
        bad "找不到构建产物 $BIN"
    fi

    # golden 画面门禁：当前构建实拍必须与已批准锁定图一致（防画面漂移）
    log "golden 画面门禁（实拍 vs 已批准锁定图）"
    if ((fail == 0)); then
        if python3 -B -m tools.harness.golden verify --run "$(basename "$OUT")" > "$OUT/golden.log" 2>&1; then
            ok "golden 画面门禁 PASS"
        else
            bad "golden 画面门禁 FAIL（画面漂移或锁定图被篡改，详见 $OUT/golden.log）"
        fi
        rm -rf "$OUT/golden" && cp -r "$REPORTS/golden/$(basename "$OUT")" "$OUT/golden" 2>/dev/null
    else
        skip "golden 画面门禁（前置失败）"
    fi
fi

# ------------------------------------------------------------------- 6. 汇总
TOTAL=$((pass + fail + skipped))
{
    echo "# GlobalFire CI 报告"
    echo
    echo "- 时间: $(date '+%Y-%m-%d %H:%M:%S')"
    echo "- 模式: $MODE"
    echo "- 结果: **$([ $fail -eq 0 ] && echo PASS || echo FAIL)**"
    echo "- 统计: 通过 $pass / 失败 $fail / 跳过 $skipped（共 $TOTAL）"
    echo
    echo "| 环节 | 结果 |"
    echo "| :--- | :--- |"
    for r in "${RESULTS[@]:-}"; do
        st="${r%%|*}"; name="${r#*|}"
        icon=$([ "$st" = "PASS" ] && echo "✅" || { [ "$st" = "FAIL" ] && echo "❌" || echo "○"; })
        echo "| $name | $icon $st |"
    done
    echo
    echo "## 性能基线"
    echo
    if [ -f "$OUT/editmode.log" ]; then
        grep 'PERF ' "$OUT/editmode.log" 2>/dev/null \
            | sed -E 's/^\s*PERF ([^|]*?) ?[|]?$/\1/' \
            | sed 's/^/- /' | head -8
    fi
    if [ -f "$OUT/perf.json" ]; then
        echo
        echo "### [Performance] 基准均值（tools/perf.baseline 阈值 +15%）"
        echo
        python3 -c "
import json
for k, v in sorted(json.load(open('$OUT/perf.json')).items()):
    print(f'- {k}: {v} ms')
" 2>/dev/null
    fi
    if [ -f "$OUT/coverage.json" ]; then
        echo
        echo "### 覆盖率（软门禁）"
        echo
        python3 -c "
import json
d = json.load(open('$OUT/coverage.json'))
print(f\"- EditMode line-rate: {d['line_rate']}% ({d['covered_lines']}/{d['analyzable_lines']} 行)\")
" 2>/dev/null
    fi
    echo
    echo "## 测试明细"
    echo
    for f in editmode playmode; do
        x="$OUT/$f.xml"
        if [ -f "$x" ]; then
            read -r p q <<< "$(parse_junit "$x")"
            echo "- $f: 通过 $p / 失败 $q"
        fi
    done
} > "$OUT/SUMMARY.md"

cp "$OUT/SUMMARY.md" "$REPORTS/ci-latest.md" 2>/dev/null
ln -sfn "$(basename "$OUT")" "$REPORTS/ci-latest" 2>/dev/null

echo
echo "=============================================="
cat "$OUT/SUMMARY.md"
echo "=============================================="
echo "报告目录: $OUT"
echo "最新报告: $REPORTS/ci-latest.md"

[ $fail -eq 0 ] && exit 0 || exit 1
