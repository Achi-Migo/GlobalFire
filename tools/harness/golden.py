"""Golden-image gate: approved real renders are locked by SHA-256 and every new render must match them.

Preview images may only come from a real player render (never concept art). Each approved image is
registered in harness/visual-golden/golden.json with its digest and tolerance; `verify` re-renders the
same scene/size/style from the current build and fails when the render drifts beyond tolerance.

    python3 -m tools.harness.golden check                     # static integrity (no build needed)
    python3 -m tools.harness.golden verify [--only ID,ID]     # render + compare + triptych evidence
    python3 -m tools.harness.golden lock --id ID --from PNG   # promote an approved render to golden
    python3 -m tools.harness.golden list
"""
import argparse
import datetime as dt
import hashlib
import json
import os
import re
import shutil
import subprocess as sp
import sys
from pathlib import Path

from . import capture

ROOT = capture.ROOT
REGISTRY = Path('harness/visual-golden/golden.json')
STAGE_DIR = Path('harness/visual-golden/stage')
REPORTS = ROOT / 'Reports/golden'
MAGICK = shutil.which('magick') or shutil.which('compare')
METRICS = ('SSIM', 'RMSE', 'PHASH')


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def load(root=ROOT):
    path = root / REGISTRY
    require(path.is_file(), f'缺少 golden 注册表: {REGISTRY}')
    data = json.loads(path.read_text(encoding='utf-8'))
    doctrine = data.get('doctrine') or {}
    require(doctrine.get('previewMustBeRealRender') is True,
            'golden 铁律遭破坏: doctrine.previewMustBeRealRender 必须为 true（效果图只能是真实构建实拍）')
    require(doctrine.get('renderer'), 'golden 注册表缺少 doctrine.renderer（基线拍摄环境必须固定）')
    require(data.get('entries'), 'golden 注册表没有任何锁定图')
    return data


def verify_registry(root=ROOT):
    """Static integrity: every locked image exists, matches its digest, and carries sane thresholds."""
    data = load(root)
    errors = []
    seen = set()
    for entry in data['entries']:
        eid = entry.get('id')
        if not eid or eid in seen:
            errors.append(f'golden 条目 id 缺失或重复: {eid!r}')
            continue
        seen.add(eid)
        image = root / (entry.get('path') or '')
        if not image.is_file():
            errors.append(f'{eid}: 锁定图缺失 -> {entry.get("path")}')
        elif sha(image) != entry.get('sha256'):
            errors.append(f'{eid}: 锁定图被篡改 ({entry.get("path")})')
        th = entry.get('thresholds') or {}
        if not (0 < float(th.get('ssimMin', 0)) <= 1) or not (0 < float(th.get('rmseMax', 0)) < 1):
            errors.append(f'{eid}: 阈值非法（需要 0<ssimMin<=1 且 0<rmseMax<1）')
        if not entry.get('approvedBy') or not entry.get('approvedAt'):
            errors.append(f'{eid}: 缺少批准人/批准时间')
        if not re.fullmatch(r'[a-z0-9_-]+', str(entry.get('scene', ''))) or \
                not re.fullmatch(r'\d{3,4}x\d{3,4}', str(entry.get('size', ''))):
            errors.append(f'{eid}: scene/size 非法')
    if errors:
        raise ValueError('golden 基线完整性失败:\n- ' + '\n- '.join(errors))
    return f'golden 基线完整（{len(seen)} 张锁定图，渲染环境 {data["doctrine"]["renderer"]}）'


def metric(a, b, name):
    """Run one ImageMagick comparison metric and return its normalized float value."""
    require(MAGICK, '未找到 ImageMagick（magick/compare），无法执行 golden 比对')
    proc = sp.run([MAGICK, 'compare', '-metric', name, str(a), str(b), 'null:'],
                  capture_output=True, text=True)
    text = ((proc.stderr or '') + (proc.stdout or '')).strip()
    require(text, f'{name} 比对无输出（{a} vs {b}）')
    inside = re.search(r'\(([-0-9.eE+]+)\)', text)
    head = re.match(r'\s*([-0-9.eE+]+)', text)
    value = float(inside.group(1)) if (name == 'RMSE' and inside) else float(head.group(1))
    require(value == value, f'{name} 无法解析: {text!r}')
    return value


def diff_image(golden, actual, out):
    sp.run([MAGICK, 'compare', '-metric', 'RMSE', str(golden), str(actual), str(out)],
           capture_output=True, text=True)
    require(Path(out).is_file(), '差异图生成失败')


