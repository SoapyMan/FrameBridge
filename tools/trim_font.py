#!/usr/bin/env python3
"""Makes a TrueType font smaller for the VR banners: keeps the outlines of the
characters they can show and the tables that drawing needs.

    python3 trim_font.py <font.ttf> <smaller.ttf>

Glyphs keep their numbers, those left out just become empty."""
import struct, sys

# Latin with its European letters, Greek, Cyrillic, dashes, quotes, €, №, ™, arrows.
RANGES = [(0x20, 0x17F), (0x370, 0x3FF), (0x400, 0x4FF), (0x2010, 0x2044), (0x20AC, 0x20AC), (0x2116, 0x2122), (0x2190, 0x2193)]
TABLES = ["GPOS", "cmap", "glyf", "head", "hhea", "hmtx", "kern", "loca", "maxp"]


def characters(cmap):
    """{character: glyph} of the font's Unicode table (format 4)."""
    for i in range(struct.unpack_from(">H", cmap, 2)[0]):
        platform, encoding, at = struct.unpack_from(">HHI", cmap, 4 + 8 * i)
        if (platform, encoding) == (3, 1) and struct.unpack_from(">H", cmap, at)[0] == 4:
            break
    else:
        sys.exit("no format 4 character table")
    count = struct.unpack_from(">H", cmap, at + 6)[0] // 2
    ends, starts, deltas, offsets = (at + 14 + 2 * count * k + (2 if k else 0) for k in range(4))
    found = {}
    for i in range(count):
        end, start, delta, offset = (struct.unpack_from(">H", cmap, base + 2 * i)[0] for base in (ends, starts, deltas, offsets))
        for char in range(start, end + 1):
            glyph = char
            if offset:
                glyph = struct.unpack_from(">H", cmap, offsets + 2 * i + offset + 2 * (char - start))[0]
                if not glyph:
                    continue
            if char != 0xFFFF:
                found[char] = (glyph + delta) & 0xFFFF
    return found


def parts(outline):
    """The glyphs a composite one is made of."""
    if len(outline) < 10 or struct.unpack_from(">h", outline)[0] >= 0:
        return
    at, more = 10, True
    while more:
        flags, glyph = struct.unpack_from(">HH", outline, at)
        yield glyph
        at += 4 + (4 if flags & 1 else 2) + (2 if flags & 8 else 4 if flags & 0x40 else 8 if flags & 0x80 else 0)
        more = flags & 0x20


def main(source, target):
    font = open(source, "rb").read()
    tables = {}
    for i in range(struct.unpack_from(">H", font, 4)[0]):
        tag, _, at, size = struct.unpack_from(">4sIII", font, 12 + 16 * i)
        tables[tag.decode()] = font[at:at + size]
    glyphs = struct.unpack_from(">H", tables["maxp"], 4)[0]
    if struct.unpack_from(">h", tables["head"], 50)[0]:
        offsets = struct.unpack(f">{glyphs + 1}I", tables["loca"][:4 * glyphs + 4])
    else:
        offsets = [2 * half for half in struct.unpack(f">{glyphs + 1}H", tables["loca"][:2 * glyphs + 2])]
    outlines = [tables["glyf"][a:b] for a, b in zip(offsets, offsets[1:])]

    known = characters(tables["cmap"])
    waiting = [0] + [known[char] for low, high in RANGES for char in range(low, high + 1) if char in known]
    kept = set()
    while waiting:
        glyph = waiting.pop()
        if glyph not in kept:
            kept.add(glyph)
            waiting.extend(parts(outlines[glyph]))
    glyf, loca = b"", [0]
    for number, outline in enumerate(outlines):
        if number in kept:
            glyf += outline + b"\0" * (-len(outline) % 4)
        loca.append(len(glyf))
    tables["glyf"] = glyf
    tables["loca"] = struct.pack(f">{len(loca)}I", *loca)
    head = bytearray(tables["head"])
    struct.pack_into(">I", head, 8, 0)
    struct.pack_into(">h", head, 50, 1)
    tables["head"] = bytes(head)

    tags = [tag for tag in TABLES if tag in tables]
    power = 1 << (len(tags).bit_length() - 1)
    out = struct.pack(">IHHHH", 0x10000, len(tags), power * 16, power.bit_length() - 1, (len(tags) - power) * 16)
    at, body = len(out) + 16 * len(tags), b""
    for tag in tags:
        data = tables[tag]
        padded = data + b"\0" * (-len(data) % 4)
        checksum = sum(struct.unpack(f">{len(padded) // 4}I", padded)) & 0xFFFFFFFF
        out += struct.pack(">4sIII", tag.encode(), checksum, at + len(body), len(data))
        body += padded
    open(target, "wb").write(out + body)
    print(f"{target}: {len(font)} -> {len(out + body)} bytes, {len(kept)} glyphs of {glyphs}")


main(*sys.argv[1:])
