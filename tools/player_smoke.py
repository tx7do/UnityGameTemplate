#!/usr/bin/env python3
"""出包冒烟：启动带 --smoke-test 的 Player，按退出码判定热更链路是否走通。

前置条件：
  1. Unity 菜单 Game/打包当前平台（开发包）  → 产物在 Build/
  2. 本地热更服务器在跑（Unity 菜单 Game/本地热更服务器，或 python tools/serve_hotupdate.py）

判定（由 Main.SmokeTest 写出）：
  退出码 0 = PASS（进入游戏场景）
  退出码 1 = FAIL（启动流程失败：清单/下载/加载/门禁/停服）
  退出码 2 = FAIL（超时 120s 未进入游戏）
  本脚本超时（--timeout 秒）也按 FAIL 处理

用法:
    python tools/player_smoke.py                 # 自动找 Build/ 下最新的 exe
    python tools/player_smoke.py path/to/game.exe
    python tools/player_smoke.py --timeout 180
"""

import argparse
import glob
import os
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILD_DIR = os.path.join(ROOT, "Build")


def find_player():
    exe = glob.glob(os.path.join(BUILD_DIR, "*.exe"))
    if not exe:
        return None
    return max(exe, key=os.path.getmtime)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("player", nargs="?", help="Player 可执行文件路径（缺省自动找 Build/ 下最新的）")
    parser.add_argument("--timeout", type=int, default=240, help="整体超时秒数（默认 240）")
    args = parser.parse_args()

    player = args.player or find_player()
    if not player or not os.path.isfile(player):
        print("[ERROR] Build/ 下没有可执行文件。先执行菜单 Game/打包当前平台（开发包）。")
        sys.exit(3)

    print(f"==> 冒烟: {player}")
    print("    参数: --smoke-test（进入游戏后自退，退出码即结果）")
    started = time.time()
    try:
        proc = subprocess.Popen(
            [player, "--smoke-test"],
            cwd=os.path.dirname(player),
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        code = proc.wait(timeout=args.timeout)
    except subprocess.TimeoutExpired:
        proc.kill()
        print(f"✗ 冒烟超时（>{args.timeout}s）——流程卡住，看 Player 日志定位")
        tail_player_log()
        sys.exit(2)

    elapsed = time.time() - started
    if code == 0:
        print(f"✔ 冒烟通过（{elapsed:.0f}s）")
        sys.exit(0)

    print(f"✗ 冒烟失败（退出码 {code}，{elapsed:.0f}s）")
    print("   1 = 启动流程失败    2 = 120s 未进入游戏。原因见日志：")
    tail_player_log()
    sys.exit(code if code in (1, 2) else 4)


def tail_player_log():
    log = os.path.expandvars(r"%USERPROFILE%\AppData\LocalLow")
    # 公司名/产品名从注册表猜太麻烦，直接找最近修改的 Player.log
    candidates = glob.glob(os.path.join(log, "*", "*", "Player.log"))
    if not candidates:
        return
    latest = max(candidates, key=os.path.getmtime)
    print(f"--- {latest} 末尾 ---")
    with open(latest, "r", encoding="utf-8", errors="replace") as f:
        lines = f.readlines()
    for line in lines[-40:]:
        print("   " + line.rstrip())


if __name__ == "__main__":
    main()
