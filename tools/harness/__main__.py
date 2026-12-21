"""Project root: python3 -m tools.harness COMMAND [--run RUN]."""
import argparse
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess as sp
import sys
import tarfile
import tempfile

from . import capture, golden, visual_gate

ROOT = capture.ROOT
REPORTS = ROOT / 'Reports/harness'
STATIC = ('doctor', 'tasks', 'check', 'visual-check', 'golden-check', 'selftest', 'baseline', 'diff')
RUNTIME = ('test', 'build', 'net', 'capture')
ARCHIVE = ROOT / 'Reports/p15/pre.tgz'


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def save(path, data):
    stage = path.with_suffix('.tmp')
    stage.write_text(json.dumps(data, indent=2, ensure_ascii=False) + '\n')
    stage.replace(path)


def manifest():
    tasks = json.loads(Path('harness/tasks.json').read_text())['tasks']
    ids = {t['id']: t for t in tasks}
    require(len(ids) == len(tasks) > 0, 'empty/duplicate task ids')
    resolved = set()
    while len(resolved) < len(tasks):
        batch = {t['id'] for t in tasks if set(t['dependsOn']) <= resolved} - resolved
        require(batch, 'dependency cycle or unknown predecessor')
        resolved |= batch
    for task in tasks:
        if task['status'] == 'completed':
            require(task['evidence'] and all(Path(p).is_file() for p in task['evidence']), task['id'] + ': missing evidence')
    return tasks


def baseline():
    require(sha(ARCHIVE) == ARCHIVE.with_suffix('.sha256').read_text().split()[0], 'archive digest mismatch')
    with tarfile.open(ARCHIVE) as tf:
        return {p.name: hashlib.sha256(tf.extractfile(p).read()).hexdigest() for p in tf if p.isfile()}


def changes(before):
    files = set()
    for prefix in {Path(k).parts[0] for k in before}:
        root = Path(prefix)
        files.update(str(f) for f in ([root] if root.is_file() else root.rglob('*'))
                     if f.is_file() and '__pycache__' not in f.parts)
    return {'added': sorted(files - before.keys()), 'removed': sorted(before.keys() - files),
            'modified': sorted(k for k in files & before.keys() if sha(Path(k)) != before[k])}


def runtime_id():
    return {str(f.relative_to(ROOT)): sha(f) for f in (capture.PLAYER, capture.PLAYER.parent/'GlobalFire_Data/Managed/GlobalFire.dll')}


def execute(folder, name, args):
    log = folder / (name + '.log')
    with log.open('w') as f:
        sp.run(args, stdout=f, stderr=sp.STDOUT, check=True)
    return log.read_text(errors='replace')


def ci(folder, build):
    text = execute(folder, 'ci', ['./ci.sh'] + ([] if build else ['--tests-only']))
    out = Path(re.search(r'^报告目录: (.+)$', text, re.M)[1])
    require(out.parent == ROOT/'Reports', 'unexpected CI path')
    for name in ['SUMMARY.md', 'editmode.xml', 'playmode.xml'] + (['runtime_trace.log'] if build else []):
        shutil.copy2(out/name, folder/name)
    for suite in ('editmode', 'playmode'):
        execute(folder, suite, [sys.executable, 'tools/verify_suite.py', str(folder/(suite+'.xml')), '0'])
    summary = (folder/'SUMMARY.md').read_text()
    require('**PASS**' in summary and (not build or 'GAME_ENDED' in summary), 'CI evidence incomplete')
    return str(out.relative_to(ROOT))


def net(folder):
    results = []
    for mode in ('move', 'mixed'):
        text = execute(folder, mode, [sys.executable, 'tools/net_check.py'] + (['--mixed'] if mode == 'mixed' else []))
        source = Path(re.search(r'^logs: (.+) session=', text, re.M)[1])
        require(source.parent == ROOT/'Reports', 'unexpected net report path')
        for role in ('host', 'client'):
            lines = (source/(role+'.log')).read_text(errors='replace').splitlines()
            facts = [s for s in lines if re.search('WORLD_READY|MOVE_PROBE|MOVE_SNAPSHOT|NET_CMD_APPLIED|NET_HOST_ACCEPT|RpcTest', s)]
            require(facts, 'missing role evidence')
            (folder/(mode+'-'+role+'.log')).write_text('\n'.join(facts)+'\n')
        results.append(re.search(r'^PASS .+$', text, re.M)[0])
    return results


def verify(records):
    build = records.get('build', {})
    require(build.get('ok') and build.get('player') == runtime_id(), 'missing or outdated build')
    require(records.get('net', {}).get('ok'), 'missing network test')
    sizes = {}
    for name, entry in records.items():
        if name.startswith('capture/'):
            _, size, scene = name.split('/')
            sizes.setdefault(size, set()).add(scene)
        elif name not in ('net', 'build'):
            continue
        require(entry['ok'] and entry['player'] == build['player'], name + ': failed or different build')
        check_hashes(entry['hashes'])
    require(any(set(capture.SCENES) <= scenes for scenes in sizes.values()), f'need all {len(capture.SCENES)} scenes at one size')
    return '证据完整；视觉审阅、音效及目标显卡性能需人工确认'


def check_hashes(hashes):
    require(hashes and all(sha(Path(p)) == h for p, h in hashes.items()), 'missing/changed evidence')