def triptych(golden, actual, diff, out):
    args = [MAGICK]
    for image, label in ((golden, 'GOLDEN (approved)'), (actual, 'ACTUAL (this build)'), (diff, 'DIFF')):
        args += ['(', str(image), '-resize', '960x', '-gravity', 'south', '-background', '#000000C0',
                 '-splice', '0x36', '-fill', 'white', '-pointsize', '22', '-annotate', '+0+8', label, ')']
    args += ['+append', str(out)]
    proc = sp.run(args, capture_output=True, text=True)
    require(proc.returncode == 0 and Path(out).is_file(), '三联板生成失败: ' + proc.stderr.strip()[:200])


def resized(source, size, out):
    """Normalize a reference anchor to the render size so metrics compare like with like."""
    sp.run([MAGICK, str(source), '-resize', f'{size}!', str(out)], check=True, capture_output=True, text=True)
    return out


def capture_entry(entry, folder, timeout):
    previous = os.environ.get('GFSTYLE')
    os.environ['GFSTYLE'] = str(entry.get('style', 0))
    try:
        return capture.run(folder, entry['scene'], entry['size'], timeout)
    finally:
        if previous is None:
            os.environ.pop('GFSTYLE', None)
        else:
            os.environ['GFSTYLE'] = previous


def compare_entry(root, entry, folder, timeout):
    if folder.exists():
        shutil.rmtree(folder)
    folder.mkdir(parents=True, exist_ok=True)
    golden = root / entry['path']
    require(sha(golden) == entry['sha256'], f'{entry["id"]}: 锁定图被篡改，拒绝比对')
    capture_entry(entry, folder / 'shots', timeout)
    actual = folder / 'shots' / f'{entry["scene"]}.png'
    require(actual.is_file(), f'{entry["id"]}: 实拍图缺失 {actual}')
    th = entry['thresholds']
    values = {'ssim': metric(golden, actual, 'SSIM'), 'rmse': metric(golden, actual, 'RMSE')}
    diff_image(golden, actual, folder / 'diff.png')
    triptych(golden, actual, folder / 'diff.png', folder / 'triptych.png')
    ok = values['ssim'] >= float(th['ssimMin']) and values['rmse'] <= float(th['rmseMax'])
    result = {'id': entry['id'], 'scene': entry['scene'], 'size': entry['size'], 'style': entry.get('style', 0),
              'stage': entry.get('stage'), 'metrics': values, 'thresholds': th, 'ok': ok,
              'actual': str(actual.relative_to(root)), 'triptych': str((folder / 'triptych.png').relative_to(root)),
              'diff': str((folder / 'diff.png').relative_to(root))}
    anchor = entry.get('referenceAnchor')
    if anchor and (root / anchor).is_file():
        ref = resized(root / anchor, entry['size'].replace('x', 'x'), folder / 'reference.png')
        result['reference'] = {'anchor': anchor,
                               'distance': {name.lower(): metric(ref, actual, name) for name in METRICS}}
    return result


