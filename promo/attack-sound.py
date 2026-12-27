"""Generate original electronic swing and energy beam effects, no sampled film audio."""
import math
import random
import struct
import wave
from pathlib import Path

RATE = 22050
OUT = Path(__file__).resolve().parents[1] / "Sounds"

def make(name, duration, beam=False, reverse=False):
    rng = random.Random(42 + reverse)
    phase = 0.0
    noise = 0.0
    frames = bytearray()
    for i in range(int(RATE * duration)):
        t = i / RATE
        u = t / duration
        noise = 0.79 * noise + 0.21 * rng.uniform(-1, 1)
        if beam:
            freq = 115 + 84 * math.exp(-t * 11) + 15 * math.sin(t * 42)
            phase += math.tau * freq / RATE
            env = min(1, t / 0.007) * min(1, (duration - t) / 0.16)
            sample = env * (0.36 * math.sin(phase) + 0.17 * math.sin(phase * 2.03) + 0.13 * math.sin(phase * 4.1) + 0.38 * noise + 0.09 * math.sin(t * math.tau * 53))
        else:
            sweep = math.sin(math.pi * u) ** 1.6
            freq = 124 + 210 * sweep + (55 if reverse else 0) * (1 - u)
            phase += math.tau * freq / RATE
            env = min(1, t / 0.012) * min(1, (duration - t) / 0.09)
            sample = env * (0.28 * math.sin(phase) + 0.12 * math.sin(phase * 2.01) + 0.09 * math.sin(phase * 3.02) + 0.60 * sweep * noise)
        frames.extend(struct.pack("<h", int(max(-1, min(1, sample)) * 26000)))
    with wave.open(str(OUT / (name + ".wav")), "wb") as w:
        w.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        w.writeframes(frames)

if __name__ == "__main__":
    OUT.mkdir(exist_ok=True)
    make("saber-left", 0.56)
    make("saber-right", 0.56, reverse=True)
    make("atomic-beam", 0.96, beam=True)
