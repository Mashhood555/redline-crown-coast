"""Synthesises a seamless police wail loop. Standard library only.

Run with Blender's bundled Python from the repository root:
  /Applications/Blender.app/Contents/Resources/<version>/python/bin/python3.13 Tools/Audio/generate_siren.py
Writes CrownCoast/Assets/Audio/Police/siren_wail.wav (mono, 16 bit, 44.1 kHz).
"""
import math
import os
import struct
import wave

RATE = 44100
SECONDS = 3.2               # one slow rise and fall
LOW, HIGH = 620.0, 1420.0   # Hz
HARMONICS = ((1, 1.0), (2, 0.42), (3, 0.26), (5, 0.10))


def main():
    count = int(RATE * SECONDS)
    pitch = []
    for i in range(count):
        # A cosine sweep starts and ends at the same pitch with the same slope.
        k = 0.5 - 0.5 * math.cos(2.0 * math.pi * i / count)
        pitch.append(LOW + (HIGH - LOW) * k)
    # Whole number of cycles over the loop, so the wave meets itself at the seam.
    cycles = sum(pitch) / RATE
    scale = round(cycles) / cycles
    peak = sum(level for _, level in HARMONICS)
    phase = 0.0
    frames = bytearray()
    for i in range(count):
        value = sum(level * math.sin(2.0 * math.pi * h * phase) for h, level in HARMONICS) / peak
        frames += struct.pack("<h", int(round(value * 0.8 * 32767)))
        phase += pitch[i] * scale / RATE

    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    folder = os.path.join(root, "CrownCoast", "Assets", "Audio", "Police")
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, "siren_wail.wav")
    with wave.open(path, "wb") as out:
        out.setnchannels(1)
        out.setsampwidth(2)
        out.setframerate(RATE)
        out.writeframes(bytes(frames))
    print(f"{path}: {count / RATE:.2f} s, {round(cycles)} cycles, end phase error {abs(phase - round(phase)):.6f}")


main()