def write_report(run_dir, results):
    lines = ['# Golden 画面门禁 · ' + run_dir.name, '',
             '实拍 = 当前构建真实渲染；GOLDEN = 已批准锁定图；DIFF = 差异热力图。'
             'reference.distance 是与终极目标锚点的距离，仅供收敛参考，不参与判红。', '',
             '| 条目 | 场景/尺寸/风格 | SSIM | RMSE | 阈值 | 结果 |',
             '| :--- | :--- | :--- | :--- | :--- | :--- |']
    for r in results:
        m, th = r['metrics'], r['thresholds']
        lines.append(f'| {r["id"]} | {r["scene"]}/{r["size"]}/style{r["style"]} | {m["ssim"]:.5f} | '
                     f'{m["rmse"]:.5f} | ssim≥{th["ssimMin"]} rmse≤{th["rmseMax"]} | '
                     f'{"PASS" if r["ok"] else "FAIL"} |')
    lines += ['', '## 三联板证据', '']
    for r in results:
        link = os.path.relpath(ROOT / r['triptych'], run_dir)
        lines += [f'### {r["id"]}', '', f'![{r["id"]}]({link})', '']
        if r.get('reference'):
            d = r['reference']['distance']
            lines += [f'与目标锚点 `{r["reference"]["anchor"]}` 的距离：'
                      f'SSIM={d["ssim"]:.5f} RMSE={d["rmse"]:.5f} PHASH={d["phash"]:.2f}', '']
    (run_dir / 'REPORT.md').write_text('\n'.join(lines), encoding='utf-8')
    (run_dir / 'result.json').write_text(json.dumps(results, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')


def verify(only=None, run=None, timeout=120, root=ROOT):
    data = load(root)
    entries = [e for e in data['entries'] if not only or e['id'] in only]
    require(entries, '没有匹配的 golden 条目')
    verify_registry(root)
    run_dir = REPORTS / (run or dt.datetime.now().strftime('verify-%Y%m%d-%H%M%S'))
    run_dir.mkdir(parents=True, exist_ok=True)
    results = []
    for entry in entries:
        print('golden', entry['id'], flush=True)
        results.append(compare_entry(root, entry, run_dir / entry['id'], timeout))
        r = results[-1]
        print(('PASS' if r['ok'] else 'FAIL'), r['id'],
              f'ssim={r["metrics"]["ssim"]:.5f} rmse={r["metrics"]["rmse"]:.5f}', flush=True)
    write_report(run_dir, results)
    print(run_dir / 'REPORT.md')
    failed = [r['id'] for r in results if not r['ok']]
    require(not failed, 'golden 画面门禁失败（画面漂移超阈值）: ' + ', '.join(failed))
    return results


def lock(entry_id, source, scene, size, style, approve_by, stage, ssim_min, rmse_max, anchor=None, note=None,
         root=ROOT):
    require(re.fullmatch(r'[a-z0-9][a-z0-9_-]{1,63}', entry_id), f'非法 id: {entry_id}')
    require(scene in capture.SCENES, f'非法 scene: {scene}')
    require(re.fullmatch(r'\d{3,4}x\d{3,4}', size), f'非法 size: {size}')
    require(approve_by, '必须提供批准人')
    source = Path(source)
    require(source.is_file(), f'源图不存在: {source}')
    target_rel = STAGE_DIR / f'{entry_id}.png'
    target = root / target_rel
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, target)
    path = root / REGISTRY
    data = json.loads(path.read_text(encoding='utf-8')) if path.is_file() else {
        'doctrine': {'previewMustBeRealRender': True,
                     'renderer': 'linux-player-xvfb-llvmpipe',
                     'note': '效果图只能是真实构建实拍；基线与验证必须在同一渲染环境拍摄。'},
        'entries': []}
    entry = {'id': entry_id, 'scene': scene, 'size': size, 'style': int(style),
             'path': str(target_rel), 'sha256': sha(target),
             'thresholds': {'ssimMin': float(ssim_min), 'rmseMax': float(rmse_max)},
             'stage': stage, 'approvedBy': approve_by,
             'approvedAt': dt.datetime.now(dt.timezone.utc).date().isoformat(),
             'lockedBuild': {'player': sha(capture.PLAYER),
                             'dll': sha(capture.PLAYER.parent / 'GlobalFire_Data/Managed/GlobalFire.dll')}}
    if anchor:
        entry['referenceAnchor'] = anchor
    if note:
        entry['note'] = note
    data['entries'] = [e for e in data['entries'] if e.get('id') != entry_id] + [entry]
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
    verify_registry(root)
    return entry


def main(argv=None):
    os.chdir(ROOT)
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest='command', required=True)
    sub.add_parser('check')
    sub.add_parser('list')
    v = sub.add_parser('verify')
    v.add_argument('--only', default='')
    v.add_argument('--run', default='')
    v.add_argument('--timeout', type=int, default=120)
    lk = sub.add_parser('lock')
    lk.add_argument('--id', required=True)
    lk.add_argument('--from', dest='source', required=True)
    lk.add_argument('--scene', required=True)
    lk.add_argument('--size', required=True)
    lk.add_argument('--style', type=int, default=0)
    lk.add_argument('--approve-by', required=True)
    lk.add_argument('--stage', default='stage')
    lk.add_argument('--ssim-min', type=float, required=True)
    lk.add_argument('--rmse-max', type=float, required=True)
    lk.add_argument('--anchor', default=None)
    lk.add_argument('--note', default=None)
    args = parser.parse_args(argv)
    if args.command == 'check':
        print(verify_registry(ROOT))
    elif args.command == 'list':
        for e in load(ROOT)['entries']:
            print(e['id'], e['scene'], e['size'], 'style' + str(e.get('style', 0)), e.get('stage'),
                  e['thresholds'], e['approvedBy'], e['approvedAt'])
    elif args.command == 'lock':
        print(json.dumps(lock(args.id, args.source, args.scene, args.size, args.style, args.approve_by,
                              args.stage, args.ssim_min, args.rmse_max, args.anchor, args.note),
                         indent=2, ensure_ascii=False))
    else:
        verify([s for s in args.only.split(',') if s] or None, args.run or None, args.timeout)
    return 0


if __name__ == '__main__':
    sys.exit(main())
