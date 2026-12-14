"""Generates assets/brand/smartbeam.ico (multi-size) without third-party packages.

Design: graphite rounded square, cyan headlamp beam wedge with a stepped (elbow) cut-off line.
Usage: python scripts/make-icon.py <output.ico>
"""
import struct
import sys
import zlib


def png(w, h, rgba):
    raw = b"".join(b"\x00" + bytes(rgba[y * w * 4:(y + 1) * w * 4]) for y in range(h))
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def draw(n):
    px = [0] * (n * n * 4)
    r = n * 0.18
    for y in range(n):
        for x in range(n):
            # rounded square mask
            cx = min(max(x + 0.5, r), n - r)
            cy = min(max(y + 0.5, r), n - r)
            d = ((x + 0.5 - cx) ** 2 + (y + 0.5 - cy) ** 2) ** 0.5
            a = max(0.0, min(1.0, r - d + 0.5))
            if a <= 0:
                continue
            u, v = (x + 0.5) / n, (y + 0.5) / n
            col = (34, 38, 43)
            # lamp disc
            if (u - 0.24) ** 2 + (v - 0.5) ** 2 < 0.012:
                col = (230, 250, 255)
            # beam wedge with elbow cut-off: flat at v=0.5 left part, kick-up after u=0.62
            cut = 0.5 if u < 0.62 else 0.5 - (u - 0.62) * 0.55
            if 0.3 < u < 0.9 and cut - 0.0 <= v <= 0.5 + (u - 0.3) * 0.55:
                t = (u - 0.3) / 0.6
                col = (int(0 + 60 * t), int(200 - 40 * t), int(230 - 30 * t))
            if 0.3 < u < 0.9 and abs(v - cut) < max(0.012, 1.2 / n):
                col = (255, 255, 255)
            i = (y * n + x) * 4
            px[i:i + 4] = [col[0], col[1], col[2], int(255 * a)]
    return png(n, n, px)


def main(out):
    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = [draw(s) for s in sizes]
    header = struct.pack("<HHH", 0, 1, len(sizes))
    offset = 6 + 16 * len(sizes)
    entries = b""
    for s, data in zip(sizes, images):
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    with open(out, "wb") as f:
        f.write(header + entries + b"".join(images))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "smartbeam.ico")
