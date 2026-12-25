#!/usr/bin/env python3
"""把 HybridCLRData/ServerOutput 上传到部署目标，保证上传顺序对客户端安全。

顺序（客户端可见的原子性靠最后一步）：
  1. Addressables/**   资源 bundle 与 catalog
  2. *.dll             热更代码（密文或明文，视加密配置）
  3. games.json        清单最后传——它一变，客户端才会来拉新的

用法:
    python tools/deploy.py --local <目标目录>              # 本地/挂载目录（CDN 源站、OSS 挂载等）
    python tools/deploy.py --rsync user@host:/cdn/path     # rsync over ssh
    python tools/deploy.py --local <目标目录> --apply      # 真正执行（默认 dry-run，只打印计划）
    python tools/deploy.py --local <目标目录> --apply --prune  # rsync --delete 语义（目标端多余文件一并删）

部署配置（停服开关、密钥来源等）见 Assets/Resources/HotUpdateConfig.asset；
上传前建议跑一遍 Unity 菜单 Game/热更诊断台 的「上线预检」分区。
"""

import argparse
import filecmp
import hashlib
import os
import shutil
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SERVER_OUTPUT = os.path.join(ROOT, "HybridCLRData", "ServerOutput")

# 上传顺序：阶段编号越小越先传；games.json 永远最后
def plan_files():
    """按部署顺序返回 [(phase, 相对路径, 本地绝对路径)]。"""
    plan = []
    addr_root = os.path.join(SERVER_OUTPUT, "Addressables")
    for base, _dirs, files in os.walk(addr_root):
        for name in sorted(files):
            full = os.path.join(base, name)
            plan.append((0, os.path.relpath(full, SERVER_OUTPUT).replace(os.sep, "/"), full))
    for name in sorted(os.listdir(SERVER_OUTPUT)):
        full = os.path.join(SERVER_OUTPUT, name)
        if os.path.isfile(full):
            phase = 2 if name == "games.json" else 1
            plan.append((phase, name, full))
    return sorted(plan)


def human(size):
    for unit in ("B", "KB", "MB", "GB"):
        if size < 1024:
            return f"{size:.1f} {unit}" if unit != "B" else f"{size} B"
        size /= 1024
    return f"{size:.1f} TB"


def deploy_local(dest, apply_changes, prune):
    if not os.path.isdir(dest):
        if apply_changes:
            os.makedirs(dest, exist_ok=True)
        else:
            print(f"[dry-run] 目标目录不存在，将创建: {dest}")

    copied = skipped = 0
    for phase, rel, full in plan_files():
        target = os.path.join(dest, rel)
        same = os.path.isfile(target) and filecmp.cmp(full, target, shallow=False)
        if same:
            skipped += 1
            continue
        size = os.path.getsize(full)
        print(f"  phase{phase}  {rel}  ({human(size)})")
        if not apply_changes:
            copied += 1
            continue
        os.makedirs(os.path.dirname(target), exist_ok=True)
        shutil.copy2(full, target)
        copied += 1

    if prune and apply_changes:
        # 目标端存在、源端没有的文件：除了清单和运维手放的密钥，多出来的都是过期产物。
        # crypto.key 是运维直接放到服务器根目录的（不发版换钥），不是构建产物，绝不能当垃圾删。
        source_files = {rel for _p, rel, _f in plan_files()}
        protected = {"games.json", "crypto.key"}
        for base, _dirs, files in os.walk(dest):
            for name in files:
                rel = os.path.relpath(os.path.join(base, name), dest).replace(os.sep, "/")
                if rel not in source_files and rel not in protected:
                    print(f"  prune    {rel}")
                    os.remove(os.path.join(base, name))

    verb = "已部署" if apply_changes else "待部署(dry-run)"
    print(f"{verb}: 新传 {copied} 个文件，跳过 {skipped} 个未变化的")


def deploy_rsync(dest, apply_changes, prune):
    cmd = ["rsync", "-av", "--partial"]
    if not apply_changes:
        cmd.append("--dry-run")
    if prune:
        cmd.append("--delete")
    # 分三次：资源 → DLL → 清单，保证 games.json 最后出现
    for phase, include in (
        (0, "/Addressables/**"),
        (1, "/*.dll"),
        (2, "/games.json"),
    ):
        run = list(cmd)
        for _p, rel, _f in plan_files():
            if _p != phase:
                run.append(f"--exclude=/{rel}")
        run.append(SERVER_OUTPUT + "/")
        run.append(f"{dest}/")
        print(f"==> rsync 阶段{phase}（{'真实' if apply_changes else 'dry-run'}）")
        result = subprocess.run(run)
        if result.returncode != 0:
            sys.exit(result.returncode)


def verify_local(dest):
    """部署后逐文件 MD5 校验目标端与源端一致（只支持 --local）。"""
    bad = 0
    for _phase, rel, full in plan_files():
        target = os.path.join(dest, rel)
        if not os.path.isfile(target):
            print(f"  ✗ 缺失: {rel}")
            bad += 1
            continue
        with open(full, "rb") as f:
            h1 = hashlib.md5(f.read()).hexdigest()
        with open(target, "rb") as f:
            h2 = hashlib.md5(f.read()).hexdigest()
        if h1 != h2:
            print(f"  ✗ 哈希不一致: {rel}")
            bad += 1
    if bad:
        print(f"校验失败：{bad} 个文件不一致")
        sys.exit(1)
    print(f"校验通过：{len(plan_files())} 个文件与源端逐字节一致")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--local", metavar="DIR", help="本地/挂载目录目标")
    group.add_argument("--rsync", metavar="TARGET", help="rsync 目标（user@host:/path）")
    parser.add_argument("--apply", action="store_true", help="真正执行（默认 dry-run）")
    parser.add_argument("--prune", action="store_true", help="删除目标端源端没有的过期文件（保护 games.json 与 crypto.key）")
    parser.add_argument("--verify", action="store_true", help="部署后逐文件 MD5 校验（仅 --local）")
    args = parser.parse_args()

    if not os.path.isdir(SERVER_OUTPUT):
        print(f"[ERROR] 服务器输出目录不存在: {SERVER_OUTPUT}")
        print("先在 Unity 里执行 HotUpdate/1. Build HotUpdate Package")
        sys.exit(1)

    files = plan_files()
    print(f"源目录: {SERVER_OUTPUT}  共 {len(files)} 个文件")
    print("顺序: Addressables → DLL → games.json（最后，客户端看到清单才会拉新）\n")

    if args.local:
        deploy_local(args.local, args.apply, args.prune)
        if args.apply and args.verify:
            verify_local(args.local)
    else:
        deploy_rsync(args.rsync, args.apply, args.prune)

    if not args.apply:
        print("\n这是 dry-run。加 --apply 真正执行。")
    else:
        print("\n上传完成。记得确认服务器上的 games.json 是最新一份。")


if __name__ == "__main__":
    main()
