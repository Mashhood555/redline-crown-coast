"""REDLINE vehicle audio generator: original, synthesised sounds (no recordings used).

Engine: 12 cylinders, four 3-into-1 header groups, two exhaust banks. Every firing is a pressure
pulse, filtered by header reflections and exhaust resonances, then gently saturated.
Loops contain a whole number of engine cycles, so they repeat without a click.

Run with Blender's Python, which includes numpy:
  Blender --background --python Tools/Audio/generate_vehicle_audio.py -- <output folder> <deep|balanced|sporty>
"""
import os, sys, wave
import numpy as np

SR = 44100
ORDER = [1, 12, 4, 9, 2, 11, 6, 7, 3, 10, 5, 8]          # V12 firing order
RPMS = [1000, 1900, 3000, 4300, 5700, 7000, 8400]

# Engine character. soft: longer pulses, drive: saturation, high: upper harmonics,
# low: bass body, cut: brightness limit in Hz, room: exhaust tail that smooths the buzz,
# growl: low engine orders under the note, howl: mid-range power building with revs
STYLES = {
    "deep":     dict(soft=3.4, drive=0.25, high=0.16, low=1.9, cut=2600, room=0.75, growl=0.0, howl=0.0),
    "balanced": dict(soft=2.5, drive=0.38, high=0.32, low=1.4, cut=3600, room=0.60, growl=0.0, howl=0.0),
    "sporty":   dict(soft=1.8, drive=0.55, high=0.52, low=1.1, cut=4800, room=0.48, growl=0.0, howl=0.0),
    # sporty with a deep growl underneath and a howl that builds towards the red line
    "growl":    dict(soft=1.9, drive=0.60, high=0.48, low=1.7, cut=4500, room=0.45, growl=0.55, howl=0.55),
    "beast":    dict(soft=1.9, drive=0.75, high=0.52, low=2.1, cut=4700, room=0.42, growl=0.90, howl=0.85),
}


