"""
Synthesizes PILLORA's playful, warm, minimalist UI sound effects as 44.1 kHz 16-bit mono WAV files.
Inspired by tactile consumer hardware cues (soft sine/triangle marimba pops, gentle filtered clicks, warm fifths).
No external dependencies — pure Python standard library.
"""
import math
import os
import random
import struct
import wave

SAMPLE_RATE = 44100
OUT_DIR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "src", "Pillora", "Assets", "Sounds")


def write_wav(filename: str, samples: list[float]) -> None:
    os.makedirs(OUT_DIR, exist_ok=True)
    path = os.path.join(OUT_DIR, filename)
    # Soft normalize peak to 0.72 so cues never clip or startle
    peak = max((abs(s) for s in samples), default=1.0)
    scale = min(1.0, 0.72 / peak) if peak > 0 else 1.0
    with wave.open(path, "w") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        frames = bytearray()
        for s in samples:
            val = max(-1.0, min(1.0, s * scale))
            frames.extend(struct.pack("<h", int(val * 32767)))
        wf.writeframes(frames)
    print(f"Generated {filename} ({len(samples)/SAMPLE_RATE*1000:.0f} ms)")


def env_ad(t: float, attack: float, decay: float, dur: float) -> float:
    if t < 0 or t >= dur:
        return 0.0
    if t < attack:
        return (t / attack) ** 0.75
    rem = t - attack
    e = math.exp(-rem / max(decay, 1e-4))
    # Gentle tail fade over last 8ms to avoid clicks
    tail = min(1.0, (dur - t) / 0.008)
    return e * tail


def soft_tone(freq_fn, dur: float, attack=0.004, decay=0.06, overtone=0.14) -> list[float]:
    n = int(SAMPLE_RATE * dur)
    out = []
    phase = 0.0
    phase2 = 0.0
    for i in range(n):
        t = i / SAMPLE_RATE
        f = freq_fn(t)
        phase += 2.0 * math.pi * f / SAMPLE_RATE
        phase2 += 2.0 * math.pi * (f * 2.0) / SAMPLE_RATE
        w = math.sin(phase) + overtone * math.sin(phase2) * math.exp(-t / max(decay * 0.55, 0.01))
        out.append(w * env_ad(t, attack, decay, dur))
    return out


def mix(*tracks: list[float], delays_ms: list[float] | None = None) -> list[float]:
    if delays_ms is None:
        delays_ms = [0.0] * len(tracks)
    total = max(len(tr) + int(d / 1000.0 * SAMPLE_RATE) for tr, d in zip(tracks, delays_ms))
    buf = [0.0] * total
    for tr, d in zip(tracks, delays_ms):
        off = int(d / 1000.0 * SAMPLE_RATE)
        for i, s in enumerate(tr):
            buf[off + i] += s
    return buf


def make_tick() -> list[float]:
    # Tactile wooden marimba micro-tick
    tone = soft_tone(lambda t: 880 - 340 * (t / 0.032), 0.034, attack=0.0015, decay=0.009, overtone=0.22)
    rng = random.Random(7)
    click = [rng.uniform(-1, 1) * 0.16 * env_ad(i / SAMPLE_RATE, 0.0005, 0.0022, 0.012) for i in range(int(0.012 * SAMPLE_RATE))]
    return mix(tone, click)


def make_expand() -> list[float]:
    # Playful rising glass bubble pop
    p1 = soft_tone(lambda t: 392 + 268 * (1 - math.exp(-t / 0.032)), 0.135, attack=0.004, decay=0.048, overtone=0.18)
    p2 = soft_tone(lambda t: 784 + 120 * (1 - math.exp(-t / 0.03)), 0.11, attack=0.005, decay=0.038, overtone=0.08)
    return mix(p1, [s * 0.28 for s in p2], delays_ms=[0, 18])


def make_collapse() -> list[float]:
    # Calm soft tuck-away drop
    return soft_tone(lambda t: 540 - 210 * (1 - math.exp(-t / 0.028)), 0.105, attack=0.003, decay=0.034, overtone=0.10)


