#!/usr/bin/env python3
"""Run Linux Host/Client E2E. PhotonConfig reads inherited PHOTON_APP_ID
or its persistentDataPath/photon_appid.txt fallback. No credentials in argv.
"""
import argparse
from collections import Counter
import json
import math
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import tempfile
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
PLAYER = ROOT / 'Build/Linux/GlobalFire.x86_64'
APPLIED = re.compile(r'\bNET_CMD_APPLIED\s+applied=(\d+)\s+rejected=(\d+)\s+late=(\d+)\s+tick=(\d+)\b')
INJECTED = re.compile(r'\bNET_INJECT\s+kind=(\w+)\s+action=(delay|drop|reorder|dup)\s+ms=(\d+)\s+seq=(\d+)\b')
# P4 校验和心跳对账：NET_CHECKSUM tick=N value=XXXXXXXX（一致）/
# NET_CHECKSUM_MISMATCH host=XXXXXXXX client=XXXXXXXX tick=N（漂移，必须零出现）
CHECKSUM = re.compile(r'\bNET_CHECKSUM\s+tick=(\d+)\s+value=([0-9A-Fa-f]{8})\b')
CHECKSUM_MISMATCH = re.compile(r'\bNET_CHECKSUM_MISMATCH\s+host=([0-9A-Fa-f]{8})\s+client=([0-9A-Fa-f]{8})\s+tick=(\d+)\b')
STATS = re.compile(r'\[RpcTest\]\s+(Host|Client)\b.*?(?:战斗单位|units)\s*=\s*(\d+)'
                   r'.*?(?:建筑|buildings)\s*=\s*(\d+).*?(?:战术点|tactical(?:Points)?)\s*=\s*(\d+)'
                   r'.*?CastLog\s*=\s*(\d+)', re.I)
READY = re.compile(r'\[Photon\] 已进入对局 mode=Host\b')
LOG_EXCEPTION = re.compile(r'(?:\b(?:[A-Za-z0-9_.]*Exception)\s*:|LOGIC_THREAD_ERROR|Crash!!!)')
DEFAULT_INJECT_SPEC = 'delay_ms=120,jitter_ms=40,reorder_pct=20,seed=20261221'


def parse_inject_spec(spec):
    cfg = {'delay_ms': 0, 'jitter_ms': 0, 'loss_pct': 0, 'reorder_pct': 0, 'dup_pct': 0, 'seed': 20261221}
    if not spec:
        return cfg
    for part in re.split(r'[,;\s]+', spec.strip()):
        if '=' not in part:
            continue
        k, v = part.split('=', 1)
        k = k.strip().lower()
        if k in cfg:
            cfg[k] = int(v.strip())
    return cfg


def collect_checksums(text):
    return {int(m[1]): m[2].upper() for m in CHECKSUM.finditer(text)}


def check_log_exceptions(role, text):
    lines = text.splitlines()
    for idx, line in enumerate(lines):
        if '[RpcTest]' in line:
            continue
        if LOG_EXCEPTION.search(line):
            start = max(0, idx - 1)
            end = min(len(lines), idx + 6)
            context = '\n'.join(lines[start:end])
            raise ValueError(f'{role}: unhandled exception in log:\n{context}')