def save(path, x):
    x = np.clip(x, -1, 1)
    with wave.open(path, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((x * 32767).astype("<i2").tobytes())


def level(x, rms, peak=0.95):
    x = x - x.mean()
    x = x * rms / np.sqrt(np.mean(x * x))
    m = np.abs(x).max()
    return x * peak / m if m > peak else x


def peak(f, f0, q, g):
    return g / np.sqrt((1 - (f / f0) ** 2) ** 2 + (f / (f0 * q)) ** 2 + 1e-9) / q


def lowpass(f, fc, n=2):
    return 1 / np.sqrt(1 + (f / fc) ** (2 * n))


def engine(rpm, load, style, seconds=3.0, seed=7):
    """One seamless loop. load 1 = full throttle, 0 = off the throttle. Returns (loop, exact rpm)."""
    rng = np.random.default_rng(seed + rpm)
    cycles = max(8, round(seconds * rpm / 120))
    n = round(cycles * 120 / rpm * SR)
    rpm = cycles * 120 * SR / n
    f = np.fft.rfftfreq(n, 1 / SR)
    period = 120 / rpm
    group_gain = np.array([1.0, 0.80, 0.93, 0.74])
    group_delay = np.array([0.0, 0.00021, 0.00034, 0.00055])
    cyl_gain = 1 + 0.07 * rng.standard_normal(12)
    wobble = 0.10 + 0.16 * (1 - load)
    bank = [np.zeros(len(f), complex), np.zeros(len(f), complex)]
    for i, cyl in enumerate(ORDER):
        g = (cyl - 1) // 3
        t = (np.arange(cycles) + i / 12) * period + group_delay[g]
        t += rng.standard_normal(cycles) * period * 0.0035
        a = group_gain[g] * cyl_gain[i] * np.clip(1 + wobble * rng.standard_normal(cycles), 0.1, 2)
        tr = np.zeros(n)                                  # impulses, split between two samples
        p = (t * SR) % n
        k = p.astype(int)
        np.add.at(tr, k % n, a * (1 - (p - k)))
        np.add.at(tr, (k + 1) % n, a * (p - k))
        bank[g // 2] += np.fft.rfft(tr)
    w = 2j * np.pi * f
    open_time = (0.10 + 0.05 * (1 - load)) * period
    tau = np.clip(open_time * (0.11 + 0.10 * (1 - load)) * style["soft"], 0.00016, 0.0045)
    pulse = 1 / (1 + w * tau) / (1 + w * tau * 0.35)      # fast rise, slower decay
    out = np.zeros(n)
    for b, (length, r) in enumerate(((0.00270, 0.52), (0.00291, 0.48))):
        comb = 1 / (1 + r * np.exp(-w * length) * lowpass(f, 2600, 1))
        body = (0.35 + style["low"] * (peak(f, 150, 1.2, 0.8) + peak(f, 330, 1.3, 0.8)) + peak(f, 720, 1.8, 1.0)
                + peak(f, 1450, 2.2, 1.7 * style["high"] ** 0.5 * (0.35 + 0.65 * load)) + peak(f, 2700, 2.2, 2.6 * style["high"] * (0.15 + 0.85 * load))
                + peak(f, 4600, 2.0, 2.4 * style["high"] ** 1.5 * (0.08 + 0.92 * load)))
        s = bank[b] * pulse * comb * body * (f / (f + 45)) * lowpass(f, style["cut"] * (0.55 + 0.45 * load), 1)
        x = np.fft.irfft(s, n)
        x /= np.sqrt(np.mean(x * x))
        out += np.tanh(x * style["drive"] * (0.5 + 0.5 * load)) / style["drive"] * (1.0 if b == 0 else 0.93)
    # short diffuse exhaust tail: spreads the sharp pulses that cause buzz
    m = int(0.09 * SR)
    tail = np.zeros(n)
    tail[:m] = np.random.default_rng(99).standard_normal(m) * np.exp(-np.arange(m) / (0.018 * SR))
    tail /= np.sqrt(np.sum(tail ** 2))
    dry = np.fft.rfft(out)
    out = np.fft.irfft(dry * ((1 - style["room"]) + style["room"] * np.fft.rfft(tail) * lowpass(f, 2500, 1)), n)
    # deep growl: engine orders 1.5, 3 and 4.5, uneven like a real exhaust, kept above 45 Hz
    ph = 2 * np.pi * np.arange(n) / n * cycles
    crank = rpm / 60
    sub = np.zeros(n)
    for order, amp, shift in ((1.5, 0.75, 0.3), (3.0, 1.0, 1.1), (4.5, 0.45, 2.0)):
        hz = order * crank
        sub += amp * hz ** 2 / (hz ** 2 + 45 ** 2) * lowpass(np.array([hz]), 330, 1)[0] * np.sin(ph * order * 2 + shift)
    sub *= 1 + 0.35 * np.sin(ph + 0.7)
    out /= np.sqrt(np.mean(out ** 2))
    out += style["growl"] * (0.55 + 0.45 * load) * np.tanh(1.3 * sub)
    # howl: a wide mid-range lift that grows with revs and throttle
    rev = np.clip((rpm - 3500) / 4500, 0, 1)
    lift = 1 + style["howl"] * load * rev * (1.6 * peak(f, 850, 1.1, 1) + 0.9 * peak(f, 1700, 1.2, 1))
    out = np.fft.irfft(np.fft.rfft(out) * lift, n)
    # breathing noise that follows the firing pressure
    env = np.abs(out) / np.abs(out).max()
    noise = np.fft.irfft(np.fft.rfft(rng.standard_normal(n)) * (peak(f, 900, 0.8, 1) + peak(f, 3200, 0.9, 0.7))
                         * lowpass(f, 8000, 2), n)
    noise /= np.sqrt(np.mean(noise ** 2))
    out /= np.sqrt(np.mean(out ** 2))
    out += noise * (0.25 + env) * (0.05 + 0.09 * load)
    spec = np.fft.rfft(out) * (f / (f + 30)) * lowpass(f, style["cut"] * 1.6, 2)
    r = (rpm - 1000) / 7400
    return level(np.fft.irfft(spec, n), (0.080 + 0.075 * r) * (0.55 + 0.45 * load)), rpm


def noise_loop(seconds, shape, rms, seed, lump=0.0, lump_rate=9):
    rng = np.random.default_rng(seed)
    n = int(seconds * SR)
    f = np.fft.rfftfreq(n, 1 / SR)
    x = np.fft.irfft(np.fft.rfft(rng.standard_normal(n)) * shape(f), n)
    if lump:
        e = np.fft.irfft(np.fft.rfft(rng.standard_normal(n)) * lowpass(f, lump_rate, 3), n)
        x *= np.clip(1 + lump * e / np.std(e), 0.1, 3)
    return level(x, rms)


def one_shot(kind, seed):
    rng = np.random.default_rng(seed)
    n = int(SR * (0.16 if kind == "shift" else 0.24))
    t = np.arange(n) / SR
    nz = rng.standard_normal(n)
    if kind == "shift":
        x = np.sin(2 * np.pi * (70 + 60 * np.exp(-t * 40)) * t) * np.exp(-t * 32)
        x += 0.30 * np.convolve(nz, np.hanning(14), "same") / 3 * np.exp(-t * 70)
    else:                                                 # exhaust pop
        x = np.convolve(nz, np.hanning(24), "same") / 4 * np.exp(-t * 38)
        x += 0.8 * np.sin(2 * np.pi * (120 + 25 * seed % 70) * t) * np.exp(-t * 26)
        x = np.tanh(2.2 * x)
    x *= np.minimum(1, t / 0.0012) * np.minimum(1, (t[-1] - t) / 0.01)
    return x / np.abs(x).max() * 0.85


def build(out, style):
    os.makedirs(out, exist_ok=True)
    for load, tag in ((1.0, "on"), (0.0, "off")):
        for rpm in RPMS:
            x, exact = engine(rpm, load, STYLES[style])
            save(os.path.join(out, "engine_%s_%d.wav" % (tag, rpm)), x)
            print("AUDIO engine_%s_%d exact %.1f rpm %.2f s peak %.2f" % (tag, rpm, exact, len(x) / SR, np.abs(x).max()))
    wind = lambda f: (peak(f, 420, 0.7, 1) + 0.35 * peak(f, 1500, 0.8, 1)) * lowpass(f, 3800, 2) * f / (f + 120)
    road = lambda f: (peak(f, 95, 1.1, 1) + 0.5 * peak(f, 260, 1.2, 1)) * lowpass(f, 1100, 2) * f / (f + 35)
    grass = lambda f: (peak(f, 70, 1.0, 1) + 0.45 * peak(f, 900, 0.7, 1)) * lowpass(f, 3000, 2) * f / (f + 30)
    save(os.path.join(out, "wind_loop.wav"), noise_loop(4, wind, 0.14, 1, 0.12, 2))
    save(os.path.join(out, "road_loop.wav"), noise_loop(3, road, 0.14, 2, 0.10, 8))
    save(os.path.join(out, "grass_loop.wav"), noise_loop(3, grass, 0.16, 3, 0.45, 14))
    save(os.path.join(out, "gear_shift.wav"), one_shot("shift", 4))
    for i in range(3):
        save(os.path.join(out, "exhaust_pop_%d.wav" % (i + 1)), one_shot("pop", 11 + i))
    print("AUDIO DONE", len(os.listdir(out)), "files")


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    build(args[0] if args else "CrownCoast/Assets/Audio/Vehicles", args[1] if len(args) > 1 else "balanced")
