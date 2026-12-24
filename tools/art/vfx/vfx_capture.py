#!/usr/bin/env python3
"""VFX proof capture for the Linux player (Build/Linux/GlobalFire.x86_64).

    flock /tmp/gf-unity.lock python3 -B tools/art/vfx/vfx_capture.py battle OUT_DIR [--shots 4,6,8,10,13]
    flock /tmp/gf-unity.lock python3 -B tools/art/vfx/vfx_capture.py seq OUT_DIR

battle: classic centre scene + GFVFXPROOF=battle fixture, root-window screenshots at the given seconds after
        VISUAL_READY. seq: GFVFXPROOF=seq writes fixed-framerate frame sequences (explosion / building / tesla /
        cannon) via ScreenCapture, then contact sheets are assembled with Pillow.
Runs inside its own Xvfb (xvfb-run -a) like tools/harness/capture.py.
"""
import os
import re
import subprocess as sp
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
PLAYER = ROOT / "Build/Linux/GlobalFire.x86_64"
SIZE = "1280x720"


def inner(mode, out, shots):
    out.mkdir(parents=True, exist_ok=True)
    log = out / "player.log"
    env = dict(os.environ, GFVFXPROOF=mode)  # pass GFVFXLEGACY=1 in the environment for the pre-VFX baseline
    if mode == "seq":
        env["GFVFXSEQ_DIR"] = str((out / "frames").resolve())
    w, h = SIZE.split("x")
    args = [str(PLAYER), "-screen-fullscreen", "0", "-screen-width", w, "-screen-height", h, "-logFile", str(log),
            "-gfvisual", "center"]
    p = sp.Popen(args, cwd=ROOT, env=env, stdout=sp.DEVNULL, stderr=sp.STDOUT)
    t_end = time.monotonic() + (900 if mode == "seq" else 240)

    def text():
        return log.read_text(errors="replace") if log.exists() else ""

    def wait(pat):
        while time.monotonic() < t_end:
            if p.poll() is not None:
                raise RuntimeError("player exited %s" % p.returncode)
            m = re.search(pat, text())
            if m:
                return m
            time.sleep(0.1)
        raise TimeoutError(pat)

    try:
        wait(r"VISUAL_READY scene=center")
        t0 = time.monotonic()
        if mode == "battle":
            for s in shots:
                while time.monotonic() - t0 < s:
                    time.sleep(0.02)
                path = out / ("battle_t%02.0f.png" % s)
                sp.check_call(["import", "-window", "root", str(path)], timeout=20)
                print("shot", path)
        else:
            wait(r"VFXSEQ_DONE")
        errs = re.findall(r"^.*(?:Exception|VFXSEQ_FAIL|Shader.*not supported|error).*$", text(), re.M)
        (out / "errors.txt").write_text("\n".join(errs[:200]))
    finally:
        if p.poll() is None:
            p.terminate()
            try:
                p.wait(5)
            except sp.TimeoutExpired:
                p.kill()


def contact(out):
    from PIL import Image, ImageDraw
    frames = out / "frames"
    for kind, pick, crop in [("explosion", [0, 1, 2, 3, 5, 8, 12, 18], None), ("building", [0, 2, 4, 6, 8, 11, 15, 21], None),
                             ("tesla", [0, 1, 2, 3, 4, 5, 7, 9], None), ("cannon", [0, 1, 2, 3, 4, 6, 9, 13], None),
                             ("dust", [0, 1, 2, 3, 4, 5, 6, 7], None), ("marker", [0, 1, 2, 3, 4, 5, 6, 7], None)]:
        ims = []
        for i in pick:
            f = frames / ("%s_%02d.png" % (kind, i))
            if f.exists():
                ims.append((i, Image.open(f).convert("RGB")))
        if not ims:
            continue
        # crop to the action area (centre 720x405), 4x2 grid
        cw, ch = 720, 405
        sheet = Image.new("RGB", (cw * 4, ch * 2), (0, 0, 0))
        d = ImageDraw.Draw(sheet)
        for n, (i, im) in enumerate(ims[:8]):
            W, H = im.size
            x0, y0 = (W - 200 - cw) // 2, (H - ch) // 2
            tile = im.crop((x0, y0, x0 + cw, y0 + ch))
            sheet.paste(tile, ((n % 4) * cw, (n // 4) * ch))
            d.text(((n % 4) * cw + 8, (n // 4) * ch + 6), "%s frame %d" % (kind, i), fill=(255, 255, 0))
        path = out / ("contact_%s.png" % kind)
        sheet.save(path)
        print("contact", path)


def main():
    if len(sys.argv) >= 2 and sys.argv[1] == "--inner":
        mode, out = sys.argv[2], Path(sys.argv[3])
        shots = [float(s) for s in sys.argv[4].split(",")] if len(sys.argv) > 4 else []
        inner(mode, out, shots)
        return 0
    mode, out = sys.argv[1], Path(sys.argv[2])
    shots = "4,6,8,10,13"
    if "--shots" in sys.argv:
        shots = sys.argv[sys.argv.index("--shots") + 1]
    if not PLAYER.exists():
        print("missing player build", PLAYER)
        return 2
    sp.run(["xvfb-run", "-a", "-s", "-screen 0 %sx24 +extension GLX -nolisten tcp" % SIZE,
            sys.executable, "-B", __file__, "--inner", mode, str(out), shots], cwd=ROOT, check=True)
    if mode == "seq":
        contact(out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
