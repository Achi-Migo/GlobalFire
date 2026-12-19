#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# patch_fusion_ivt.sh
#
# 给 Photon Fusion 的 Fusion.Runtime.dll 注入 InternalsVisibleTo("GlobalFire")。
#
# 为什么需要：Fusion 的 IL Weaver 给 [Rpc] 方法织入的调用点会访问 Fusion.Runtime
# 内部的 NetworkBehaviourUtils.CheckInvokeRpc（internal）。Fusion.Runtime 仅用
# InternalsVisibleTo 授权了 Fusion 自有程序集（Fusion.Unity / Unity.Fusion.CodeGen
# 等），自定义 asmdef 程序集 "GlobalFire" 不在名单内，运行时 JIT 抛
# MethodAccessException。Unity 2022.3 的 Mono 6.13 不识别 IgnoresAccessChecksTo，
# 因此采用标准 CLR 机制：直接给 Fusion.Runtime.dll 追加一条 IVT。
#
# 特性：幂等（已有授权则跳过）、写临时文件 + 完整性守卫 + 原子替换、失败自动回滚。
# SDK 重新导入/升级覆盖 DLL 后，重跑本脚本即可（CI 会自动调用）。
# ---------------------------------------------------------------------------
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/../.." && pwd)"
FRIEND="GlobalFire"
TARGET="$PROJECT_DIR/Assets/Photon/Fusion/Assemblies/Fusion.Runtime.dll"
BACKUP="$SCRIPT_DIR/backup/Fusion.Runtime.dll.2.1.4.orig"
TOOL_EXE="$SCRIPT_DIR/PatchIvt.exe"

# 定位 Unity 安装与 MonoBleedingEdge（允许 UNITY 环境变量覆盖）
UNITY_BIN="${UNITY:-$HOME/Unity/2022.3.62f1/Editor/Unity}"
EDITOR_DIR="$(dirname "$UNITY_BIN")"                 # .../Editor
MBE="$EDITOR_DIR/Data/MonoBleedingEdge"
MONO="$MBE/bin/mono"; MCS="$MBE/bin/mcs"; MONODIS="$MBE/bin/monodis"
CECIL="$MBE/lib/mono/net_4_x-linux/Mono.Cecil.dll"

log() { printf '[ivt] %s\n' "$*"; }
fail() { printf '[ivt] ERROR: %s\n' "$*" >&2; exit 1; }

[ -f "$TARGET" ] || fail "找不到目标 DLL: $TARGET"
[ -x "$MONO" ] && [ -x "$MCS" ] && [ -x "$MONODIS" ] || fail "Mono 工具链不完整: $MBE"
[ -f "$CECIL" ] || fail "找不到 Mono.Cecil: $CECIL"

# 幂等：原始 Fusion DLL 不含本工程程序集名 "GlobalFire"；注入 IVT 后该字符串
# 进入元数据。用 strings 快速判定（monodis 有大量缺依赖噪音且慢），Cecil 工具
# 内部另有精确 IVT 去重作为双保险，两者都不会产生重复授权。
if strings "$TARGET" 2>/dev/null | grep -qx "$FRIEND"; then
  log "IVT($FRIEND) 已存在，跳过（幂等）"
  exit 0
fi

# 首次运行：备份原始 DLL（若备份不存在）
if [ ! -f "$BACKUP" ]; then
  mkdir -p "$(dirname "$BACKUP")"
  cp "$TARGET" "$BACKUP"
  log "已备份原始 DLL -> $BACKUP"
fi

# 编译 Cecil 工具（仅在 exe 缺失时）
if [ ! -f "$TOOL_EXE" ]; then
  "$MCS" -r:"$CECIL" -out:"$TOOL_EXE" "$SCRIPT_DIR/PatchIvt.cs"
fi

# 依赖搜索路径：ScriptAssemblies(Photon.Realtime 等) + Fusion DLL 目录 + Unity 托管 + mono facades
U_DATA="$EDITOR_DIR/Data"
export IVT_SEARCH_PATH="\
$PROJECT_DIR/Library/ScriptAssemblies:\
$PROJECT_DIR/Assets/Photon/Fusion/Assemblies:\
$U_DATA/Managed/UnityEngine:\
$U_DATA/Managed:\
$MBE/lib/mono/4.7.2-api/Facades:\
$MBE/lib/mono/4.7.2-api"

TMP="$(mktemp /tmp/Fusion.Runtime.patched.XXXXXX.dll)"
trap 'rm -f "$TMP"' EXIT

SRC_SIZE=$(stat -c%s "$TARGET")
log "源 DLL 大小=$SRC_SIZE，开始注入 IVT($FRIEND)"
"$MONO" "$TOOL_EXE" "$TARGET" "$TMP" "$FRIEND"

# ---- 完整性守卫：未全部通过则放弃替换并回滚 ----
TMP_SIZE=$(stat -c%s "$TMP" 2>/dev/null || echo 0)
TYPES=$("$MONODIS" --typedef "$TMP" 2>/dev/null | grep -c 'NetworkBehaviourUtils' || true)
HAS_IVT=$("$MONODIS" --customattr "$TMP" 2>/dev/null | grep -c "InternalsVisibleToAttribute.*\[\"$FRIEND\"\]" || true)

if [ "$TMP_SIZE" -lt 1000000 ] || [ "$TYPES" -lt 1 ] || [ "$HAS_IVT" -lt 1 ]; then
  rm -f "$TMP"
  cp "$BACKUP" "$TARGET"
  fail "守卫失败(size=$TMP_SIZE,types=$TYPES,ivt=$HAS_IVT)，已回滚原始 DLL"
fi

# 原子替换
mv "$TMP" "$TARGET"
log "✅ 注入成功: $(basename "$TARGET") 大小=$(stat -c%s "$TARGET") (IVT 名单已含 $FRIEND)"
