"""Write a checked rear Studio project or a lossless, actual-size print PDF.

Input positions are already on the back, in inches from the top left. Neither
the compositor output nor the blue strokes are reflected here. No sticker
outlines are accepted or synthesized. Only the logo raster can supply art.
"""
import hashlib
import io
import json
import os
from pathlib import Path
import re
import struct
import sys
import tempfile
import zlib

import numpy as np
from PIL import Image

if __name__ == '__main__':
    sys.path.insert(0, str(Path(__file__).resolve().parent))
import studio3 as s
import studio_marks


NAME = 'Sheet Maker rear 1'
TAG = b'StickerRearV1\0'
BLUE = '#0000FF'


def _require(ok, why='Invalid rear project. Rebuild the rear sheet in Sheet Maker.'):
    if not ok:
        raise ValueError(why)


def _digest(doc, resource):
    value = hashlib.sha256(doc)
    value.update(resource)
    return value.hexdigest()


def _checked(points, paper, copies):
    """Check both original open segments and their rounded 0.05 mm moves."""
    _require(1 <= len(points) <= 2 * copies and np.isfinite(points).all(),
             'Choose up to two back cuts per sticker.')
    dimensions = np.array(s.page_inches(paper)) * 25.4
    _require(np.all(points >= 10 - .0001) and np.all(points <= dimensions - 10 + .0001),
             'A back cut extends outside the registration marks. Move it in and try again.')
    grid = np.rint(points * 20).astype(int)
    seen = set()
    for start, end in grid:
        key = tuple(sorted((tuple(start), tuple(end))))
        _require(key[0] != key[1] and key not in seen,
                 'A back cut is too short or exactly overlaps another one.')
        seen.add(key)


def read(sections):
    """Recognize only complete rear projects. Never guess from a file name.

    As with saved trim values, a PNG text record in the Studio thumbnail
    travels with the native file. It identifies the matching front and
    binds the rear layout to the original native document and bitmap table.
    """
    doc, resource, thumb = sections[:3]
    tagged = thumb.startswith(b'tEXt' + TAG, 37)
    if not tagged and NAME.encode() not in doc:
        return None
    _require(tagged and thumb.startswith(b'\x89PNG\r\n\x1a\n'))
    size = struct.unpack_from('>I', thumb, 33)[0]
    _require(len(TAG) < size <= 160)
    payload = thumb[41:41+size]
    _require(thumb.startswith(s._thumb_chunk(b'tEXt', payload), 33))
    match = re.fullmatch(rb'([1-9][0-9]{0,3});([0-9a-f]{64}|);([0-9a-f]{64})',
                         payload[len(TAG):])
    _require(match and match[3].decode() == _digest(doc, resource))
    copies = int(match[1])
    _require(copies <= 4096)
    paper = s.paper_of(doc)
    table = s.table_at(doc)
    pos = s.outline_at(doc)
    group = doc[pos:s.end(doc, pos)]
    fixtures = s._sheet_fixtures(doc)
    _require(fixtures <= {'red_dot'} and s.u(doc, table+5) ==
             s.u(s.BASE_DOC, 971) - len(s.FIXTURES) + len(fixtures) + 1)
    transform = s.end(group, 6)
    name, _ = s._read_string(group, s.end(group, transform+66+9))
    _require(name == NAME.encode() and group.startswith(s.pk('9f', 1,0,0,0,1,0,0,0,1), transform))
    records = s.group_children(group)
    _require(len(records) in (1, 2) and records[-1].startswith(s.cut_command('ignore'), 32)
             and s.bitmap_info(records[-1]) and not s._stroke(records[-1]))
    points = []
    if len(records) == 2:
        rec = records[0]
        tr = s.end(rec, 6)
        _require(rec[11] == 2 and s._stroke(rec) == BLUE and rec.startswith(s.cut_command('all'), 48)
                 and rec.startswith(s.pk('9f', 1,0,0,0,1,0,0,0,1), tr))
        start = 12 + s.u(rec, 12)
        stop = s.end(rec, tr+65)
        _require(stop-start < 1024*1024)
        curves = s.read_geometry(rec[tr+65:stop], False)
        _require(curves and curves == s.read_geometry(rec[start:tr], True))
        for closed, nodes in curves:
            _require(not closed and len(nodes) == 2 and not any(nodes[0][2:] + nodes[1][2:]))
            points.append([nodes[0][:2], nodes[1][:2]])
        _checked(np.asarray(points), paper, copies)
    _require(bool(points) == (s.registration_of(doc) != 'none'))
    return dict(side='rear', copies=copies, front_sha256=match[2].decode(), strokes=points)


