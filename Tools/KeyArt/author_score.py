"""The trailer's music, made from nothing: a drone, low drums that gather pace, plucked chords and a last hit.

    python3 Tools/KeyArt/author_score.py <out.wav> <seconds>

120 beats a minute, so a bar is two seconds and the picture can be cut on it. The last bar rings out under the name.
"""

import sys
import wave

import numpy as np

RATE = 48000
BEAT = 0.5
SEED = 5
# D minor: i, VI, III, VII, one chord for two bars. Each is a bass note and three above it, in semitones from D2.
CHORDS = [(0, (12, 15, 19)), (-4, (8, 12, 15)), (3, (10, 15, 19)), (-2, (10, 14, 17))]
rng = np.random.default_rng(SEED)


def pitch(semitones):
    return 73.42 * 2 ** (semitones / 12)


def low_pass(x, cutoff):
    spectrum = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1 / RATE)
    return np.fft.irfft(spectrum / np.sqrt(1 + (f / cutoff) ** 4), len(x))


def drum(depth=1.0):
    t = np.arange(int(1.1 * RATE)) / RATE
    sweep = 58 * t + 80 / 26 * (1 - np.exp(-26 * t))
    # A laptop plays nothing under about 150 Hz: the overtones are what is heard of the drum there.
    skin = sum(
        g * np.sin(2 * np.pi * sweep * k) * np.exp(-r * t / depth) for k, g, r in ((1, 0.7, 6), (2.3, 0.6, 9), (3.6, 0.4, 13))
    )
    slap = low_pass(rng.normal(size=len(t)), 900) * np.exp(-60 * t) * 1.6
    return np.tanh(1.6 * (skin + slap))


def tick():
    t = np.arange(int(0.09 * RATE)) / RATE
    x = rng.normal(size=len(t))
    return (x - low_pass(x, 6000)) * np.exp(-70 * t)


def pluck(f, seconds=1.4):
    t = np.arange(int(seconds * RATE)) / RATE
    x = sum(np.sin(2 * np.pi * f * k * t + k) / k * np.exp(-(2.2 + 1.5 * k) * t) for k in range(1, 9))
    return x * np.minimum(1, t / 0.004)


def pad(f, seconds):
    t = np.arange(int(seconds * RATE)) / RATE
    x = 0
    for detune in (-0.0035, 0.0, 0.0041):
        phase = rng.random() * 6
        x = x + sum(np.sin(2 * np.pi * f * (1 + detune) * k * t + phase * k) / k for k in range(1, 12))
    edge = np.minimum(1, np.minimum(t, seconds - t) / 0.35)
    return low_pass(x, 1600) * edge


def main():
    out, seconds = sys.argv[1], float(sys.argv[2])
    n = int(seconds * RATE)
    left, right = np.zeros(n + 4 * RATE), np.zeros(n + 4 * RATE)

    def put(x, at, gain, pan=0.0):
        i = int(at * RATE)
        if i < 0 or i >= len(left):
            return
        x = x[: len(left) - i]
        left[i : i + len(x)] += x * gain * np.sqrt((1 - pan) / 2)
        right[i : i + len(x)] += x * gain * np.sqrt((1 + pan) / 2)

    bars = int(seconds / (4 * BEAT))
    last = bars - 2
    for bar in range(last):
        at = bar * 4 * BEAT
        bass, chord = CHORDS[(bar // 2) % 4]
        rise = bar / max(1, last - 1)
        if bar % 2 == 0:
            span = min(8 * BEAT, last * 4 * BEAT - at) + 0.35
            put(pad(pitch(bass), span), at, 0.014 + 0.022 * rise)
            for k, note in enumerate(chord):
                put(pad(pitch(note), span), at, 0.014 + 0.026 * rise, (-0.6, 0.0, 0.6)[k])
        put(drum(1.3), at, 0.45 + 0.25 * rise)
        if bar >= 2:
            put(drum(), at + 2.5 * BEAT, 0.42)
        if bar >= 6:
            put(drum(0.7), at + 1.5 * BEAT, 0.30)
            put(drum(0.7), at + 3.5 * BEAT, 0.34)
            for k in range(8):
                put(tick(), at + k * BEAT / 2, 0.10 if k % 2 else 0.05, 0.3)
        if bar >= 4:
            for k in range(8):
                note = chord[(0, 1, 2, 1, 0, 2, 1, 2)[k]] + (12 if k in (3, 7) else 0)
                put(pluck(pitch(note)), at + k * BEAT / 2, 0.13 + 0.16 * rise, 0.5 * (-1) ** k)

    # A breath in before the last hit.
    t = np.arange(int(4 * BEAT * RATE)) / RATE
    swell = rng.normal(size=len(t))
    swell = (swell - low_pass(swell, 700)) * (t / t[-1]) ** 3
    end = last * 4 * BEAT
    put(swell, end - 4 * BEAT, 0.12)
    put(drum(2.6), end, 0.95)
    for note in (-12, 0, 7, 12, 15, 19):
        put(pluck(pitch(note), 4.0), end, 0.13, note / 40)
        put(pad(pitch(note), seconds - end), end, 0.016, note / 40)

    # A hall: decaying noise, different in each ear.
    size = int(2.2 * RATE)
    decay = np.exp(-np.arange(size) / RATE * 3.2)
    mix = []
    for side in (left, right):
        room = low_pass(rng.normal(size=size) * decay, 3500)
        # Lows in a long hall turn to mud.
        room -= low_pass(room, 220)
        room /= np.sqrt((room**2).sum())
        m = len(side) + size
        wet = np.fft.irfft(np.fft.rfft(side, m) * np.fft.rfft(room, m), m)[: len(side)]
        mix.append(side + 0.30 * wet)
    x = np.stack([side - low_pass(side, 38) for side in mix], 1)[:n]
    x *= np.minimum(1, (n - np.arange(n)) / (1.2 * RATE))[:, None]
    x = np.tanh(1.1 * x / np.abs(x).max() * 1.5) * 0.89
    with wave.open(out, "wb") as f:
        f.setnchannels(2)
        f.setsampwidth(2)
        f.setframerate(RATE)
        f.writeframes((x * 32767).astype("<i2").tobytes())


main()
