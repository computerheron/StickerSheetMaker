"""Front editor scene in physical page coordinates.

One cleaned bitmap and both curve families are shared by every copy of a
design. The optional fifth pose value scales those local coordinates before
clockwise rotation about (0,0) and translation in mm. No rear drawing here.
"""
import base64
import hashlib
from io import BytesIO
import math

from PIL import Image

import studio3 as s
import studio_marks


def preview_limit(count):
    # Bound aggregate thumbnail data in the worker's JSON response when
    # dozens of distinct high-resolution designs share a page.
    return min(420, math.isqrt(2_000_000 // count))


def shape(design, limit=420):
    image = design.image
    if max(image.size) > limit:
        ratio = limit / max(image.size)
        extent = tuple(max(1, round(n * ratio)) for n in image.size)
        image = image.resize(extent, Image.Resampling.LANCZOS, reducing_gap=2.)
    encoded = BytesIO()
    image.save(encoded, 'PNG', compress_level=1)

    def rings(family):
        # Preserve all holes and the outside outline even when turned off
        # for cutting. Only the actual enabled strokes are drawn on front.
        return [s.flatten_outline(path, .003).round(5).ravel().tolist() for path in family]

    outer = rings(design.outer)
    return dict(width=design.width, height=design.height, outer=outer[0],
                inner_paths=rings(design.inner), outer_paths=outer,
                draw_inner=design.draw_inner, draw_outer=design.draw_outer,
                png=base64.b64encode(encoded.getvalue()).decode('ascii'))


def _marks(paper, registration):
    # Keep a pattern available to the independent Back cut switch, even
    # when the front has None selected. Registration controls visibility.
    style = '5a' if registration == 'none' else registration
    doc = s.BASE_DOC[:79] + s.page_record(paper, style)
    _, rects = studio_marks.layout(doc, *s.page_inches(paper))
    strokes = []
    for i in range(0, len(rects), 4):
        x, y, w, h = rects[i:i+4]
        if w == h:
            strokes.append([x, y, x+w, y+h, 0.])  # filled square
        else:
            thickness = min(w, h)
            pad = thickness * .5
            strokes.append([x+pad, y+pad, x+w-pad, y+h-pad, thickness])
    return strokes


def describe(shapes, paper, registration, gap_mm, project=None):
    wall, dot = s._sheet_guides(True, paper)
    lo, hi = wall.min(axis=0)+gap_mm, wall.max(axis=0)-gap_mm
    return dict(shapes=shapes, sheet_edge=wall.ravel().tolist(), dot_path=dot.ravel().tolist(),
                safe_area=lo.tolist()+hi.tolist(), marks=_marks(paper, registration),
                pair_id=hashlib.sha256(project).hexdigest() if project is not None else None)


def read_pose(p):
    if (not isinstance(p, (list, tuple)) or len(p) not in (4, 5) or
            any(type(v) not in (int, float) or not -1e8 < v < 1e8 for v in p) or
            p[0] != int(p[0])):
        raise ValueError('Invalid sticker position or rotation.')
    if len(p) == 5 and not .01 <= p[4] <= 100:
        raise ValueError('Invalid sticker scale.')
    return (int(p[0]), *p[1:])


def manual_poses(previous, counts):
    """Read exact per-copy poses. A bad edit must never silently repack."""
    if not isinstance(previous, (list, tuple)) or len(previous) != sum(counts):
        raise ValueError('Sticker counts have changed. Reopen the sheet editor.')
    remaining = list(counts)
    poses = []
    for p in previous:
        pose = read_pose(p)
        i = pose[0]
        if not (0 <= i < len(counts) and remaining[i]):
            raise ValueError('Sticker designs have changed. Reopen the sheet editor.')
        remaining[i] -= 1
        poses.append(pose)
    return poses
