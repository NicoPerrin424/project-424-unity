"""Generate the approved option-C glass wear mask, using only the standard library.

RGB stores sparse dust, cleaning arcs and fine hairlines. The glass shader fades
these towards the central sightline and projects them in the same physical space
at both LODs. No normal perturbation or screen-space distortion is introduced.
"""

import argparse
import math
from pathlib import Path
import random
import struct
import zlib


def generate(destination, size=512):
    rng = random.Random(42403)
    pixels = [0.0] * (size * size * 3)

    def dot(x, y, radius, channel, strength):
        for j in range(max(0, int(y - radius - 1)), min(size, int(y + radius + 2))):
            for i in range(max(0, int(x - radius - 1)), min(size, int(x + radius + 2))):
                distance = math.hypot(i + 0.5 - x, j + 0.5 - y)
                weight = max(0.0, min(1.0, radius + 0.5 - distance))
                index = (j * size + i) * 3 + channel
                pixels[index] = max(pixels[index], strength * weight)

    for _ in range(1100):
        dot(rng.random() * size, rng.random() * size, rng.uniform(0.25, 0.7), 0,
            rng.uniform(0.10, 0.42))

    # Broken, low-contrast cleaning arcs; the shader keeps the central view clear.
    for _ in range(62):
        radius = rng.uniform(0.55, 1.4) * size
        start = rng.uniform(0.4, 1.2)
        length = rng.uniform(0.08, 0.45)
        strength = rng.uniform(0.10, 0.35)
        for k in range(max(2, int(radius * length * 2))):
            angle = start + k / (radius * 2)
            dot(size * 0.18 + math.cos(angle) * radius,
                -size * 0.34 + math.sin(angle) * radius, 0.38, 1, strength)

    for _ in range(48):
        x, y = rng.random() * size, rng.random() * size
        angle, length = rng.uniform(0, math.pi), rng.uniform(2, 11)
        strength = rng.uniform(0.08, 0.22)
        for k in range(int(length * 2)):
            dot(x + math.cos(angle) * k * 0.5, y + math.sin(angle) * k * 0.5,
                0.32, 2, strength)

    data = bytes(round(min(1.0, max(0.0, value)) * 255) for value in pixels)
    raw = b''.join(b'\0' + data[row * size * 3:(row + 1) * size * 3] for row in range(size))

    def chunk(kind, value):
        return (struct.pack('>I', len(value)) + kind + value
                + struct.pack('>I', zlib.crc32(kind + value) & 0xffffffff))

    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_bytes(b'\x89PNG\r\n\x1a\n'
                           + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 2, 0, 0, 0))
                           + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=Path(__file__).resolve().parents[2]
                        / 'Assets/424 3D Model/Car Onshape 2026/Materials/GlassRaceWear.png')
    args = parser.parse_args()
    generate(args.output)
    print(args.output)
