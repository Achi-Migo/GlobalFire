#!/usr/bin/env python3
"""资产许可台账门禁（红线，阻塞式）。

校验 harness/asset-ledger.json：
1. 台账为 JSON 数组，每项含 path/source/license/status/notes 字段；
2. status 枚举仅允许 placeholder|original；
3. 每个登记路径必须在仓库中存在；
4. 禁止未登记（未入台账）的 Assets/Art 下新增二进制资产
   （*.png/jpg/jpeg/zip/tga/psd/fbx/ogg/mp3/wav/ttf/otf 等）。

挂接方式：.githooks/pre-commit 在 check_gates.py 之前调用本脚本，
失败即退出非零，阻塞提交。
"""
import json
import subprocess as sp
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LEDGER = ROOT / 'harness' / 'asset-ledger.json'

REQUIRED_FIELDS = ('path', 'source', 'license', 'status', 'notes')
STATUS_ENUM = ('placeholder', 'original')

# 视为"二进制/媒体资产"的扩展名（Assets/Art 下未登记即红线）
BINARY_EXT = (
    '.png', '.jpg', '.jpeg', '.webp', '.tga', '.psd', '.tif', '.tiff',
    '.bmp', '.exr', '.hdr',
    '.zip', '.rar', '.7z', '.tar', '.gz',
    '.fbx', '.obj', '.blend', '.max',
    '.wav', '.mp3', '.ogg',
    '.ttf', '.otf',
    '.unitypackage', '.asset',
)


def git(args):
    return sp.run(['git'] + args, cwd=ROOT, text=True,
                  stdout=sp.PIPE, stderr=sp.PIPE)


def main():
    errors = []

    if not LEDGER.is_file():
        print(f'[Asset Ledger] 缺少台账文件: {LEDGER.relative_to(ROOT)}', file=sys.stderr)
        return 1

    try:
        ledger = json.loads(LEDGER.read_text(encoding='utf-8'))
    except json.JSONDecodeError as exc:
        print(f'[Asset Ledger] 台账 JSON 解析失败: {exc}', file=sys.stderr)
        return 1

    if not isinstance(ledger, list):
        print('[Asset Ledger] 台账必须是 JSON 数组', file=sys.stderr)
        return 1

    registered = set()
    for idx, entry in enumerate(ledger, 1):
        if not isinstance(entry, dict):
            errors.append(f'第 {idx} 项不是对象')
            continue
        missing = [f for f in REQUIRED_FIELDS if f not in entry]
        if missing:
            errors.append(f'第 {idx} 项缺少字段: {", ".join(missing)}')
            continue
        path = str(entry['path'])
        registered.add(path)
        if entry['status'] not in STATUS_ENUM:
            errors.append(
                f'第 {idx} 项 status 非法 ({entry["status"]})，'
                f'仅允许 {"|".join(STATUS_ENUM)}: {path}')
        if not (ROOT / path).exists():
            errors.append(f'登记路径不存在于仓库: {path}')

    # 红线：Assets/Art 下未登记的二进制资产
    # 同时检查暂存区（本次提交将引入的）与工作区（已存在的）
    art_files = set()
    for args in (['diff', '--cached', '--name-only', '--diff-filter=ACMR', 'Assets/Art'],
                 ['ls-files', '--others', '--exclude-standard', 'Assets/Art'],
                 ['ls-files', 'Assets/Art']):
        p = git(args)
        if p.returncode == 0:
            art_files.update(line for line in p.stdout.splitlines() if line)

    for f in sorted(art_files):
        if not f.lower().endswith(BINARY_EXT):
            continue
        if f not in registered:
            errors.append(
                f'红线：Assets/Art 下存在未登记的二进制资产（请先登记到 '
                f'harness/asset-ledger.json）: {f}')

    if errors:
        print(f'[Asset Ledger] 检查未通过（共 {len(errors)} 项）：', file=sys.stderr)
        for idx, err in enumerate(errors, 1):
            print(f'  {idx}. {err}', file=sys.stderr)
        return 1

    print(f'[Asset Ledger] 台账校验通过 ({len(ledger)} 条登记, '
          f'Assets/Art 无未登记二进制资产)')
    return 0


if __name__ == '__main__':
    sys.exit(main())
