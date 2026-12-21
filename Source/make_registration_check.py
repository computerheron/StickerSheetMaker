"""Generate calibration sheets for 12-inch square and US Letter stock on Windows."""
import argparse
from functools import lru_cache
import os
from pathlib import Path
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'engine'))
import studio3 as s


FILE = ROOT / 'Examples' / 'Registration-Check.studio3'
LETTER_FILE = ROOT / 'Examples' / 'Registration-Check-Letter.studio3'
FILES = {'12x12': FILE, 'letter': LETTER_FILE}

# Scale centers and longitudinal pitch adapt to the available cut length.
# The vertical rise remains 0.05 mm per tick on both sizes.
def scale_layout(paper):
    return {'12x12': (1.50*25.4, 1.375), 'letter': (25.4, .94)}[paper]


DPI = 720
PPM = DPI / 25.4
STEP = 0.05
LIMIT = 20
INK, GRAY = '#1c334c', '#43566b'
X, Y = '#007268', '#345cba'


@lru_cache(None)
def font(points, bold):
    face = 'segoeuib.ttf' if bold else 'segoeui.ttf'
    return ImageFont.truetype(str(Path(os.environ['WINDIR']) / 'Fonts' / face),
                              round(points * DPI / 72))


def tile(paper='12x12'):
    """The vertical cut measures X. The horizontal cut measures Y.

    A cut displaced +0.05 mm crosses the ramp one pitch from its center,
    i.e. one tick in the indicated direction. The two scales on each axis
    have the same slope, so no reading needs to be reversed.
    """
    radius, pitch = scale_layout(paper)
    side = s.cross_layout(paper)[2]
    size = round(side * DPI)
    # The five transparent tiles interlock. Only the ink is opaque.
    im = Image.new('RGBA', (size, size), (255,255,255,0))
    pen = ImageDraw.Draw(im)

    def xy(x, y):
        return round(x * PPM + size/2 - .5), round(y * PPM + size/2 - .5)

    def label(x, y, text, pt=9, color=INK, bold=True):
        pen.text(xy(x, y), text, fill=color, font=font(pt, bold), anchor='mm')

    # Integrate coverage across each pixel along the transverse axis to
    # avoid a staircase bias at the center of a two-pixel printed line.
    width, height = round(2 * (LIMIT + .5) * pitch * PPM), round(4 * PPM)
    width += width % 2
    height += height % 2
    along = np.arange(width) + .5 - width/2
    across = np.arange(height) + .5 - height/2
    distance = np.abs(across[:, None] - along * STEP / pitch)
    coverage = np.clip(.5 + .035 * PPM - distance, 0, 1)
    ramp = Image.fromarray(np.rint(255 * (1 - coverage)).astype('uint8')).convert('RGB')
    center = size//2
    for sign in [-1, 1]:
        # Two matching scales per axis. With the paper upright a rightward
        # error reads positive on BOTH green scales. Down is positive on blue.
        along_center = center + sign * round(radius * PPM)
        im.paste(ramp, (along_center - width//2, center - height//2))
        im.paste(ramp.transpose(Image.Transpose.TRANSPOSE),
                 (center - height//2, along_center - width//2))
        for j in range(-LIMIT, LIMIT + 1):
            u, v = sign * radius + j * pitch, j * STEP
            major = j % 5 == 0
            length = .85 if j == 0 else .60 if major else .30
            weight = 4 if j == 0 else 3 if major else 2
            for d in [-1, 1]:
                a, b = v + d * .105, v + d * length
                pen.line([xy(u, a), xy(u, b)], fill=Y, width=weight)
                pen.line([xy(a, u), xy(b, u)], fill=X, width=weight)
            if j % 10 == 0:
                value = f'{j:+d}' if j else '0'
                label(u, 3.7, value, 6.4, Y if j == 0 else INK)
                label(-4.3, u, value, 6.4, X if j == 0 else INK)
        for delta, text in [(-15*pitch, 'UP'), (0, 'Y'), (15*pitch, 'DOWN')]:
            label(radius * sign + delta, -4.4, text, 7, Y)
        for delta, text in [(-15*pitch, 'LEFT'), (0, 'X'), (15*pitch, 'RIGHT')]:
            label(6.6, radius * sign + delta, text, 7, X)
    # Keep labels away from both stroke axes and neighboring scales.
    if paper == 'letter':
        label(-25, -26, 'Read the cut at', 8.5, INK)
        label(-25, -22, 'each black line.', 8.5, INK)
        label(25, 22, '1 tick = 0.05 mm', 8, GRAY, False)
        label(25, 26, '(about 0.002 in)', 8, GRAY, False)
    else:
        label(-36, -29, 'Read the cut where it', 8.5, INK)
        label(-36, -25, 'crosses each black line.', 8.5, INK)
        label(36, 25, '1 tick = 0.05 mm of error', 8, GRAY, False)
        label(36, 29, '(about 0.002 in)', 8, GRAY, False)
    return im


def build(paper='12x12'):
    centers, arm, side = s.cross_layout(paper)
    art = tile(paper)
    resource, key = s.bitmap_resource(art)
    width = side * 25.4
    poses, paths, items, records = [], [], [], []
    for n, (cx, cy) in enumerate(centers, 1):
        x, y = cx * 25.4, cy * 25.4
        bx, by = x - width/2, y - width/2
        poses.append((0, bx, by))
        lines = s.registration_cross(cx, cy, arm)
        name, serial = f'Registration cross {n}', 3000000 + 4*n
        cut = (lines, None, '#0000FF', name + ' axes', 'all')
        marks = s.bitmap_record(key, bx, by, width, width, name + ' scale',
                                serial + 3, pixel_size=art.size)
        records.append(s.group_record([s.record(*cut, serial + 1), marks], name, serial))
        items.extend([cut, (None, None, None, name + ' scale', 'ignore')])
        paths.append(([], [np.asarray(nodes)[:, :2] for _, nodes in lines]))
    options = dict(draw_perimeter=False, draw_dot=True, red_kiss=True, paper=paper)
    thumb = s._sticker_preview(art, width, width, poses, paths, **options)
    return s._assemble(items, thumb, s.DUAL, records=records, resource=resource,
                       blue_settings=(16, 8, 1), **options)



if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--paper', choices=FILES, help='Choose one sheet size. The default builds both.')
    args = parser.parse_args()
    for paper in ([args.paper] if args.paper else FILES):
        path = FILES[paper]
        path.write_bytes(build(paper))
        print(f'Created {path.name}')