def report(run, records):
    lines = ['# GlobalFire · ' + run.name, '', '仅列当前 run；截图通过为采集与日志检查，不代表人工审美验收或目标硬件性能。', '']
    for heading, keys in [('静态 / 工具', STATIC), ('实际运行', RUNTIME), ('证据验证', ('verify',))]:
        lines += ['## ' + heading, '']
        for key in keys:
            rows = [(k,v) for k,v in records.items() if k == key or k.startswith(key + '/')]
            if not rows:
                lines.append(f'- {key}：未测试')
            for name, e in sorted(rows):
                folder = (ROOT / e['folder']).relative_to(run)
                detail = e['detail']
                if isinstance(detail, dict) and 'markers' in detail:
                    detail = ' '.join(detail['markers']) + ' ' + ' '.join(f'[{s["file"]}]({folder}/{s["file"]})' for s in detail['images'])
                lines.append(f'- [{name}]({folder}/result.json) {"PASS" if e["ok"] else "FAIL"}：{detail}')
        lines.append('')
    (run/'REPORT.md').write_text('\n'.join(lines))
    print(run/'REPORT.md')


def perform(cmd, folder, records, args):
    if cmd == 'doctor':
        bins = ['Xvfb','xauth','xvfb-run','xdotool','import','identify','flock','fuser','xdpyinfo',
                os.getenv('UNITY', str(Path.home()/'Unity/2022.3.62f1/Editor/Unity'))]
        missing = [b for b in bins if not shutil.which(b)]
        require(not missing, f'missing: {missing}')
        return '依赖已定位（未启动 Unity）'
    if cmd == 'tasks':
        rows = manifest()
        for t in rows:
            print(t['id'], t['status'], t['owner'], t['title'], t['dependsOn'])
        save(folder/'tasks.json', rows)
        return f'{len(rows)} tasks'
    if cmd == 'check':
        manifest()
        for suite, minimum in [('editmode',111), ('playmode',5)]:
            require(len(set(Path('tools/'+suite+'.baseline').read_text().splitlines())) >= minimum, suite + ' baseline incomplete')
        require(not Path('Assets/Tests/EditMode/ChecksumDiagnosticTests.cs').exists(), 'diagnostic residue')
        execute(folder, 'bash', ['bash','-n','ci.sh'])
        visual_msg = visual_gate.verify_visual_contract(ROOT)
        return '任务依赖、测试基线、CI shell 语法通过；' + visual_msg + '；' + golden.verify_registry(ROOT)
    if cmd == 'visual-check':
        return visual_gate.verify_visual_contract(ROOT)
    if cmd == 'golden-check':
        return golden.verify_registry(ROOT)
    if cmd == 'selftest':
        return ' '.join(execute(folder, 'selftest', [sys.executable,'-B','-m','unittest','tools.harness.test_cli']).splitlines()[-3:])
    if cmd == 'baseline':
        files = baseline()
        save(folder/'files.json', files)
        return f'{len(files)} files / verified pre.tgz'
    if cmd == 'diff':
        diff = changes(baseline())
        save(folder/'diff.json', diff)
        return {k:len(v) for k,v in diff.items()}
    if cmd in ('test','build'):
        return ci(folder, cmd == 'build')
    if cmd == 'net':
        return net(folder)
    if cmd == 'verify':
        return verify(records)
    _, size, scene = cmd.split('/')
    return capture.run(folder/'shots', scene, size, args.timeout)


def main():
    os.chdir(ROOT)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=STATIC + RUNTIME + ('verify','report'))
    parser.add_argument('--run', '--run-id', default=os.getenv('GF_RUN','default'))
    parser.add_argument('--scene', default=','.join(capture.SCENES), help='comma-separated scenes')
    parser.add_argument('--size', default='1280x720', help='comma-separated WxH')
    parser.add_argument('--timeout', type=int, default=120, help='per-scene seconds')
    args = parser.parse_args()
    if not re.fullmatch(r'[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,63}', args.run):
        parser.error('invalid run id')
    run = REPORTS / args.run
    run.mkdir(parents=True, exist_ok=True)
    index = run/'index.json'
    records = json.loads(index.read_text()) if index.is_file() else {}
    if args.command == 'report':
        report(run, records)
        return 0
    commands = [args.command]
    if args.command == 'capture':
        scenes, sizes = args.scene.split(','), args.size.split(',')
        if set(scenes)-set(capture.SCENES) or any(not re.fullmatch(r'\d{3,4}x\d{3,4}', s) for s in sizes):
            parser.error('invalid scene/size')
        commands = [f'capture/{size}/{scene}' for size in sizes for scene in scenes]
    failed = False
    for cmd in commands:
        folder = Path(tempfile.mkdtemp(prefix=cmd.replace('/','-')+'-', dir=run))
        entry = {'folder':str(folder.relative_to(ROOT)), 'time':dt.datetime.now(dt.timezone.utc).isoformat(), 'ok':False}
        if cmd.split('/')[0] in RUNTIME:
            records.pop('verify', None)
        records[cmd] = entry
        entry['detail'] = '未完成'
        save(index, records)
        print(cmd, folder, flush=True)
        try:
            entry['detail'] = perform(cmd, folder, records, args)
            if cmd in ('net','build') or cmd.startswith('capture/'):
                entry['player'] = runtime_id()
            entry['hashes'] = {str(f.relative_to(ROOT)):sha(f) for f in folder.rglob('*') if f.is_file()}
            entry['ok'] = True
        except Exception as exc:
            entry['detail'] = str(exc)
            failed = True
        save(folder/'result.json', entry)
        save(index, records)
        print('PASS' if entry['ok'] else 'FAIL', entry['detail'], flush=True)
    report(run, records)
    return int(failed)


if __name__ == '__main__':
    sys.exit(main())
