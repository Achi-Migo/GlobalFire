#!/usr/bin/env python3
"""GlobalFire Git hook static gates (pre-commit / pre-push)."""
import argparse
import json
import os
from pathlib import Path
import py_compile
import re
import subprocess as sp
import sys
import tempfile

ROOT = Path(__file__).resolve().parent.parent

SERVER_AUTHORITY_SUFFIXES = (
    'Assets/Scripts/Core/DeterministicRandom.cs',
    'Assets/Scripts/Intel/IntelSystem.cs',
    'Assets/Scripts/Cards/CardSystem.cs',
    'Assets/Scripts/Combat/CombatSystem.cs',
    'Assets/Editor/ArchitectureGate.cs',
)

FORBIDDEN_EXACT_OR_PREFIX = (
    'Library/',
    'Temp/',
    'Obj/',
    'Build/',
    'Builds/',
    'Logs/',
    'Reports/',
    'UserSettings/',
    'Assets/Tests/EditMode/ChecksumDiagnosticTests.cs',
    'tools/ivt/PatchIvt.exe',
)

MAX_FILE_BYTES = 10 * 1024 * 1024  # 10 MiB


def run(args):
    return sp.run(args, cwd=ROOT, text=True, stdout=sp.PIPE, stderr=sp.PIPE)


def git_lines(args):
    p = run(['git'] + args)
    if p.returncode != 0:
        raise RuntimeError(p.stderr.strip() or f'git {" ".join(args)} failed')
    return [line for line in p.stdout.splitlines() if line]


def read_blob(spec):
    p = sp.run(['git', 'cat-file', '-p', spec], cwd=ROOT, stdout=sp.PIPE, stderr=sp.PIPE)
    if p.returncode != 0:
        return None
    return p.stdout


def is_forbidden_path(path):
    norm = path.replace('\\', '/')
    name = Path(norm).name
    if any(norm == p or norm.startswith(p) for p in FORBIDDEN_EXACT_OR_PREFIX):
        return f'禁止入库路径: {norm}'
    if '/__pycache__/' in f'/{norm}/' or name.endswith(('.pyc', '.pyo', '.pyd')):
        return f'禁止入库 Python 编译缓存: {norm}'
    if name == 'photon_appid.txt' or name.endswith('.local.json'):
        return f'禁止入库本地凭据/配置: {norm}'
    if name == '.env' or name.startswith('.env.'):
        return f'禁止入库环境变量文件: {norm}'
    if name.endswith(('.pem', '.key', '.p12', '.pfx')):
        return f'禁止入库私钥/证书文件: {norm}'
    return None


def is_third_party(norm):
    return (
        norm.startswith('Assets/Photon/')
        or norm.startswith('Assets/Plugins/')
        or norm.startswith('Assets/ThirdParty/')
    )


def check_secrets_and_size(paths, ref_prefix):
    errors = []
    for path in paths:
        err = is_forbidden_path(path)
        if err:
            errors.append(err)
            continue
        blob = read_blob(f'{ref_prefix}:{path}')
        if blob is None:
            continue
        if len(blob) > MAX_FILE_BYTES:
            mb = len(blob) / (1024 * 1024)
            errors.append(f'单文件超过 10 MiB 限制 ({mb:.2f} MiB): {path}')
        if b'\x00' in blob[:8192]:
            continue
        text = blob.decode('utf-8', errors='replace')
        if re.search(r'-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY-----', text):
            errors.append(f'检测到私钥内容: {path}')
        if path == 'Assets/Photon/Fusion/Resources/PhotonAppSettings.asset':
            for m in re.finditer(r'^[ \t]*(AppId(?:Realtime|Fusion|Quantum|Chat|Voice|Video)):[ \t]*(\S+)', text, re.M):
                errors.append(f'{path} 中 {m.group(1)} 不得写入真实 AppId')
    return errors


def check_meta_pairing(ref_tree):
    if ref_tree == 'INDEX':
        all_assets = set(git_lines(['ls-files', '--cached', 'Assets']))
    else:
        all_assets = set(git_lines(['ls-tree', '-r', '--name-only', ref_tree, 'Assets']))

    files = {p for p in all_assets if not p.endswith('.meta') and Path(p).name != '.DS_Store'}
    metas = {p for p in all_assets if p.endswith('.meta')}

    dirs = set()
    for f in files:
        cur = Path(f).parent
        while str(cur) not in ('.', 'Assets'):
            dirs.add(cur.as_posix())
            cur = cur.parent

    errors = []
    for item in sorted(files | dirs):
        expected_meta = f'{item}.meta'
        if expected_meta not in metas:
            errors.append(f'缺少 Unity .meta 文件: {expected_meta}')

    for m in sorted(metas):
        target = m[:-5]
        if target not in files and target not in dirs:
            errors.append(f'存在孤立的 Unity .meta 文件: {m}')

    return errors


