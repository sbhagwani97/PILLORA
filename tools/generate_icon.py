"""
Generates PILLORA's crisp multi-resolution app/tray icon (pillora.ico) with pure Python stdlib.
Design: dark ink rounded capsule badge with coral + mint indicator dots (matching the PILLORA brand mark).
"""
import math
import os
import struct
import zlib

OUT_PATH = os.path.join(
    os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
    "src", "Pillora", "Assets", "pillora.ico",
)


def render_rgba(size: int) -> bytes:
    buf = bytearray(size * size * 4)
    cx = size * 0.5
    cy = size * 0.5
    # Pill capsule centered horizontally
    hw = size * 0.41
    hh = size * 0.24
    r = hh
    dot_r = size * 0.072
    dot_l_x = cx - size * 0.19
    bar_l = cx - size * 0.04
    bar_r = cx + size * 0.24
    bar_hh = size * 0.068

    def sdf_capsule(px, py, x0, x1, y0, rad):
        qx = max(x0, min(x1, px))
        return math.hypot(px - qx, py - y0) - rad

    for y in range(size):
        for x in range(size):
            px, py = x + 0.5, y + 0.5
            # Outer pill body
            d_body = sdf_capsule(px, py, cx - hw + r, cx + hw - r, cy, r)
            alpha = max(0.0, min(1.0, 0.5 - d_body))
            if alpha <= 0.0:
                continue

            # Dark ink gradient fill
            t = max(0.0, min(1.0, (py - (cy - hh)) / (2.0 * hh)))
            cr = 26 * (1 - t) + 12 * t
            cg = 30 * (1 - t) + 15 * t
            cb = 42 * (1 - t) + 22 * t

            # Subtle coral-mint rim highlight
            rim = max(0.0, 1.0 - abs(d_body + 1.0) / max(1.0, size * 0.035))
            if d_body > -max(1.6, size * 0.065):
                u = (px - (cx - hw)) / (2.0 * hw)
                rr = 255 * (1 - u) + 52 * u
                rg = 107 * (1 - u) + 211 * u
                rb = 87 * (1 - u) + 153 * u
                cr = cr * (1 - 0.55 * rim) + rr * (0.55 * rim)
                cg = cg * (1 - 0.55 * rim) + rg * (0.55 * rim)
                cb = cb * (1 - 0.55 * rim) + rb * (0.55 * rim)

            # Left coral dot
            d_dot = math.hypot(px - dot_l_x, py - cy) - dot_r
            a_dot = max(0.0, min(1.0, 0.5 - d_dot))
            if a_dot > 0:
                cr = cr * (1 - a_dot) + 255 * a_dot
                cg = cg * (1 - a_dot) + 107 * a_dot
                cb = cb * (1 - a_dot) + 87 * a_dot

            # Right mint capsule bar
            d_bar = sdf_capsule(px, py, bar_l, bar_r, cy, bar_hh)
            a_bar = max(0.0, min(1.0, 0.5 - d_bar))
            if a_bar > 0:
                cr = cr * (1 - a_bar) + 52 * a_bar
                cg = cg * (1 - a_bar) + 211 * a_bar
                cb = cb * (1 - a_bar) + 153 * a_bar

            idx = (y * size + x) * 4
            buf[idx] = int(max(0, min(255, cr)))
            buf[idx + 1] = int(max(0, min(255, cg)))
            buf[idx + 2] = int(max(0, min(255, cb)))
            buf[idx + 3] = int(max(0, min(255, alpha * 255)))
    return bytes(buf)


def encode_png(size: int, rgba: bytes) -> bytes:
    def chunk(tag: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    raw = bytearray()
    stride = size * 4
    for y in range(size):
        raw.append(0)
        raw.extend(rgba[y * stride : (y + 1) * stride])

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")


def write_ico(path: str, sizes: list[int]) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    pngs = [encode_png(s, render_rgba(s)) for s in sizes]
    header = struct.pack("<HHH", 0, 1, len(sizes))
    offset = 6 + 16 * len(sizes)
    entries = bytearray()
    for s, data in zip(sizes, pngs):
        w = 0 if s >= 256 else s
        entries.extend(struct.pack("<BBBBHHII", w, w, 0, 0, 1, 32, len(data), offset))
        offset += len(data)
    with open(path, "wb") as f:
        f.write(header)
        f.write(entries)
        for data in pngs:
            f.write(data)
    print(f"Generated {path} ({', '.join(f'{s}x{s}' for s in sizes)})")


if __name__ == "__main__":
    write_ico(OUT_PATH, [16, 24, 32, 48, 64, 256])
