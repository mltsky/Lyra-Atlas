"""The "modern" UI sound pack: soft, short, rounded sounds in the style of today's console and TV interfaces
(tactile ticks for moving, small wooden/glass plucks for choosing, airy swishes for opening, a warm chord to start).
Writes 16-bit mono WAV files, 44.1 kHz."""
import sys, os
import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt

SR = 44100
rng = np.random.default_rng(7)


def t_axis(ms):
    return np.arange(int(SR * ms / 1000.0)) / SR


def env(t, attack_ms, decay_ms):
    a = np.minimum(1.0, t / max(attack_ms / 1000.0, 1e-6))
    return a * np.exp(-t / (decay_ms / 1000.0))


def tail(sig, ms=10.0):
    """Every piece ends smoothly (a cut-off note clicks)."""
    n = min(int(SR * ms / 1000.0), len(sig))
    sig = sig.copy()
    sig[len(sig) - n:] *= 0.5 * (1 + np.cos(np.linspace(0, np.pi, n)))
    return sig


def place(buf, sig, at_ms, gain=1.0):
    i = int(SR * at_ms / 1000.0)
    n = min(len(sig), len(buf) - i)
    if n > 0:
        buf[i:i + n] += tail(sig[:n]) * gain


def lowpass(x, hz, order=2):
    return sosfilt(butter(order, hz, 'low', fs=SR, output='sos'), x)


def highpass(x, hz, order=2):
    return sosfilt(butter(order, hz, 'high', fs=SR, output='sos'), x)


def bandpass(x, lo, hi, order=2):
    return sosfilt(butter(order, [lo, hi], 'band', fs=SR, output='sos'), x)


def pluck(freq, ms, decay_ms, bright=0.35, attack_ms=1.5, glide=0.0):
    """A small mallet note (marimba / glass): the fundamental, a soft octave, and a quick inharmonic 'knock'."""
    t = t_axis(ms)
    f = freq * (1 + glide * np.exp(-t / 0.012))           # a hint of pitch drop at the strike
    ph = 2 * np.pi * np.cumsum(f) / SR
    body = np.sin(ph) * env(t, attack_ms, decay_ms)
    octave = 0.22 * np.sin(2 * ph) * env(t, attack_ms, decay_ms * 0.55)
    knock = bright * np.sin(3.93 * ph) * env(t, attack_ms * 0.5, decay_ms * 0.18)   # marimba's 4th partial
    knock2 = bright * 0.4 * np.sin(9.2 * ph) * env(t, 0.5, decay_ms * 0.07)
    return body + octave + knock + knock2


def tick(freq, ms=40, decay_ms=7.0, noise=0.35, body_hz=None, body=0.0):
    """A tactile tick: a very short damped tone with a breath of noise (like a soft key or a detent)."""
    t = t_axis(ms)
    s = np.sin(2 * np.pi * freq * t) * env(t, 0.4, decay_ms)
    n = bandpass(rng.standard_normal(len(t)), freq * 0.8, min(freq * 3.2, 16000)) * env(t, 0.2, decay_ms * 0.45) * noise
    out = s + n
    if body_hz:
        out += body * np.sin(2 * np.pi * body_hz * t) * env(t, 0.8, decay_ms * 2.2)
    return out


def swish(ms, f_from, f_to, peak_at=0.6, gain=1.0):
    """Air moving: noise through a band that sweeps from f_from to f_to, swelling then fading."""
    t = t_axis(ms)
    n = rng.standard_normal(len(t))
    out = np.zeros_like(n)
    blocks = 48
    edges = np.linspace(0, len(t), blocks + 1).astype(int)
    for b in range(blocks):
        a, z = edges[b], edges[b + 1]
        frac = (a + z) / 2 / len(t)
        fc = f_from * (f_to / f_from) ** frac
        # filter a window around the block so the band changes smoothly
        lo, hi = max(fc * 0.6, 60), min(fc * 1.6, 18000)
        pad = 2048
        seg = n[max(0, a - pad):z]
        y = bandpass(seg, lo, hi)
        out[a:z] = y[-(z - a):]
    shape = np.where(t < peak_at * t[-1], (t / (peak_at * t[-1])) ** 1.6, np.exp(-(t - peak_at * t[-1]) / (0.25 * (t[-1] - peak_at * t[-1]) + 1e-3)))
    fade = np.minimum(1, (t[-1] - t) / 0.01)
    return out * shape * fade * gain


