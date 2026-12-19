#!/usr/bin/env bash
# 一键本地验证：EditMode 单测 → 热更打包 → 起本地服务器 → PlayMode 冒烟 → 收尾。
#
# 用法：
#   bash tools/ci.sh            # 全流程（PlayMode 冒烟依赖打包产物与本地服务器）
#   bash tools/ci.sh editmode   # 只跑 EditMode
#   bash tools/ci.sh playmode   # 只跑 PlayMode（假定已打包，脚本会自己起/停服务器）
#   bash tools/ci.sh smoke      # 出包冒烟（需已出包且本地热更服务器在跑）
#
# 依赖：
#   - 环境变量 UNITY 指向 Unity 可执行文件，或 PATH 里有 `unity` 包装脚本
#   - python 可用（起本地测试服务器）
#
# 说明：
#   - PlayMode 冒烟会清空本地游戏缓存并从 127.0.0.1:8080 下载，所以必须先打包。
#   - 打包走 EditorTools.HotUpdateBuildEditor.BuildHotUpdatePackage（与菜单「一键打包」同一条路径）。
#   - 服务器在脚本退出时自动杀掉（trap）。
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

MODE="${1:-all}"
PORT="${HOTUPDATE_PORT:-8080}"

UNITY_BIN="${UNITY:-}"
if [[ -z "$UNITY_BIN" ]]; then
  # 优先用 unity 包装脚本（`unity test` / `unity run` 会等子进程结束并透传退出码）；
  # 直接调 Unity.exe 在批处理 -quit 下可能提前返回、结果文件来不及落盘。
  # 兜底从 ProjectVersion.txt 读版本号，去 Unity Hub 的常见安装位置找编辑器本体。
  for candidate in \
    "$(command -v unity 2>/dev/null || true)"; do
    if [[ -n "$candidate" && -x "$candidate" ]]; then UNITY_BIN="$candidate"; break; fi
  done
fi

if [[ -z "$UNITY_BIN" ]]; then
  UNITY_VERSION="$(sed -n 's/^m_EditorVersion: *//p' ProjectSettings/ProjectVersion.txt 2>/dev/null)"
  for hub_dir in \
    "/c/Program Files/Unity/Hub/Editor" \
    "/d/Programs/Unity" \
    "$HOME/Unity/Hub/Editor"; do
    candidate="$hub_dir/$UNITY_VERSION/Editor/Unity.exe"
    if [[ -n "$UNITY_VERSION" && -x "$candidate" ]]; then UNITY_BIN="$candidate"; break; fi
  done
fi

if [[ -z "$UNITY_BIN" ]]; then
  echo "找不到 Unity：设置 UNITY=<Unity.exe 路径>、把 unity 加入 PATH，" \
       "或把编辑器装在 Unity Hub 的默认位置（当前要求版本见 ProjectSettings/ProjectVersion.txt）" >&2
  exit 1
fi

SERVER_PID=""
cleanup() {
  if [[ -n "$SERVER_PID" ]]; then
    kill "$SERVER_PID" 2>/dev/null || true
    wait "$SERVER_PID" 2>/dev/null || true
  fi
}
trap cleanup EXIT

run_unity_test() {
  local mode="$1" filter="${2:-}" out="Logs/ci_${1}.xml"
  local rc=0
  if [[ "$UNITY_BIN" == *Unity.exe ]]; then
    # 没有 unity 包装脚本时退回编辑器原生 CLI（结果同样落在 $out）
    local cli=(-batchmode -nographics -projectPath "$ROOT" -runTests -testPlatform "$mode" -testResults "$out" -logFile "Logs/ci_${mode}.log")
    if [[ -n "$filter" ]]; then cli+=(-testFilter "$filter"); fi
    echo "==> Unity.exe -runTests $mode ${filter:+(filter: $filter)}"
    "$UNITY_BIN" "${cli[@]}" > /dev/null 2>&1 || rc=$?
  else
    local args=(test . --mode "$mode" -o "$out" --no-color)
    if [[ -n "$filter" ]]; then args+=(--filter "$filter"); fi
    echo "==> unity test $mode ${filter:+(filter: $filter)}"
    "$UNITY_BIN" --no-banner "${args[@]}" 2>&1 | tail -20 || rc=$?
  fi
  if [[ ! -f "$out" ]]; then
    echo "✗ $mode 未生成结果文件" >&2
    return 1
  fi
  grep -o 'result="[A-Za-z]*" total="[0-9]*" passed="[0-9]*" failed="[0-9]*"' "$out" | head -1
  grep -q 'failed="0"' "$out" || return 1
  [[ $rc -eq 0 ]] || return 1
}

