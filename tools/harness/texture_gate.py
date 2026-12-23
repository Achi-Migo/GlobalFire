#!/usr/bin/env python3
"""Texture 门禁：扫描 Assets/Art 与台账登记的图片资产，检查三项规则。

规则配置：harness/texture-policy.json
  ① powerOfTwo        —— 尺寸必须为 2 的幂（可配白名单例外）
  ② alphaEdgeJitter   —— RGBA 透明边缘孔洞抽检（沿用 visual-contract
                         forbidGarbledSmallLabels 精神：透明像素占比 +
                         边缘 alpha 抖动检测，阈值可配置）
  ③ maxSizeBytes      —— 单文件体积上限（可配置）

扫描范围：
  - Assets/Art 下全部 png/jpg/jpeg/tga（.meta 除外）
  - harness/asset-ledger.json 中登记且存在的图片路径（相对仓库根）

用法：
    python3 -B tools/harness/texture_gate.py            # 检查
    python3 -B tools/harness/texture_gate.py --warn-only # 只警告不阻塞（首跑基线用）

退出码：0 = 通过（或 --warn-only 且仅警告）；1 = 存在违规（阻塞模式）。
依赖：Pillow（pip3 install --user --break-system-packages pillow）。
"""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent
POLICY_PATH = ROOT / 'harness' / 'texture-policy.json'
LEDGER_PATH = ROOT / 'harness' / 'asset-ledger.json'
ART_DIR = ROOT / 'Assets' / 'Art'

IMAGE_EXTS = ('.png', '.jpg', '.jpeg', '.tga')
LEDGER_IMAGE_EXTS = ('.png', '.jpg', '.jpeg', '.tga')

# 参考/锚点资产目录：这些不是游戏内纹理（RA2 原版精灵图、风格参考图等），
# 豁免 powerOfTwo 检查（体积与 alpha 检查仍然执行）。
REFERENCE_PREFIXES = ('harness/visual-anchors/',)


def load_policy():
    try:
        policy = json.loads(POLICY_PATH.read_text(encoding='utf-8'))
    except FileNotFoundError:
        print(f'[Texture Gate] 缺少策略文件: {POLICY_PATH.relative_to(ROOT)}', file=sys.stderr)
        sys.exit(2)
    except json.JSONDecodeError as exc:
        print(f'[Texture Gate] 策略 JSON 解析失败: {exc}', file=sys.stderr)
        sys.exit(2)
    return policy


def is_power_of_two(n):
    return n > 0 and (n & (n - 1)) == 0


def scan_files():
    """返回待检查的图片文件列表（相对 ROOT 的 Path）。"""
    files = []
    if ART_DIR.is_dir():
        for p in sorted(ART_DIR.rglob('*')):
            if p.is_file() and p.suffix.lower() in IMAGE_EXTS:
                files.append(p)
    # 台账登记的图片资产（排除已在 Assets/Art 扫描范围内的）
    if LEDGER_PATH.is_file():
        try:
            ledger = json.loads(LEDGER_PATH.read_text(encoding='utf-8'))
        except (json.JSONDecodeError, OSError):
            ledger = []
        if isinstance(ledger, list):
            for entry in ledger:
                if not isinstance(entry, dict):
                    continue
                rel = entry.get('path', '')
                if not rel or Path(rel).suffix.lower() not in LEDGER_IMAGE_EXTS:
                    continue
                p = ROOT / rel
                if p.is_file() and p.suffix.lower() in IMAGE_EXTS:
                    # 去重（避免与 Art 目录重复）
                    if not any(f == p for f in files):
                        files.append(p)
    return files


def check_file(path, policy):
    """对单个图片文件执行三项检查，返回违规列表 [(rule, message)]。"""
    from PIL import Image
    import os

    violations = []
    rel = path.relative_to(ROOT)
    size_bytes = path.stat().st_size

    # ③ 体积上限
    max_bytes = policy.get('maxSizeBytes', 4 * 1024 * 1024)
    if size_bytes > max_bytes:
        violations.append(('maxSizeBytes',
                           f'{rel}: {size_bytes} 字节 > 上限 {max_bytes}'))

    try:
        img = Image.open(path)
        img.load()
    except Exception as exc:
        violations.append(('open', f'{rel}: 无法打开图片 — {exc}'))
        return violations

    w, h = img.size

    # ① 2 的幂（参考资产目录豁免）
    pot_cfg = policy.get('powerOfTwo', {})
    is_reference = str(rel).startswith(REFERENCE_PREFIXES)
    if pot_cfg.get('enabled', True) and not is_reference:
        whitelist = set(pot_cfg.get('whitelist', []))
        if str(rel) not in whitelist and not (is_power_of_two(w) and is_power_of_two(h)):
            violations.append(('powerOfTwo',
                               f'{rel}: 尺寸 {w}x{h} 非 2 的幂'))

    # ② 透明边缘孔洞抽检（RGBA，以及带透明通道的调色板 PNG）
    alpha_cfg = policy.get('alphaEdgeJitter', {})
    if alpha_cfg.get('enabled', False):
        import numpy as np
        if img.mode != 'RGBA':
            img = img.convert('RGBA')
        arr = np.array(img)
        alpha = arr[:, :, 3]
        total = alpha.size
        # 透明像素占比
        transparent_ratio = float((alpha == 0).sum()) / total
        max_transparent = alpha_cfg.get('maxTransparentRatio', 0.5)
        if transparent_ratio > max_transparent:
            violations.append(('alphaEdgeJitter',
                               f'{rel}: 透明像素占比 {transparent_ratio:.2%} > {max_transparent:.0%}'))
        # 边缘 alpha 抖动：检查最外层 1px 边框的 alpha 值方差
        border_alpha = np.concatenate([
            alpha[0, :], alpha[-1, :], alpha[:, 0], alpha[:, -1]
        ])
        jitter_threshold = alpha_cfg.get('edgeAlphaStdDev', 30.0)
        if border_alpha.std() > jitter_threshold:
            violations.append(('alphaEdgeJitter',
                               f'{rel}: 边缘 alpha 标准差 {border_alpha.std():.1f} > {jitter_threshold}'))

    return violations


def main():
    warn_only = '--warn-only' in sys.argv
    policy = load_policy()
    files = scan_files()

    if not files:
        print('[Texture Gate] 未找到待检查图片资产（Assets/Art 与台账均为空或无图片）')
        return 0

    all_violations = []
    for f in files:
        v = check_file(f, policy)
        all_violations.extend(v)

    if not all_violations:
        print(f'[Texture Gate] 全部 {len(files)} 个图片资产通过检查')
        return 0

    # 按规则分组输出
    from collections import defaultdict
    by_rule = defaultdict(list)
    for rule, msg in all_violations:
        by_rule[rule].append(msg)

    print(f'[Texture Gate] 发现 {len(all_violations)} 项违规（共扫描 {len(files)} 个文件）:')
    for rule, msgs in sorted(by_rule.items()):
        print(f'  [{rule}] {len(msgs)} 项:')
        for m in msgs[:20]:  # 每类最多显示 20 条
            print(f'    - {m}')
        if len(msgs) > 20:
            print(f'    ... 及其他 {len(msgs) - 20} 项')

    if warn_only:
        print('[Texture Gate] --warn-only 模式：不阻塞')
        return 0
    return 1


if __name__ == '__main__':
    sys.exit(main())
