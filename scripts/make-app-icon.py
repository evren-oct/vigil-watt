#!/usr/bin/env python3
"""生成 VigilWatt 程序图标（K2 SVG，依赖 Node.js 和 sharp）。
    python scripts/make-app-icon.py
    python scripts/make-app-icon.py --preview out.png
"""

from __future__ import annotations

import argparse
import os
import struct
import zlib
import subprocess
from functools import lru_cache
from pathlib import Path

SOURCE = Path(__file__).resolve().parents[1] / "src/VigilWatt.App/Assets/island-k2.svg"


@lru_cache(maxsize=None)
def render(size):
    raw = subprocess.check_output([
        "node", "-e",
        """require('sharp')(process.argv[1]).resize(Number(process.argv[2]))
           .ensureAlpha().raw().toBuffer().then(data => process.stdout.write(data));""",
        str(SOURCE), str(size)
    ])
    pixels = list(struct.iter_unpack("4B", raw))
    if len(pixels) != size * size:
        raise ValueError("Invalid K2 raster size")
    return [pixels[i:i + size] for i in range(0, len(pixels), size)]


def encode_png(rows):
    h = len(rows)
    w = len(rows[0])
    raw = bytearray()
    for row in rows:
        raw.append(0)
        for r, g, b, a in row:
            raw += bytes((r, g, b, a))

    def chunk(tag, data):
        return (struct.pack(">I", len(data)) + tag + data
                + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF))

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr)
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))


def encode_dib(rows):
    h = len(rows)
    w = len(rows[0])
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    xor = bytearray()
    for row in reversed(rows):                    # DIB 自下而上
        for r, g, b, a in row:
            xor += bytes((b, g, r, a))
    mask_row = ((w + 31) // 32) * 4
    and_mask = bytes(mask_row * h)                # 32 位图标：透明由 alpha 决定，AND 掩码全 0
    return header + bytes(xor) + and_mask


def build_ico(sizes):
    images = []
    for size in sizes:
        rows = render(size)
        data = encode_png(rows) if size >= 64 else encode_dib(rows)
        images.append((size, data))

    out = bytearray(struct.pack("<HHH", 0, 1, len(images)))
    offset = 6 + 16 * len(images)
    for size, data in images:
        d = 0 if size >= 256 else size
        out += struct.pack("<BBBBHHII", d, d, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in images:
        out += data
    return bytes(out)


def build_preview(sizes, scale=4, pad=8):
    """把各尺寸按 scale 放大后横向拼成一张预览 PNG，便于肉眼检查。"""
    cells = []
    for size in sizes:
        rows = render(size)
        big = [[rows[y // scale][x // scale] for x in range(size * scale)]
               for y in range(size * scale)]
        cells.append(big)

    total_w = sum(len(c[0]) for c in cells) + pad * (len(cells) + 1)
    total_h = max(len(c) for c in cells) + pad * 2
    canvas = [[(0, 0, 0, 0)] * total_w for _ in range(total_h)]
    xoff = pad
    for cell in cells:
        for y, row in enumerate(cell):
            canvas[y + pad][xoff:xoff + len(row)] = row
        xoff += len(cell[0]) + pad
    return encode_png(canvas)


def main():
    ap = argparse.ArgumentParser()
    here = os.path.dirname(os.path.abspath(__file__))
    default_out = os.path.join(here, "..", "src", "VigilWatt.App", "Assets", "VigilWatt.ico")
    ap.add_argument("-o", "--out", default=os.path.normpath(default_out))
    ap.add_argument("--preview", help="额外输出一张放大预览 PNG")
    args = ap.parse_args()

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    ico = build_ico(sizes)
    os.makedirs(os.path.dirname(args.out), exist_ok=True)
    with open(args.out, "wb") as f:
        f.write(ico)
    print(f"已写出 {args.out}（{len(ico)} 字节，{len(sizes)} 种尺寸）")

    if args.preview:
        with open(args.preview, "wb") as f:
            f.write(build_preview(sizes))
        print(f"预览图 {args.preview}")


if __name__ == "__main__":
    main()