start_server() {
  echo "==> 起本地热更服务器 127.0.0.1:$PORT"
  # 端口被上次残留的服务器占着时先清掉（Windows 下 bash 的 kill 杀不掉原生进程）
  if command -v netstat >/dev/null 2>&1; then
    local stale
    stale=$(netstat -ano 2>/dev/null | grep -E "[:.]$PORT[[:space:]]+.*LISTENING" | awk '{print $NF}' | head -1)
    if [[ -n "$stale" ]]; then
      echo "    端口 $PORT 被 PID $stale 占用，先结束它"
      taskkill //PID "$stale" //F >/dev/null 2>&1 || kill "$stale" 2>/dev/null || true
      sleep 1
    fi
  fi
  python tools/serve_hotupdate.py "$PORT" >/tmp/hotupdate_server.log 2>&1 &
  SERVER_PID=$!
  # 等端口起来（最多 10s）
  for _ in $(seq 1 20); do
    if python - "$PORT" <<'PY' 2>/dev/null
import socket, sys
s = socket.socket(); s.settimeout(0.3)
try:
    s.connect(("127.0.0.1", int(sys.argv[1]))); sys.exit(0)
except Exception:
    sys.exit(1)
finally:
    s.close()
PY
    then return 0; fi
    sleep 0.5
  done
  echo "✗ 服务器未在 10s 内就绪，见 /tmp/hotupdate_server.log" >&2
  return 1
}

build_hotupdate() {
  echo "==> 打包热更（代码 + Addressables）"
  # `unity run -e` 要求传真正的 Unity.exe（传包装脚本会报「不是 Windows 可执行文件」），
  # 这里优先用编辑器本体；拿不到就直接调 Unity.exe 的 -executeMethod。
  local editor="${UNITY_EDITOR:-}"
  if [[ -z "$editor" ]]; then
    editor="$UNITY_BIN"
    case "$editor" in
      *Unity.exe) ;;                 # 已经是编辑器本体
      *)
        # UNITY_BIN 是包装脚本：按版本号再找一次编辑器本体
        local version hub
        version="$(sed -n 's/^m_EditorVersion: *//p' ProjectSettings/ProjectVersion.txt 2>/dev/null)"
        for hub in \
          "/c/Program Files/Unity/Hub/Editor/$version/Editor/Unity.exe" \
          "/d/Programs/Unity/$version/Editor/Unity.exe" \
          "$HOME/Unity/Hub/Editor/$version/Editor/Unity.exe"; do
          if [[ -x "$hub" ]]; then editor="$hub"; break; fi
        done
        ;;
    esac
  fi
  if [[ -n "$editor" ]]; then
    "$UNITY_BIN" --no-banner run . -e "$editor" --no-tail --timeout 1800 -- \
      -executeMethod EditorTools.HotUpdateBuildEditor.BuildHotUpdatePackage 2>&1 | tail -5
  else
    "$UNITY_BIN" --no-banner -batchmode -quit -projectPath "$ROOT" \
      -executeMethod EditorTools.HotUpdateBuildEditor.BuildHotUpdatePackage 2>&1 | tail -5
  fi
}

case "$MODE" in
  editmode)
    run_unity_test EditMode || exit 1
    ;;
  playmode)
    start_server || exit 1
    run_unity_test PlayMode || exit 1
    ;;
  smoke)
    echo "==> 出包冒烟（--smoke-test，需已出包且本地热更服务器在跑）"
    python tools/player_smoke.py || exit 1
    ;;
  all)
    run_unity_test EditMode || exit 1
    build_hotupdate || exit 1
    start_server || exit 1
    run_unity_test PlayMode || exit 1
    ;;
  *)
    echo "用法: bash tools/ci.sh [editmode|playmode|smoke|all]" >&2
    exit 1
    ;;
esac
echo "✔ 完成 ($MODE)"