def check(host, client, mixed, inject_cfg=None):
    """Return (complete, diagnostic) or (complete, diagnostic, meta). Incomplete logs may still be growing."""
    inject_mode = inject_cfg is not None
    effective_mixed = mixed or inject_mode
    expected = 14 if effective_mixed else 10
    counts = {}
    stats = {}
    late_total = {'Host': 0, 'Client': 0}
    late_max = {'Host': 0, 'Client': 0}
    rejected_total = {'Host': 0, 'Client': 0}
    inject_actions = Counter()

    max_late = 0
    if inject_mode:
        delay_budget = max(0, inject_cfg['delay_ms']) + max(0, inject_cfg['jitter_ms'])
        max_late = math.ceil(delay_budget / 100.0) * 2 + 4

    for role, text in [('Host', host), ('Client', client)]:
        check_log_exceptions(role, text)
        ticks = Counter()
        for line in text.splitlines():
            if 'NET_INJECT' in line:
                im = INJECTED.search(line)
                if im:
                    inject_actions[im[2]] += 1
            if 'NET_CMD_APPLIED' in line:
                match = APPLIED.search(line)
                if not match:
                    raise ValueError(f'{role}: malformed NET_CMD_APPLIED')
                applied, rejected, late, tick = map(int, match.groups())
                rejected_total[role] += rejected
                late_total[role] += late
                late_max[role] = max(late_max[role], late)
                if not inject_mode:
                    if rejected or late:
                        raise ValueError(f'{role}: tick={tick} rejected={rejected} late={late}')
                else:
                    if rejected and inject_cfg['dup_pct'] == 0:
                        raise ValueError(f'{role}: tick={tick} unexpected rejected={rejected}')
                    if late_total[role] > max_late:
                        raise ValueError(f'{role}: tick={tick} late={late_total[role]} exceeds budget={max_late}')
                ticks[tick] += applied
            if re.search(r'NET_HOST_ACCEPT\b.*\brejected=[1-9]', line):
                if not inject_mode or inject_cfg['dup_pct'] == 0:
                    raise ValueError(f'{role}: host rejected commands')
            if effective_mixed and '[RpcTest]' in line and not re.search(r'发送|\bsen(?:t|d|ding)\b', line, re.I):
                match = STATS.search(line)
                if match and match[1].lower() == role.lower():
                    stats[role] = tuple(map(int, match.groups()[1:]))
        counts[role] = dict(ticks)
        if not inject_mode and sum(ticks.values()) > expected:
            raise ValueError(f'{role}: too many commands: {ticks}')
        if inject_mode and inject_cfg['dup_pct'] == 0 and sum(ticks.values()) > expected:
            raise ValueError(f'{role}: too many commands: {ticks}')

    if not effective_mixed and re.search(r'MOVE_PROBE\s+FAIL\b', client):
        raise ValueError('Client MOVE_PROBE FAIL')

    # 校验和对账：任何一端出现 NET_CHECKSUM_MISMATCH 即确定性漂移，直接失败
    for role, text in [('Host', host), ('Client', client)]:
        if CHECKSUM_MISMATCH.search(text):
            raise ValueError(f'{role}: world checksum mismatch (determinism drift)')

    host_cs = collect_checksums(host)
    client_cs = collect_checksums(client)
    shared_cs_ticks = sorted(set(host_cs) & set(client_cs))
    for t in shared_cs_ticks:
        if host_cs[t] != client_cs[t]:
            raise ValueError(f'checksum mismatch at tick={t}: host={host_cs[t]} client={client_cs[t]}')

    if inject_mode:
        if len(stats) != 2:
            return False, f'waiting for both RpcTest reports (inject={dict(inject_actions)}): {stats}'
        if sum(inject_actions.values()) == 0:
            raise ValueError('inject mode active but no NET_INJECT events observed')
        expected_after_loss = max(0, expected - inject_actions['drop'])
        if inject_cfg['loss_pct'] == 0 and inject_cfg['dup_pct'] == 0:
            if any(sum(t.values()) != expected for t in counts.values()):
                return False, f'expected {expected} per peer, applied by tick: {counts}'
            if stats['Host'] != (12, 2, 100, 1) or stats['Host'] != stats['Client']:
                raise ValueError(f'RpcTest mismatch under inject: {stats}')
        else:
            if inject_cfg['dup_pct'] == 0 and any(sum(t.values()) != expected_after_loss for t in counts.values()):
                return False, f'expected {expected_after_loss} after drop={inject_actions["drop"]}, got {counts}'
            if stats['Host'] != stats['Client']:
                raise ValueError(f'RpcTest peer mismatch under inject: {stats}')
        if counts['Host'] != counts['Client']:
            raise ValueError(f'tick mismatch under inject: {counts}')
        if not (host_cs or client_cs):
            return False, f'waiting for NET_CHECKSUM observation (host={len(host_cs)} client={len(client_cs)})'
        applied_n = sum(counts['Host'].values())
        observed_cs_ticks = sorted(set(host_cs) | set(client_cs))
        return True, (
            f'applied={applied_n} rejected={rejected_total["Host"]} '
            f'late=({late_total["Host"]},{late_total["Client"]}) '
            f'inject={dict(inject_actions)} ticks={counts["Host"]} '
            f'RpcTest={stats["Host"]} checksumTicks={observed_cs_ticks}'
        )

    if any(sum(t.values()) != expected for t in counts.values()):
        return False, f'expected {expected} per peer, applied by tick: {counts}'
    if counts['Host'] != counts['Client']:
        raise ValueError(f'tick mismatch: {counts}')
    if effective_mixed:
        if len(stats) != 2:
            return False, f'waiting for both RpcTest reports: {stats}'
        if stats['Host'] != (12, 2, 100, 1) or stats['Host'] != stats['Client']:
            raise ValueError(f'RpcTest mismatch: {stats}')
    elif not re.search(r'MOVE_PROBE\s+PASS\b', client):
        return False, 'waiting for Client MOVE_PROBE PASS'
    else:
        measure = re.search(r'MOVE_PROBE offset=([\d.]+) residual=([\d.]+) frames=(\d+) unit=(\d+) tick=(\d+)', client)
        if not measure or float(measure[1]) < 24 or float(measure[2]) > .1 or int(measure[3]) < 3:
            raise ValueError('invalid Transform correction evidence')
        tick = int(measure[5])
        if tick <= max(counts['Host']) or tick % 10 or f'MOVE_SNAPSHOT tick={tick} count=10 owner=1' not in host:
            raise ValueError('no corresponding post-move Host snapshot')
        for text in (host, client):
            if 'WORLD_READY units=20 ' not in text:
                raise ValueError('unexpected starting roster')
    extra = f'RpcTest={stats["Host"]}' if effective_mixed else measure[0]
    return True, f'applied={expected} rejected=0 late=0 ticks={counts["Host"]} {extra}'