def check_architecture_and_data(paths, ref_prefix):
    errors = []
    for path in sorted(paths):
        norm = path.replace('\\', '/')
        if norm.startswith('Assets/') and norm.endswith('.cs') and not is_third_party(norm):
            blob = read_blob(f'{ref_prefix}:{norm}')
            if blob is None:
                continue
            text = blob.decode('utf-8', errors='replace')
            if not any(norm.endswith(s) for s in SERVER_AUTHORITY_SUFFIXES):
                if 'Random.Range' in text or 'UnityEngine.Random' in text:
                    errors.append(f'架构红线：客户端/非白名单代码禁止使用 UnityEngine.Random/Random.Range -> {norm}')
            if norm.startswith('Assets/Scripts/') and not (norm.endswith('GameData.cs') or norm.endswith('MapBuilder.cs')):
                for m in re.finditer(r'\b(hp|damage|attackInterval|cost)\s*=\s*[0-9]', text):
                    errors.append(f'架构红线：禁止写死单位数值 ({m.group(0)}) -> {norm}')

        if (norm.startswith('Assets/Data/') or norm.startswith('Assets/Resources/Data/')) and norm.endswith('.json'):
            blob = read_blob(f'{ref_prefix}:{norm}')
            if blob is not None:
                try:
                    json.loads(blob.decode('utf-8'))
                except Exception as exc:
                    errors.append(f'JSON 语法错误 ({norm}): {exc}')

    # Ensure Assets/Data/*.json and Assets/Resources/Data/*.json stay synchronized
    data_dir = ROOT / 'Assets/Data'
    res_dir = ROOT / 'Assets/Resources/Data'
    if data_dir.is_dir() and res_dir.is_dir():
        for df in sorted(data_dir.glob('*.json')):
            rf = res_dir / df.name
            if not rf.is_file():
                errors.append(f'缺少同步数据文件: Assets/Resources/Data/{df.name}')
                continue
            b1 = read_blob(f'{ref_prefix}:Assets/Data/{df.name}')
            b2 = read_blob(f'{ref_prefix}:Assets/Resources/Data/{df.name}')
            if b1 is not None and b2 is None:
                errors.append(f'数据文件未纳入版本库/暂存区: Assets/Resources/Data/{df.name}')
            elif b1 is not None and b2 is not None and b1 != b2:
                errors.append(f'数据文件不同步: Assets/Data/{df.name} 与 Assets/Resources/Data/{df.name}')

    return errors


def check_scripts_syntax(paths, ref_prefix):
    errors = []
    for path in sorted(paths):
        if path.endswith('.py'):
            blob = read_blob(f'{ref_prefix}:{path}')
            if blob is None:
                continue
            with tempfile.NamedTemporaryFile('wb', suffix='.py', delete=False) as tf:
                tf.write(blob)
                tmp = tf.name
            try:
                py_compile.compile(tmp, doraise=True)
            except py_compile.PyCompileError as exc:
                errors.append(f'Python 语法错误 ({path}): {exc.msg}')
            finally:
                os.unlink(tmp)
        elif path.endswith('.sh'):
            blob = read_blob(f'{ref_prefix}:{path}')
            if blob is None:
                continue
            p = sp.run(['bash', '-n'], input=blob, stdout=sp.PIPE, stderr=sp.PIPE)
            if p.returncode != 0:
                errors.append(f'Shell 语法错误 ({path}): {p.stderr.decode(errors="replace").strip()}')
    return errors


def check_harness():
    errors = []
    for cmd in ('check', 'selftest'):
        p = run([sys.executable, '-B', '-m', 'tools.harness', cmd, '--run', 'git-hook'])
        if p.returncode != 0:
            detail = (p.stdout + '\n' + p.stderr).strip()
            errors.append(f'tools.harness {cmd} 失败:\n{detail}')
    return errors


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('mode', choices=('pre-commit', 'pre-push'))
    args = parser.parse_args()

    if args.mode == 'pre-commit':
        staged = git_lines(['diff', '--cached', '--name-only', '--diff-filter=ACMR'])
        ref_prefix = ''
        ref_tree = 'INDEX'
        target_paths = staged
    else:
        target_paths = git_lines(['ls-tree', '-r', '--name-only', 'HEAD'])
        ref_prefix = 'HEAD'
        ref_tree = 'HEAD'

    errors = []
    errors.extend(check_secrets_and_size(target_paths, ref_prefix))
    errors.extend(check_meta_pairing(ref_tree))
    errors.extend(check_architecture_and_data(target_paths, ref_prefix))
    errors.extend(check_scripts_syntax(target_paths, ref_prefix))
    errors.extend(check_harness())

    if errors:
        print(f'[Git Gate:{args.mode}] 检查未通过（共 {len(errors)} 项）：', file=sys.stderr)
        for idx, err in enumerate(errors, 1):
            print(f'  {idx}. {err}', file=sys.stderr)
        return 1

    print(f'[Git Gate:{args.mode}] 静态与架构门禁全部通过 ({len(target_paths)} files checked)')
    return 0


if __name__ == '__main__':
    sys.exit(main())