def _plate(source, paper):
    """Remove empty margins without shifting the stored physical origin."""
    width, height = s.page_inches(paper)
    if source:
        with Image.open(source, formats=['PNG']) as im:
            _require(not im.is_animated and im.width*im.height <= 40_000_000
                     and im.width*height == im.height*width,
                     'The rear artwork must be a single PNG at the selected paper size.')
            # Only alpha can indicate an empty area. Pure black is valid ink.
            if im.mode != 'RGBA':
                im = im.convert('RGBA')
            box = im.getbbox()
            _require(box, 'No logo is visible on the rear page. Check its size and position.')
            pitch = width * 25.4 / im.width
            return im.crop(box), box[0]*pitch, box[1]*pitch, pitch
    # The native format requires a print-only frame even for cut-only jobs.
    return Image.new('RGBA', (1, 1)), width*12.7, height*12.7, 25.4/300


def _front(job, target, paper):
    pair = (job.get('pair_id') or '').lower()
    if job.get('front'):
        import print_proof
        path = Path(job['front'])
        _require(path.resolve() != target.resolve(), 'Save the rear under a different file name.')
        data = print_proof.read_blob(path)
        doc = s.sections(data)[0]
        _require(NAME.encode() not in doc and s.paper_of(doc) == paper,
                 'The matching front must have the same paper size as the rear.')
        actual = hashlib.sha256(data).hexdigest()
        _require(not pair or pair == actual, 'The front sheet changed. Generate the front again.')
        pair = actual
    _require(not pair or re.fullmatch('[0-9a-f]{64}', pair), 'Invalid matching front identifier.')
    return pair


def _studio(plate, paper, dot, registration, copies, points, blue, pair, dot_flip):
    import print_proof
    im, x, y, pitch = plate
    w, h = im.width*pitch, im.height*pitch
    resource, key = s.bitmap_resource(im)
    items, children = [], []
    if len(points):
        curves = [(False, [s._node(*a), s._node(*b)]) for a, b in points]
        items.append((curves, None, BLUE, 'Back cut', 'all'))
        children.append(s.record(*items[-1], 3000001))
    items.append((None, None, None, 'Rear logos', 'ignore'))
    children.append(s.bitmap_record(key, x, y, w, h, 'Rear logos', 3000002, pixel_size=im.size))
    options = dict(draw_perimeter=False, draw_dot=dot, dot_flip=dot_flip, red_kiss=True, paper=paper,
                   registration=registration)
    thumb = s._sticker_preview(im, w, h, [(0, x, y)], [([], points)], **options)
    blob = s._assemble(items, thumb, s.DUAL, records=[s.group_record(children, NAME, 3000000)],
                       resource=resource, blue_settings=blue, trims=[25], **options)
    sections = s.sections(blob)
    record = TAG + f'{copies};{pair};{_digest(*sections[:2])}'.encode('ascii')
    sections[2] = thumb[:33] + s._thumb_chunk(b'tEXt', record) + thumb[33:]
    blob = s._pack_project(sections)
    _require(len(blob) <= print_proof.MAX_BYTES, 'The rear project exceeds the 96 MB limit.')
    report = s.inspect_file(blob)
    inner, profiles = print_proof._profiles(sections)
    count, perimeter, saved_dot = print_proof._template(sections[0], inner)
    _require(inner and tuple(profiles[BLUE]) == tuple(blue) and count == 1
             and saved_dot == dot and not perimeter and report['paper'] == paper
             and report['registration'] == registration
             and report['cut_settings']['groups'][1]['contours'] == len(points))
    return blob