def wait_checksum_grace(logs, children, deadline, grace=6.0):
    """movetest PASS 后的短心跳观测窗：等双端跑过 100-tick 心跳点让 NET_CHECKSUM 可观测。

    双端世界在 MOVE_PROBE _done 后仍按 8ms/step 推进，~40 tick≈0.3s 墙钟即过 100。
    捕获到 NET_CHECKSUM 即提前返回；超时不失败（movetest 窗口本短），把已读日志与
    原 PASS 结论带回。返回 (host_text, client_text, reason)。
    """
    host_path, client_path = logs['host'], logs['client']
    base = read_log(host_path), read_log(client_path)
    grace_end = min(time.monotonic() + grace, deadline)
    while time.monotonic() < grace_end:
        for role, child in children.items():
            if child.poll() is not None:
                break
        host_text, client_text = read_log(host_path), read_log(client_path)
        if CHECKSUM.search(host_text) or CHECKSUM.search(client_text):
            return host_text, client_text, base[1] + ' + NET_CHECKSUM observed'
        time.sleep(0.25)
    return read_log(host_path), read_log(client_path), base[1]


def read_log(path):
    try:
        text = path.read_text(encoding='utf-8', errors='replace')
    except FileNotFoundError:
        return ''
    # Ignore any partial final record while Unity is writing it.
    return text.rpartition('\n')[0]


def write_inject_report(reports_dir, inject_spec, inject_cfg, host, client, summary):
    actions = Counter()
    for text in (host, client):
        for m in INJECTED.finditer(text):
            actions[m[2]] += 1
    payload = {
        'spec': inject_spec,
        'config': inject_cfg,
        'actions': dict(actions),
        'host_checksums': collect_checksums(host),
        'client_checksums': collect_checksums(client),
        'summary': summary,
        'timestamp_utc': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()),
    }
    ts = time.strftime('%Y%m%d-%H%M%S')
    out_path = reports_dir / f'net-inject-{ts}.json'
    out_path.write_text(json.dumps(payload, indent=2, sort_keys=True) + '\n', encoding='utf-8')
    return out_path


