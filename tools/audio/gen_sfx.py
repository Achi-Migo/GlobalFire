#!/usr/bin/env python3
"""Offline deterministic multi-layer procedural WAV synthesizer for GlobalFire.

Generates royalty-free, project-owned combat, UI, alert, and ambient BGM audio
assets under Assets/Audio/Resources/ with zero external audio dependencies.
"""
from __future__ import annotations

import math
import random
import struct
import wave
from pathlib import Path

SAMPLE_RATE = 22050
OUT_DIR = Path(__file__).resolve().parents[2] / "Assets" / "Audio" / "Resources"


def clamp16(x: float) -> int:
    v = max(-0.98, min(0.98, x))
    return int(round(v * 32767.0))


def write_wav(filename: str, samples: list[float], sample_rate: int = SAMPLE_RATE) -> Path:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    peak = max((abs(s) for s in samples), default=1.0)
    scale = min(1.0, 0.92 / peak) if peak > 1e-6 else 1.0
    pcm = bytearray()
    for s in samples:
        pcm.extend(struct.pack("<h", clamp16(s * scale)))

    path = OUT_DIR / filename
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sample_rate)
        wf.writeframes(bytes(pcm))
    return path


def lowpass(samples: list[float], cutoff_hz: float, sample_rate: int = SAMPLE_RATE) -> list[float]:
    rc = 1.0 / (2.0 * math.pi * max(20.0, cutoff_hz))
    dt = 1.0 / sample_rate
    alpha = dt / (rc + dt)
    out = [0.0] * len(samples)
    prev = 0.0
    for i, x in enumerate(samples):
        prev = prev + alpha * (x - prev)
        out[i] = prev
    return out


def highpass(samples: list[float], cutoff_hz: float, sample_rate: int = SAMPLE_RATE) -> list[float]:
    lp = lowpass(samples, cutoff_hz, sample_rate)
    return [samples[i] - lp[i] for i in range(len(samples))]


def gen_rifle(rng: random.Random) -> list[float]:
    """Crisp infantry rifle shot: transient snap + mid punch + metallic bolt tail."""
    dur = 0.19
    n = int(dur * SAMPLE_RATE)
    noise = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    snap = highpass(noise, 1400.0)
    body_noise = lowpass(noise, 2600.0)
    out = [0.0] * n
    phase = 0.0
    for i in range(n):
        t = i / SAMPLE_RATE
        freq = 320.0 * math.exp(-t * 28.0) + 95.0
        phase += 2.0 * math.pi * freq / SAMPLE_RATE
        thump = math.sin(phase) * math.exp(-t * 32.0) * 0.65
        crack = snap[i] * math.exp(-t * 48.0) * 0.90
        tail = body_noise[i] * math.exp(-t * 18.0) * 0.25
        bolt = math.sin(2.0 * math.pi * 2450.0 * t) * math.exp(-max(0.0, t - 0.04) * 55.0) * (0.14 if t > 0.04 else 0.0)
        out[i] = thump + crack + tail + bolt
    return out


def gen_tank_cannon(rng: random.Random) -> list[float]:
    """Heavy tank cannon: sub-bass punch + mid crack + pressurized debris tail."""
    dur = 0.48
    n = int(dur * SAMPLE_RATE)
    noise = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    rumble = lowpass(noise, 680.0)
    blast = lowpass(noise, 3400.0)
    out = [0.0] * n
    phase = 0.0
    for i in range(n):
        t = i / SAMPLE_RATE
        freq = 135.0 * math.exp(-t * 14.0) + 38.0
        phase += 2.0 * math.pi * freq / SAMPLE_RATE
        sub = math.sin(phase) * math.exp(-t * 7.5) * 0.95
        harm = math.sin(phase * 2.0) * math.exp(-t * 14.0) * 0.35
        punch = blast[i] * math.exp(-t * 24.0) * 0.85
        tail = rumble[i] * math.exp(-t * 5.8) * 0.55
        out[i] = sub + harm + punch + tail
    return out