def room(x, mix=0.14, size=1.0):
    """A small, soft room (Schroeder: four combs and two allpasses), so plucks do not sound dry and cheap."""
    out = np.zeros(len(x) + int(SR * 0.6 * size))
    xin = np.concatenate([x, np.zeros(len(out) - len(x))])
    wet = np.zeros_like(out)
    for d_ms, g in ((29.7, 0.77), (37.1, 0.75), (41.1, 0.73), (43.7, 0.71)):
        d = int(SR * d_ms * size / 1000)
        y = np.zeros_like(out)
        for i in range(len(out)):
            y[i] = xin[i] + (g * y[i - d] if i >= d else 0.0)
        wet += y
    for d_ms, g in ((5.0, 0.7), (1.7, 0.7)):
        d = int(SR * d_ms / 1000)
        y = np.zeros_like(wet)
        for i in range(len(wet)):
            xd = wet[i - d] if i >= d else 0.0
            yd = y[i - d] if i >= d else 0.0
            y[i] = -g * wet[i] + xd + g * yd
        wet = y
    wet = lowpass(wet, 5200)
    wet /= (np.max(np.abs(wet)) + 1e-9)
    dry = xin / (np.max(np.abs(xin)) + 1e-9)
    return dry + mix * wet


def finish(x, peak, lp=None, hp=70):
    if hp: x = highpass(x, hp)
    if lp: x = lowpass(x, lp)
    # trim the silent tail, fade the last 12 ms (no click at the end), fade in 0.5 ms
    thr = np.max(np.abs(x)) * 0.0015
    idx = np.nonzero(np.abs(x) > thr)[0]
    x = x[: idx[-1] + 1] if len(idx) else x
    n = len(x)
    f = min(int(SR * 0.012), n // 3)
    x[n - f:] *= np.linspace(1, 0, f) ** 2
    s = min(int(SR * 0.0005), n)
    x[:s] *= np.linspace(0, 1, s)
    return x / (np.max(np.abs(x)) + 1e-9) * peak


def make():
    out = {}

    # move: the tactile detent, the sound heard most: short, soft, a little low so it never tires
    b = np.zeros(int(SR * 0.06))
    place(b, tick(1650, 45, 6.5, noise=0.28, body_hz=520, body=0.35), 0)
    out['move'] = finish(b, 0.34, lp=7000)

    # tab: a slightly deeper detent with a tiny wooden tail (moving between tabs and shelves)
    b = np.zeros(int(SR * 0.14))
    place(b, tick(1250, 40, 7.5, noise=0.25), 0)
    place(b, pluck(622, 120, 45, bright=0.25), 6, 0.55)
    out['tab'] = finish(b, 0.4, lp=6500)

    # select: two quick glassy-wooden notes going up a fifth (E5 → B5)
    b = np.zeros(int(SR * 0.35))
    place(b, tick(2200, 20, 3.5, noise=0.4), 0, 0.35)
    place(b, pluck(659.3, 300, 85, bright=0.4, glide=0.01), 0, 1.0)
    place(b, pluck(987.8, 300, 95, bright=0.35, glide=0.01), 42, 0.85)
    out['select'] = finish(room(b, 0.1, 0.8), 0.52, lp=8000)

    # back: the same voice going down (B5 → F#5), softer and shorter
    b = np.zeros(int(SR * 0.3))
    place(b, pluck(880.0, 260, 70, bright=0.3), 0, 0.9)
    place(b, pluck(587.3, 260, 80, bright=0.25), 40, 0.85)
    out['back'] = finish(room(b, 0.08, 0.8), 0.44, lp=7000)

    # toggle: a two-stage switch, click-clack
    b = np.zeros(int(SR * 0.09))
    place(b, tick(1900, 30, 4.5, noise=0.45, body_hz=700, body=0.3), 0)
    place(b, tick(1350, 35, 5.5, noise=0.35, body_hz=480, body=0.35), 34, 0.85)
    out['toggle'] = finish(b, 0.42, lp=8000)

    # open: air rising, then a bright note blooming (a menu or a page coming up)
    b = np.zeros(int(SR * 0.5))
    place(b, swish(200, 500, 3200, peak_at=0.75), 0, 0.5)
    place(b, pluck(783.99, 400, 130, bright=0.3), 140, 0.9)
    place(b, pluck(1174.7, 400, 140, bright=0.2), 150, 0.45)
    out['open'] = finish(room(b, 0.12, 0.9), 0.46, lp=9000)

    # close: air falling, a lower note settling
    b = np.zeros(int(SR * 0.45))
    place(b, swish(190, 3000, 450, peak_at=0.3), 0, 0.45)
    place(b, pluck(523.25, 380, 110, bright=0.25), 95, 0.85)
    out['close'] = finish(room(b, 0.1, 0.9), 0.42, lp=7500)

    # error: a muted double knock, low and round (not a buzzer)
    b = np.zeros(int(SR * 0.35))
    for at, f in ((0, 233.1), (115, 207.7)):
        t = t_axis(220)
        ph = 2 * np.pi * np.cumsum(f * (1 + 0.18 * np.exp(-t / 0.02))) / SR
        k = (np.sin(ph) + 0.25 * np.sin(2 * ph)) * env(t, 1.0, 55)
        place(b, k, at, 1.0)
        place(b, tick(900, 20, 4, noise=0.5), at, 0.15)
    out['error'] = finish(b, 0.4, lp=3000)

    # success: a little rising arpeggio (E5 G#5 B5 E6) with a soft shimmer
    b = np.zeros(int(SR * 0.75))
    for i, f in enumerate((659.3, 830.6, 987.8, 1318.5)):
        place(b, pluck(f, 500, 150 + i * 30, bright=0.3), i * 62, 0.8 + 0.07 * i)
    t = t_axis(500)
    shimmer = (np.sin(2 * np.pi * 2637 * t) + 0.6 * np.sin(2 * np.pi * 3951 * t)) * env(t, 60, 160)
    place(b, shimmer, 186, 0.08)
    out['success'] = finish(room(b, 0.16, 1.0), 0.5, lp=9500)

    # startup: a warm chord swelling up (Cmaj9), sparkling notes on top, a long soft tail
    dur = 2.6
    t = t_axis(dur * 1000)
    pad = np.zeros_like(t)
    for f, g in ((130.81, 0.55), (196.0, 0.5), (246.94, 0.42), (293.66, 0.38), (329.63, 0.3)):
        for det in (-0.12, 0.0, 0.12):   # three slightly detuned voices: wide and warm
            fd = f * 2 ** (det / 12)
            pad += g * (np.sin(2 * np.pi * fd * t + rng.uniform(0, 6.28)) + 0.18 * np.sin(4 * np.pi * fd * t))
    swell = np.minimum(1, t / 0.55) ** 2 * np.exp(-np.maximum(0, t - 0.55) / 0.85)
    pad = lowpass(pad * swell, 2400)
    b = np.zeros(int(SR * dur))
    place(b, pad / np.max(np.abs(pad)), 0, 0.55)
    for i, f in enumerate((1046.5, 1318.5, 1568.0, 1975.5, 2349.3)):
        place(b, pluck(f, 900, 260, bright=0.15), 280 + i * 85, 0.32 - 0.03 * i)
    place(b, swish(700, 300, 4000, peak_at=0.55), 0, 0.12)
    out['startup'] = finish(room(b, 0.22, 1.3), 0.55, lp=10000, hp=45)
    return out


if __name__ == '__main__':
    folder = sys.argv[1]
    os.makedirs(folder, exist_ok=True)
    for name, x in make().items():
        wavfile.write(os.path.join(folder, name + '.wav'), SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))
        rms = np.sqrt(np.mean(x ** 2))
        print(f"{name:8s} {len(x) / SR * 1000:6.0f} ms  peak {np.max(np.abs(x)):.2f}  rms {20 * np.log10(rms + 1e-9):6.1f} dBFS")