def make_hud_bump() -> list[float]:
    # Crisp, quiet feedback pip
    return soft_tone(lambda t: 660 + 80 * (t / 0.045), 0.048, attack=0.002, decay=0.014, overtone=0.16)


def make_focus_start() -> list[float]:
    # Warm optimistic fifth: C5 -> G5
    n1 = soft_tone(lambda t: 523.25, 0.24, attack=0.005, decay=0.095, overtone=0.20)
    n2 = soft_tone(lambda t: 783.99, 0.34, attack=0.005, decay=0.145, overtone=0.16)
    return mix(n1, n2, delays_ms=[0, 82])


def make_focus_done() -> list[float]:
    # Playful celebratory chime: C5 -> E5 -> G5 -> C6
    c5 = soft_tone(lambda t: 523.25, 0.42, attack=0.006, decay=0.17, overtone=0.18)
    e5 = soft_tone(lambda t: 659.25, 0.45, attack=0.006, decay=0.19, overtone=0.16)
    g5 = soft_tone(lambda t: 783.99, 0.50, attack=0.006, decay=0.21, overtone=0.14)
    c6 = soft_tone(lambda t: 1046.50, 0.62, attack=0.007, decay=0.27, overtone=0.12)
    return mix(c5, e5, g5, c6, delays_ms=[0, 85, 170, 260])


def make_privacy_on() -> list[float]:
    # Subtle shields-up muffled fifth down: G4 -> C4
    n1 = soft_tone(lambda t: 392.00, 0.16, attack=0.005, decay=0.06, overtone=0.06)
    n2 = soft_tone(lambda t: 261.63, 0.25, attack=0.006, decay=0.095, overtone=0.05)
    return mix(n1, n2, delays_ms=[0, 68])


def make_privacy_off() -> list[float]:
    # Light airy unshield chime: C4 -> G4
    n1 = soft_tone(lambda t: 293.66, 0.15, attack=0.005, decay=0.055, overtone=0.10)
    n2 = soft_tone(lambda t: 440.00, 0.22, attack=0.005, decay=0.085, overtone=0.12)
    return mix(n1, n2, delays_ms=[0, 62])


def make_drop_ready() -> list[float]:
    # Magnetic shimmer snap-in
    a = soft_tone(lambda t: 620 + 290 * (t / 0.12), 0.14, attack=0.004, decay=0.045, overtone=0.22)
    b = soft_tone(lambda t: 987.77, 0.16, attack=0.005, decay=0.06, overtone=0.12)
    return mix(a, [s * 0.45 for s in b], delays_ms=[0, 42])


def make_living_light() -> list[float]:
    # Dreamy power/unlock shimmer chord (F4 + A4 + C5 + E5)
    f4 = soft_tone(lambda t: 349.23, 0.52, attack=0.025, decay=0.22, overtone=0.08)
    a4 = soft_tone(lambda t: 440.00, 0.50, attack=0.030, decay=0.21, overtone=0.08)
    c5 = soft_tone(lambda t: 523.25, 0.56, attack=0.035, decay=0.24, overtone=0.10)
    e5 = soft_tone(lambda t: 659.25, 0.62, attack=0.040, decay=0.26, overtone=0.12)
    return mix(f4, [s * 0.85 for s in a4], [s * 0.78 for s in c5], [s * 0.65 for s in e5], delays_ms=[0, 28, 56, 86])


if __name__ == "__main__":
    write_wav("pill_tick.wav", make_tick())
    write_wav("pill_expand.wav", make_expand())
    write_wav("pill_collapse.wav", make_collapse())
    write_wav("hud_bump.wav", make_hud_bump())
    write_wav("focus_start.wav", make_focus_start())
    write_wav("focus_done.wav", make_focus_done())
    write_wav("privacy_on.wav", make_privacy_on())
    write_wav("privacy_off.wav", make_privacy_off())
    write_wav("drop_ready.wav", make_drop_ready())
    write_wav("living_light.wav", make_living_light())
    print(f"All sound effects written to: {OUT_DIR}")
