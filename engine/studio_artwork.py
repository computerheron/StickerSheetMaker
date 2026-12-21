"""Optional artwork outlines for Studio imports.

The caller has already verified the frame and maps these pixel positions to
the page. A clip rectangle or document thumbnail is never a source of ink.
"""
import io
import math
import struct
import zlib

import numpy as np
from PIL import Image, ImageFilter

import paint
import studio3 as s


def _resources(data):
    """Index the length-delimited image references. Never scan for image magic."""
    n = len(data)
    if n < 17 or data[0] != 1:
        return {}
    size, last = struct.unpack_from('<QQ', data, 1)
    if size != n - 1 or last >= 256:
        return {}
    result = {}
    pos = 17
    for _ in range(last + 1):
        if pos + 48 > n:
            return {}
        length, key_len = struct.unpack_from('<QQ', data, pos)
        # Studio also stores filename-based resource references.
        if not 1 <= key_len <= 260 or length < 16 + key_len + 65 or pos + length > n:
            return {}
        key = data[pos+16:pos+16+key_len]
        if key in result:
            return {}
        result[key] = pos, pos + length
        pos += length
    return result if pos == n else {}


def resource(data, entry, key):
    """Validate the reference, dimensions and bounded payload of one placed image."""
    start, stop = entry
    info = start + 16 + len(key)
    if data[start+16:info] != key or info + 65 > stop:
        raise ValueError('Invalid Studio image reference.')
    header, name_size = struct.unpack_from('<QQ', data, info)
    offset = info + header
    if header != name_size + 65 or offset + 16 > stop:
        raise ValueError('Invalid Studio image metadata.')
    size = struct.unpack_from('<QQ', data, info + 16 + name_size)
    length = struct.unpack_from('<Q', data, offset)[0]
    if offset + length + 16 != stop or length < 33:
        raise ValueError('Invalid Studio image size.')
    encoded = data[offset+8:offset+8+length]
    if encoded.startswith(b'\xff\xd8\xff') and encoded.endswith(b'\xff\xd9'):
        return size, encoded, 'JPEG'
    if (not encoded.startswith(b'\x89PNG\r\n\x1a\n') or not encoded.endswith(b'IEND\xaeB\x60\x82')
            or size != struct.unpack_from('>II', encoded, 16)):
        raise ValueError('Invalid Studio image.')
    return size, encoded, 'PNG'


def _outline(alpha, scale):
    # Keep the original canvas origin, including any fully transparent margins.
    # Sampling at pixel centers puts the half-opacity boundary on pixel edges.
    w, h = alpha.size
    if min(w, h) < 3 or max(w, h) * scale > 305:
        return []
    low, high = alpha.getextrema()
    if high < 128 or low >= 128:
        return []
    alpha.thumbnail((2400, 2400), Image.Resampling.LANCZOS)
    sx, sy = w * scale / alpha.width, h * scale / alpha.height
    visible = np.asarray(alpha) >= 128
    if visible[[0, -1]].all() and visible[:, [0, -1]].all():
        # A transparent hole in an otherwise opaque rectangle does not
        # establish an outside silhouette distinct from the placement frame.
        return []
    # Limit noisy images before constructing connected components or traces.
    changes = (np.count_nonzero(visible[1:] != visible[:-1]) +
               np.count_nonzero(visible[:, 1:] != visible[:, :-1]))
    if not 0 < changes <= 40000:
        return []
    softened = alpha.filter(ImageFilter.GaussianBlur(min(1.5, max(.45, .035 / max(sx, sy)))))
    field = np.pad(np.asarray(softened, dtype=np.float32), 1)
    try:
        raw = (s._level_ring(field, 127.5) - .5) * [sx, sy]
    except ValueError:
        # Keep detached artwork on the same piece. Use Sheet Maker's support
        # rule with a sub-step trace allowance and no sticker border.
        if not 2 <= len(s._art_regions(visible)) <= 16:
            return []
        image = Image.merge('LA', (Image.new('L', alpha.size), alpha))
        width, height = w * scale, h * scale
        bridge = .180 * 25.4
        links = s._support_anchors(image, width, height, bridge)
        raw = s._trace_inner(image, width, height, links, bridge, .015)
    # The curve is already sampled at subpixel resolution. Bound the chord
    # deviation to 0.04 mm, slightly less than the 0.05 mm device step.
    factor = .15 / .04
    ring = paint._simplify(np.vstack((raw, raw[0])) * factor)[:-1] / factor
    if not 3 <= len(ring) <= 2048 or not s.outline_is_simple(ring):
        return []
    return [ring / scale]


class Artwork:
    """Cache the edge once for repeated copies of the same placed PNG."""
    def __init__(self, resources):
        self.resources = resources
        self.entries = _resources(resources)
        self.cache = {}
        self.pixel_budget = 40_000_000

    def edges(self, key, width, height, physical_scale=.1):
        if key not in self.entries or not math.isfinite(physical_scale) or physical_scale <= 0:
            return []
        ident = key, width, height, round(physical_scale, 7)
        if ident in self.cache:
            return self.cache[ident]
        if (min(width, height) < 1 or max(width, height) > 32768 or
                width * height > self.pixel_budget or len(self.cache) >= 32):
            return []
        self.cache[ident] = []
        self.pixel_budget -= width * height
        try:
            size, png, kind = resource(self.resources, self.entries[key], key)
            if kind != 'PNG' or size != (width, height):
                return []
            with Image.open(io.BytesIO(png), formats=['PNG']) as image:
                if (image.size != size or image.is_animated or
                        ('A' not in image.getbands() and 'transparency' not in image.info)):
                    return []
                image.verify()
            with Image.open(io.BytesIO(png), formats=['PNG']) as image:
                alpha = (image if 'A' in image.getbands() else image.convert('RGBA')).getchannel('A')
            self.cache[ident] = _outline(alpha, physical_scale)
        except (ValueError, OSError, SyntaxError, OverflowError, struct.error, zlib.error, Image.DecompressionBombError):
            # Optional artwork must never prevent access to actual vector paths.
            return []
        return self.cache[ident]