def gen_prism_beam(rng: random.Random) -> list[float]:
    """Focused prism laser: crystal FM shimmer + resonant beam sweep + sharp zap."""
    dur = 0.36
    n = int(dur * SAMPLE_RATE)
    noise = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    hiss = highpass(noise, 3200.0)
    out = [0.0] * n
    p1 = 0.0
    p2 = 0.0
    for i in range(n):
        t = i / SAMPLE_RATE
        env = min(1.0, t / 0.012) * math.exp(-t * 8.2)
        f1 = 1650.0 - 950.0 * (t / dur)
        f2 = 2480.0 + 420.0 * math.sin(2.0 * math.pi * 18.0 * t)
        p1 += 2.0 * math.pi * f1 / SAMPLE_RATE
        p2 += 2.0 * math.pi * f2 / SAMPLE_RATE
        mod = math.sin(2.0 * math.pi * 92.0 * t) * 1.4
        beam = math.sin(p1 + mod) * 0.60 + math.sin(p2) * 0.42
        spark = hiss[i] * math.exp(-t * 15.0) * 0.25
        out[i] = (beam + spark) * env
    return out


def gen_tesla_arc(rng: random.Random) -> list[float]:
    """High-voltage tesla arc: 60Hz/180Hz buzz + crackling spark impulses + discharge sweep."""
    dur = 0.42
    n = int(dur * SAMPLE_RATE)
    raw_sparks = [0.0] * n
    for i in range(n):
        if rng.random() < 0.07:
            raw_sparks[i] = rng.uniform(-1.0, 1.0)
    sparks = highpass(raw_sparks, 1100.0)
    out = [0.0] * n
    p_sweep = 0.0
    for i in range(n):
        t = i / SAMPLE_RATE
        env = min(1.0, t / 0.01) * math.exp(-t * 6.4)
        buzz = (
            math.sin(2.0 * math.pi * 60.0 * t) * 0.45
            + math.sin(2.0 * math.pi * 180.0 * t) * 0.35
            + math.sin(2.0 * math.pi * 300.0 * t) * 0.22
        )
        buzz = max(-0.6, min(0.6, buzz * 1.6))
        freq = 920.0 * math.exp(-t * 4.5) + 210.0
        p_sweep += 2.0 * math.pi * freq / SAMPLE_RATE
        zap = math.sin(p_sweep + 2.2 * math.sin(2.0 * math.pi * 120.0 * t)) * 0.48
        out[i] = (buzz * 0.55 + zap + sparks[i] * 1.65) * env
    return out


def gen_explosion(rng: random.Random) -> list[float]:
    """Multi-layer battlefield explosion: deep sub boom + mid crunch + rolling debris."""
    dur = 0.78
    n = int(dur * SAMPLE_RATE)
    noise = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    low_rumble = lowpass(noise, 340.0)
    mid_crunch = lowpass(highpass(noise, 260.0), 1800.0)
    out = [0.0] * n
    phase = 0.0
    for i in range(n):
        t = i / SAMPLE_RATE
        freq = 92.0 * math.exp(-t * 8.5) + 28.0
        phase += 2.0 * math.pi * freq / SAMPLE_RATE
        sub = math.sin(phase) * math.exp(-t * 5.2) * 0.90
        boom = low_rumble[i] * math.exp(-t * 3.8) * 1.15
        crunch = mid_crunch[i] * math.exp(-t * 9.5) * 0.75
        out[i] = sub + boom + crunch
    return out


def gen_ui_click(rng: random.Random) -> list[float]:
    """Classic steel military UI click: crisp transient + damped metallic ping."""
    dur = 0.075
    n = int(dur * SAMPLE_RATE)
    noise = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    tick = highpass(noise, 2200.0)
    out = [0.0] * n
    for i in range(n):
        t = i / SAMPLE_RATE
        ping = (
            math.sin(2.0 * math.pi * 1380.0 * t) * 0.55
            + math.sin(2.0 * math.pi * 2120.0 * t) * 0.35
        ) * math.exp(-t * 68.0)
        snap = tick[i] * math.exp(-t * 140.0) * 0.45
        out[i] = ping + snap
    return out