def run(mixed, timeout, inject_spec=None, inject_report=False):
    if not PLAYER.is_file() or not os.access(PLAYER, os.X_OK):
        raise ValueError(f'missing executable: {PLAYER}')
    inject_cfg = parse_inject_spec(inject_spec) if inject_spec is not None else None
    effective_mixed = mixed or (inject_cfg is not None)
    reports = ROOT / 'Reports'
    reports.mkdir(exist_ok=True)
    prefix = 'net-inject-' if inject_cfg is not None else ('net-mixed-' if mixed else 'net-move-')
    folder = Path(tempfile.mkdtemp(prefix=prefix, dir=reports))
    env = dict(os.environ, DISPLAY=':99', GF_SESSION='gf-' + uuid.uuid4().hex)
    if inject_spec is not None:
        env['GF_NET_INJECT'] = inject_spec
    print(f'logs: {folder} session={env["GF_SESSION"]}', flush=True)
    logs = {role: folder / (role + '.log') for role in ('host', 'client')}
    children = {}

    def start(role):
        args = [str(PLAYER), '-gf' + role, '-gfrpctest' if effective_mixed else '-gfmovetest',
                '-logFile', str(logs[role])]
        children[role] = subprocess.Popen(args, cwd=ROOT, env=env, start_new_session=True,
                                          stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT)

    deadline = time.monotonic() + timeout
    reason = 'waiting for Host to join Photon'
    try:
        start('host')
        while time.monotonic() < deadline:
            for role, child in children.items():
                if child.poll() is not None:
                    raise ValueError(f'{role} exited early: {child.returncode}')
            host = read_log(logs['host'])
            client = read_log(logs['client'])
            if re.search(r'\[Photon\] (?:启动失败|异常|.*AppId.*(?:无效|未配置))', host + '\n' + client):
                raise ValueError('Photon startup failed; inspect role logs')
            if 'client' not in children:
                if READY.search(host):
                    start('client')
                    reason = 'waiting for Client'
            else:
                done, reason = check(host, client, mixed, inject_cfg)
                if done:
                    # movetest 通过后再给一个短心跳观测窗：双端世界在 MOVE_PROBE
                    # _done 后仍按 8ms/step 推进，等双端都跑过 100-tick 心跳点，
                    # 让 NET_CHECKSUM 对账可观测。超时不失败（movetest 窗口本短），
                    # 仅在能捕获时把校验和证据带回报告。
                    if not effective_mixed:
                        host, client, reason = wait_checksum_grace(
                            logs, children, deadline)
                        check_log_exceptions('Host', host)
                        check_log_exceptions('Client', client)
                    if inject_report and inject_cfg is not None:
                        report_path = write_inject_report(reports, inject_spec, inject_cfg, host, client, reason)
                        reason = f'{reason} report={report_path.name}'
                    return reason
            time.sleep(0.25)
        raise TimeoutError(f'{timeout:g}s timeout: {reason}')
    finally:
        for child in children.values():
            if child.poll() is None:
                child.terminate()
        for child in children.values():
            try:
                child.wait(timeout=3)
            except subprocess.TimeoutExpired:
                child.kill()
                child.wait()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mixed', action='store_true', help='run -gfrpctest instead of -gfmovetest')
    parser.add_argument('--inject', nargs='?', const=DEFAULT_INJECT_SPEC, default=None,
                        help='run weak-network condition injection (e.g. "delay_ms=120,jitter_ms=40,reorder_pct=20")')
    parser.add_argument('--inject-report', action='store_true',
                        help='write JSON injection telemetry report under Reports/')
    parser.add_argument('--timeout', type=float, default=120, help='total runtime limit in seconds')
    args = parser.parse_args()
    if not math.isfinite(args.timeout) or args.timeout <= 0:
        parser.error('--timeout must be finite and positive')

    def interrupt(signum, frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, interrupt)
    try:
        print('PASS', run(args.mixed, args.timeout, args.inject, args.inject_report))
        return 0
    except (OSError, ValueError, TimeoutError, KeyboardInterrupt) as exc:
        print('FAIL', str(exc) or 'interrupted', file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
