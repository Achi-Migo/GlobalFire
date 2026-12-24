"""Each scene runs in an isolated Xvfb display with its own Linux player."""
import json
import re
import subprocess as sp
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PLAYER = ROOT / 'Build/Linux/GlobalFire.x86_64'
SCENES = ('base', 'move', 'center', 'production', 'end', 'perf', 'normal', 'input', 'slice',
          'legacy-input', 'legacy-end', 'legacy-normal', 'showcase')
# showcase: classic_ra2 formal-art proof (the six style masters at the map centre) used as the art golden scene.
# input / end / normal run in the default classic_ra2 mode; their original-mode contracts are kept as
# legacy-* scenes that launch the player with -gfmode globalfire_original.
LEGACY_PREFIX = 'legacy-'
LEGACY_MODE = 'globalfire_original'
# classic_ra2 normal match: both skirmish AIs field >= 2 mobile units again after deploying the MCV
# (refinery harvester + produced units), i.e. deploy -> power -> refinery -> production actually runs.
CLASSIC_PROGRESS = r'TICK tick=\d+ t=\S+ alive=(?:[2-9]|\d{2,})v(?:[2-9]|\d{2,})\b'
FATAL = re.compile(r'LOGIC_THREAD_ERROR|VISUAL_ERROR|VISUAL_FAIL|^\w*Exception:|Crash!!!|Fatal Error', re.M)


def validate(text):
    error = FATAL.search(text)
    if error:
        raise ValueError('player log: ' + error[0])


def points(line, w, h):
    attrs = dict(re.findall(r'(\w+)=(-?\d+)(?=\s|$)', line))
    coords = {key: tuple(int(attrs[key + axis]) for axis in 'XY') for key in ('unit', 'train', 'map')}
    if any(not (0 <= x < w and 0 <= y < h) for x, y in coords.values()):
        raise ValueError('VISUAL_INPUT outside display')
    return coords


def check_action(action, line):
    # Base rifle cost is $60; default player faction (china) applies -15% infantry discount ($51).
    if action == 'train' and not re.search(r'\bbefore=800\s+after=749\b', line):
        raise ValueError('unexpected training cost: ' + line)
    # classic_ra2: sidebar buildings slot 0 starts construction and pays the building cost up front.
    if action == 'constructstart':
        found = re.search(r'\bbefore=(\d+)\s+after=(\d+)\b', line)
        if not found or not int(found[2]) < int(found[1]):
            raise ValueError('unexpected construction cost: ' + line)


def command(*args):
    return sp.check_output(list(map(str, args)), timeout=15, text=True).strip()


def screenshot(path, size):
    command('import', '-window', 'root', path)
    dimensions, colors = command('identify', '-format', '%wx%h %k', path).split()
    if dimensions != size or int(colors) < 64:
        raise ValueError(f'{path.name}: {dimensions} colors={colors}')
    return {'file': path.name, 'colors': int(colors)}


def worker(folder, scene, size, timeout):
    width, height = map(int, size.split('x'))
    legacy = scene.startswith(LEGACY_PREFIX)
    mode = scene[len(LEGACY_PREFIX):] if legacy else scene
    log = folder / 'player.log'
    args = [PLAYER, '-screen-fullscreen', '0', '-screen-width', str(width), '-screen-height', str(height), '-logFile', log]
    if legacy:
        args += ['-gfmode', LEGACY_MODE]
    if mode != 'normal':
        args += ['-gfvisual', mode]
    deadline = time.monotonic() + timeout
    result = {'scene': scene, 'size': size, 'markers': [], 'images': []}
    player = sp.Popen(args, cwd=ROOT, stdout=sp.DEVNULL, stderr=sp.STDOUT)

    def logs():
        if player.poll() is not None:
            raise RuntimeError(f'player exited: {player.returncode}')
        text = log.read_text(errors='replace').rpartition('\n')[0] if log.exists() else ''
        validate(text)
        return text

    def wait(pattern, offset=0):
        while time.monotonic() < deadline:
            found = re.search(pattern + r'[^\n]*', logs()[offset:])
            if found:
                result['markers'].append(found[0])
                return found[0]
            time.sleep(.1)
        raise TimeoutError('missing ' + pattern)

    def snap(name):
        # READY can precede the first present. Skip blank frames but fail at the deadline.
        time.sleep(.35)
        while True:
            logs()
            try:
                result['images'].append(screenshot(folder / (name + '.png'), size))
                return
            except ValueError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(.2)

    try:
        if mode == 'normal':
            wait(r'WORLD_READY\b')
            wait(r'TICK tick=[1-9]\d*\b')
            snap('normal')
            if legacy:
                wait(r'GAME_ENDED\b.*\btick=[1-9]\d*\b')
                snap('normal-end')
            else:
                wait(CLASSIC_PROGRESS)
                snap('normal-progress')
        else:
            wait(rf'VISUAL_READY scene={mode} tick=\d+ width={width} height={height} hud=1\b')
            if scene == 'perf':
                wait(r'VISUAL_PERF\s+\S+=\S+')
            if mode == 'input':
                xy = points(wait(r'VISUAL_INPUT\b'), width, height)
                time.sleep(.6)
                build = 'train' if legacy else 'constructstart'
                for action, button, pt in [('select', 1, xy['unit']), ('move', 3, (width//2, height//2)),
                                           (build, 1, xy['train']), ('map', 1, xy['map'])]:
                    start = len(logs())
                    command('xdotool', 'mousemove', *pt, 'sleep', '.15', 'mousedown', button, 'sleep', '.12', 'mouseup', button)
                    check_action(action, wait(rf'VISUAL_ACTION kind={action}\b', start))
                    snap(action)
            else:
                snap(scene)
        logs()
        (folder / 'metrics.json').write_text(json.dumps(result, ensure_ascii=False, indent=2))
    finally:
        if player.poll() is None:
            player.terminate()
            try:
                player.wait(5)
            except sp.TimeoutExpired:
                player.kill()
                player.wait()


def run(folder, scene, size, timeout):
    if scene not in SCENES or not re.fullmatch(r'\d{3,4}x\d{3,4}', size):
        raise ValueError(f'invalid scene/size: {scene}/{size}')
    folder.mkdir(parents=True)
    sp.run(['xvfb-run', '-a', '-s', f'-screen 0 {size}x24 +extension GLX -nolisten tcp',
            sys.executable, '-B', '-m', 'tools.harness.capture', str(folder.resolve()), scene, size, str(timeout)],
           cwd=ROOT, check=True)
    return json.loads((folder / 'metrics.json').read_text())


if __name__ == '__main__':
    worker(Path(sys.argv[1]), sys.argv[2], sys.argv[3], int(sys.argv[4]))