def gen_build_complete(rng: random.Random) -> list[float]:
    """Construction complete confirmation: dual-note tactical chime + lock click."""
    dur = 0.42
    n = int(dur * SAMPLE_RATE)
    noise = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    click = highpass(noise, 2400.0)
    out = [0.0] * n
    for i in range(n):
        t = i / SAMPLE_RATE
        note1 = math.sin(2.0 * math.pi * 587.33 * t) * math.exp(-t * 14.0) * 0.52
        t2 = max(0.0, t - 0.11)
        note2 = (
            (math.sin(2.0 * math.pi * 880.0 * t2) * 0.55 + math.sin(2.0 * math.pi * 1318.5 * t2) * 0.25)
            * math.exp(-t2 * 9.5)
            if t >= 0.11
            else 0.0
        )
        mech = click[i] * math.exp(-t * 120.0) * 0.30
        out[i] = note1 + note2 + mech
    return out


def gen_alert(rng: random.Random) -> list[float]:
    """Tactical warning klaxon: dual-pulse modulated alert tone."""
    dur = 0.56
    n = int(dur * SAMPLE_RATE)
    out = [0.0] * n
    for i in range(n):
        t = i / SAMPLE_RATE
        pulse = 1.0 if (t < 0.22 or 0.28 <= t < 0.52) else 0.0
        local_t = t if t < 0.22 else max(0.0, t - 0.28)
        env = pulse * min(1.0, local_t / 0.015) * math.exp(-local_t * 4.5)
        freq = 740.0 + 110.0 * math.sin(2.0 * math.pi * 14.0 * t)
        tone = math.sin(2.0 * math.pi * freq * t) * 0.65 + math.sin(2.0 * math.pi * freq * 1.5 * t) * 0.25
        out[i] = tone * env
    return out


def gen_bgm_loop(rng: random.Random) -> list[float]:
    """Seamless 4.0s tactical bass & dark atmospheric pad loop."""
    dur = 4.0
    n = int(dur * SAMPLE_RATE)
    out = [0.0] * n
    for i in range(n):
        t = i / SAMPLE_RATE
        beat_t = t % 0.5
        bass_freq = 55.0 if (int(t * 2.0) % 4) < 3 else 65.41
        bass_env = math.exp(-beat_t * 6.5)
        bass = (
            math.sin(2.0 * math.pi * bass_freq * t) * 0.55
            + math.sin(2.0 * math.pi * bass_freq * 2.0 * t) * 0.22
        ) * bass_env
        pad = (
            math.sin(2.0 * math.pi * 110.0 * t) * 0.14
            + math.sin(2.0 * math.pi * 164.81 * t) * 0.10
            + math.sin(2.0 * math.pi * 220.0 * t) * 0.06
        ) * (0.75 + 0.25 * math.sin(2.0 * math.pi * 0.25 * t))
        out[i] = (bass + pad) * 0.48
    return out


def main() -> int:
    rng = random.Random(20261222)
    specs = [
        ("sfx_rifle.wav", gen_rifle),
        ("sfx_tank_cannon.wav", gen_tank_cannon),
        ("sfx_prism_beam.wav", gen_prism_beam),
        ("sfx_tesla_arc.wav", gen_tesla_arc),
        ("sfx_explosion.wav", gen_explosion),
        ("sfx_ui_click.wav", gen_ui_click),
        ("sfx_build_complete.wav", gen_build_complete),
        ("sfx_alert.wav", gen_alert),
        ("bgm_battle_loop.wav", gen_bgm_loop),
    ]
    for name, fn in specs:
        samples = fn(rng)
        path = write_wav(name, samples)
        print(f"generated {path.name} ({len(samples)} samples, {path.stat().st_size} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
