"""One registration model for Studio previews, print rasters and cutter jobs.

Coordinates in the file are millimetres. Keep them at full precision for
printing and round only the cutter job to the 0.05 mm hardware grid.
"""
import struct

SUPPORTED = ((12., 12.), (8.5, 11.), (11., 8.5))


def style(value):
    if value not in ('classic', '5a'):
        raise ValueError('Unknown registration style.')
    return value


def _end(data, pos, limit):
    if not (0 <= pos <= limit - 5 and data[pos] == 1):
        raise ValueError('Unexpected Studio block.')
    stop = pos + 1 + struct.unpack_from('<I', data, pos + 1)[0]
    if not pos + 5 <= stop <= limit:
        raise ValueError('Studio block outside its parent.')
    return stop


def _record(doc, width_in, height_in):
    """Read from section zero or its bounded preview prefix. Unknown means no overlay."""
    try:
        if doc[:13] != b'silhouette05;' or doc[13] != 1:
            return []
        limit = min(len(doc), 14 + struct.unpack_from('<I', doc, 14)[0])
        page = _end(doc, 18, limit)
        stop = _end(doc, page, limit)
        w, h = struct.unpack_from('<2f', doc, page + 46)
        if not (1 <= w <= 25400 and 1 <= h <= 25400 and
                abs(width_in * 25.4 - w) < .003 and abs(height_in * 25.4 - h) < .003):
            return []

        # Walk the mat records and the variable-length paper identifier.
        # The same media extents persist when Studio disables registration.
        pos = page + 86
        for _ in range(3):
            pos = _end(doc, pos, stop)
        paper = pos + 26
        reg = paper + 4 + struct.unpack_from('<I', doc, paper)[0]
        end = _end(doc, reg, stop)
        if end - reg < 56 or doc[reg+47:reg+56] != b'\x05\x00\x00\x00media':
            return []
        kind = struct.unpack_from('<BIBI', doc, reg+5)
        if kind == (1, 4, 0, 2):
            native = '5a'
        elif kind in ((1, 3, 0, 1), (1, 3, 1, 1)):
            native = 'classic'
        else:
            return []
        arm, stroke = struct.unpack_from('<2f', doc, reg+15)
        left, top, right, bottom = struct.unpack_from('<4f', doc, reg+31)
        half = stroke * .5
        if not (0 < stroke <= arm and half <= left < right <= w - half and
                half <= top < bottom <= h - half and
                2 * arm < min(right - left, bottom - top)):
            return []
        return native, arm, stroke, left, top, right, bottom
    except (IndexError, TypeError, ValueError, struct.error, OverflowError):
        return []


def layout(doc, width_in, height_in, registration=None):
    """Keep custom page insets when selecting the attached machine's marks."""
    source = _record(doc, width_in, height_in)
    native = source[0] if source else '5a'
    kind = native if registration is None else style(registration)
    result = dict(width_in=width_in, height_in=height_in, registration=kind,
                  marks=[], arm_steps=0, stroke_steps=0, cross_arm=0, registered=False)
    rects = []
    if not source:
        return result, rects
    _, arm, stroke, left, top, right, bottom = source
    half = stroke*.5
    if kind == 'classic' and min(right-left, bottom-top) <= 5 + arm + half:
        return result, rects
    for x, dx in ((left, arm), (right, -arm)):
        for y, dy in ((top, arm), (bottom, -arm)):
            if kind == 'classic':
                if x == left and y == top:
                    rects.extend((x, y, 5., 5.))
                    continue
                if x == right and y == bottom:
                    continue
            rects.extend((min(x, x+dx)-half, y-half, arm+stroke, stroke,
                          x-half, min(y, y+dy)-half, stroke, arm+stroke))

    a, b, c, d = (round(v*20) for v in (left, top, right, bottom))
    points = [[a, b], [c, b], [a, d]]
    if kind == '5a':
        points.append([c, d])
    length, weight = round(arm*20), round(stroke*20)
    margins = min(a, b, round(width_in*508)-c, round(height_in*508)-d)
    supported = ((width_in, height_in) in SUPPORTED and margins >= 100
                 and 100 <= length <= 500 and 2 <= weight <= 20
                 and 2*length + weight < min(c-a, d-b))
    result.update(marks=points, arm_steps=length, stroke_steps=weight, registered=supported)
    return result, rects


def overlay(doc, width_in, height_in, registration=None):
    """Return marks in fractional coordinates for rectangular Studio previews."""
    data, rects = layout(doc, width_in, height_in, registration)
    scale = (width_in*25.4, height_in*25.4)
    data['studio_marks'] = [v / scale[i%2] for i,v in enumerate(rects)]
    return data


def read_doc(doc, width_in, height_in, registration=None):
    return overlay(doc, width_in, height_in, registration)['studio_marks']


def read(blob, width_in, height_in, registration=None):
    """Read the mark overlay from a complete Studio project without reading images."""
    try:
        if len(blob) < 1024 or blob[:13] != b'silhouette05;':
            return []
        lengths = struct.unpack_from('<123Q', blob, 16)
        if sum(lengths) != len(blob) - 1024:
            return []
        return read_doc(memoryview(blob)[1024:1024+lengths[0]], width_in, height_in, registration)
    except (TypeError, ValueError, struct.error, OverflowError):
        return []