def _pdf(plate, paper, dot, registration, dot_flip):
    """One lossless RGB image and vector guides, one page at exactly 72 pt/in.

    The embedded runtime has Pillow but no reportlab. Pillow's RGB PDF writer
    converts images to JPEG. A small, fixed PDF structure preserves logo edges
    and avoids rounding the page or the positions of the registration marks.
    """
    im, x, y, pitch = plate
    width, height = (round(edge*72) for edge in s.page_inches(paper))
    rgb = Image.new('RGB', im.size, 'white')
    rgb.paste(im, mask=im.getchannel('A'))
    pixels = zlib.compress(rgb.tobytes(), 4)
    scale = 72/25.4
    iw, ih = im.width*pitch*scale, im.height*pitch*scale
    commands = [f'q {iw:.6f} 0 0 {ih:.6f} {x*scale:.6f} {height-y*scale-ih:.6f} cm /Art Do Q']
    # Convert page millimetres (origin top left) to PDF points (bottom left).
    if dot:
        polygon = s._sheet_guides(True, paper, dot_flip)[1]
        commands.append('0.874510 0.043137 0.090196 rg')
        for i, (a, b) in enumerate(polygon):
            commands.append(f'{a*scale:.6f} {height-b*scale:.6f} ' + ('l' if i else 'm'))
        commands.append('h f')
    if registration != 'none':
        # Use the exact same primary record and marks as the Studio writer.
        doc = s.BASE_DOC[:79] + s.page_record(paper, registration) + s.BASE_DOC[602:]
        layout, rects = studio_marks.layout(doc, *s.page_inches(paper))
        _require(layout['registered'])
        commands.append('0 g')
        for a, b, w, h in np.asarray(rects).reshape(-1, 4)*scale:
            commands.append(f'{a:.6f} {height-b-h:.6f} {w:.6f} {h:.6f} re f')
    content = ('\n'.join(commands)+'\n').encode('ascii')
    objects = [
        b'<< /Type /Catalog /Pages 2 0 R /ViewerPreferences << /PrintScaling /None >> >>',
        b'<< /Type /Pages /Count 1 /Kids [3 0 R] >>',
        (f'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] '
         '/Resources << /XObject << /Art 4 0 R >> >> /Contents 5 0 R >>').encode(),
        (f'<< /Type /XObject /Subtype /Image /Width {im.width} /Height {im.height} '
         f'/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {len(pixels)} '
         '>>\nstream\n').encode() + pixels + b'\nendstream',
        f'<< /Length {len(content)} >>\nstream\n'.encode() + content + b'endstream']
    out = io.BytesIO()
    out.write(b'%PDF-1.6\n%\xe2\xe3\xcf\xd3\n')
    index = [b'0000000000 65535 f \n']
    for number, obj in enumerate(objects, 1):
        index.append(f'{out.tell():010d} 00000 n \n'.encode())
        out.write(f'{number} 0 obj\n'.encode() + obj + b'\nendobj\n')
    offset = out.tell()
    out.write(f'xref\n0 {len(index)}\n'.encode() + b''.join(index))
    out.write(f'trailer\n<< /Root 1 0 R /Size {len(index)} >>\nstartxref\n{offset}\n%%EOF\n'.encode())
    return out.getvalue()


def _write(path, data, overwrite):
    """Publish completed bytes atomically. Never silently reuse a paired path."""
    temp = tempfile.NamedTemporaryFile(dir=path.parent, prefix='.rear-', suffix='.tmp',
                                      delete=False)
    staged = Path(temp.name)
    try:
        with temp as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        if overwrite:
            os.replace(staged, path)
        elif os.name == 'nt':
            # MoveFile on Windows fails if a file appeared after the precheck.
            os.rename(staged, path)
        else:
            os.link(staged, path)
    finally:
        staged.unlink(missing_ok=True)


def export(job):
    target = Path(job['path'])
    kind = target.suffix.lower()
    _require(kind in ('.studio3', '.pdf'), 'Choose a Studio project or PDF.')
    overwrite = job.get('overwrite') is True
    _require(overwrite or not target.exists(), 'The rear file already exists. Choose another name.')
    paper = job['paper']
    s.page_inches(paper)
    copies, dot = job['copies'], job.get('dot', True)
    dot_flip = job.get('dot_flip', 'x')
    _require(dot_flip in ('x', 'y'), 'Choose left-to-right or top-to-bottom flipping.')
    _require(type(copies) is int and 1 <= copies <= 4096 and type(dot) is bool,
             'The rear sheet needs a valid sticker layout.')
    blue = job.get('blue') or s.BLUE_DEFAULT
    s._cut_profile(s.KISS_PRESET, blue)
    lines = job.get('lines') or []
    _require(len(lines) <= 2*copies and all(len(line) == 4 for line in lines),
             'Check the back cut endpoints.')
    points = np.asarray(lines, dtype=float).reshape(-1, 2, 2)*25.4
    registration = 'none'
    if lines:
        _checked(points, paper, copies)
        registration = job.get('registration', '5a')
        _require(registration in s.REGISTRATIONS, 'Check the rear registration style.')
        if registration == 'none':
            registration = '5a'
    pair = _front(job, target, paper)
    plate = _plate(job.get('art'), paper)
    _require(lines or dot or plate[0].getbbox(), 'Add a rear logo, alignment dot or back cut.')
    data = (_pdf(plate, paper, dot, registration, dot_flip) if kind == '.pdf' else
            _studio(plate, paper, dot, registration, copies, points, blue, pair, dot_flip))
    _write(target, data, overwrite)
    return dict(path=str(target), copies=copies, cuts=len(lines), registration=registration)


def main(argv):
    try:
        _require(len(argv) == 1, 'Choose a rear export request.')
        job = json.loads(Path(argv[0]).read_text(encoding='utf-8-sig'))
        answer = export(job)
    except OSError as exc:
        answer = dict(error='Could not read or save the rear sheet. ' + str(exc))
    except (ValueError, KeyError, TypeError, IndexError, struct.error) as exc:
        answer = dict(error=str(exc) or 'Check the rear artwork and cut settings.')
    except Exception:
        answer = dict(error='The rear sheet could not be exported. Check the current layout.')
    print(json.dumps(answer, ensure_ascii=True, separators=(',', ':')))
    return int('error' in answer)


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
