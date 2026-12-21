"""Display Studio's saved thumbnail for documents outside the sheet template.

This reader has no knowledge of printer jobs, cutter paths or tool settings.
Only the document preview section is decoded. A PNG in the resource section
may be an individual placed image, even when a page looks empty.
"""
import base64
import io
import math
import struct

from PIL import Image, ImageChops


HEADER = 1024
MAX_PAGE_PREFIX = 64 * 1024
MAX_PREVIEW_BYTES = 16 * 1024 * 1024
MAX_SIDE = 4096
MAX_DISPLAY_SIDE = 1680


def _sections(source):
    # Seek directly to the preview. Large Studio files can contain hundreds
    # of MB of placed artwork that the preview reader never needs to load.
    length = source.seek(0, io.SEEK_END)
    source.seek(0)
    header = source.read(HEADER)
    if len(header) != HEADER or header[:13] != b'silhouette05;':
        raise ValueError('Choose a Silhouette Studio .studio3 document.')
    lengths = struct.unpack_from('<123Q', header, 16)
    if sum(lengths) != length - HEADER or lengths[0] < 18:
        raise ValueError('Invalid Studio section lengths.')
    doc = source.read(min(lengths[0], MAX_PAGE_PREFIX))
    if len(doc) < 18 or doc[:13] != header[:13] or doc[13] != 1:
        raise ValueError('Invalid Studio document header.')
    root = struct.unpack_from('<I', doc, 14)[0]
    if not 4 <= root <= lengths[0] - 14:
        raise ValueError('Invalid Studio document length.')
    source.seek(HEADER + lengths[0] + lengths[1])
    preview = source.read(lengths[2]) if lengths[2] <= MAX_PREVIEW_BYTES else b''
    return doc[:14 + root], preview


def _page_size(doc):
    """Read physical dimensions only from a recognized, bounded page record."""
    if len(doc) >= 23 and doc[18] == 1:
        page = 19 + struct.unpack_from('<I', doc, 19)[0]
        if 23 <= page <= len(doc) - 54 and doc[page] == 1:
            size = struct.unpack_from('<I', doc, page + 1)[0]
            if 53 <= size <= len(doc) - page - 1:
                mm = struct.unpack_from('<2f', doc, page + 46)
                if all(math.isfinite(v) and 1 <= v <= 25400 for v in mm):
                    return tuple(round(v / 25.4, 4) for v in mm)
    return 0., 0.


def _thumbnail(data):
    if not data:
        return '', 'No saved preview. Right-click the tab and choose Open in Studio.'
    # Limit both compressed input and decoded image size. Re-encode the
    # composited pixels so embedded metadata never reaches the desktop decoder.
    try:
        formats = ('PNG', 'JPEG')
        with Image.open(io.BytesIO(data), formats=formats) as source:
            if max(source.size) > MAX_SIDE or getattr(source, 'is_animated', False):
                raise ValueError('Unsupported preview dimensions or frames.')
            source.verify()
        with Image.open(io.BytesIO(data), formats=formats) as source:
            rgba = source.convert('RGBA')
        rgba.thumbnail((MAX_DISPLAY_SIDE, MAX_DISPLAY_SIDE), Image.Resampling.LANCZOS)
        paper = Image.new('RGB', rgba.size, 'white')
        paper.paste(rgba, mask=rgba.getchannel('A'))
        if ImageChops.invert(paper).getbbox() is None:
            return '', 'Saved preview is blank. Right-click the tab and choose Open in Studio.'
        output = io.BytesIO()
        paper.save(output, format='PNG', compress_level=1)
        return base64.b64encode(output.getvalue()).decode('ascii'), (
            'Saved preview only. Right-click the tab and choose Open in Studio to print or cut.')
    except (OSError, ValueError, SyntaxError, EOFError, OverflowError, struct.error,
            Image.DecompressionBombError):
        return '', 'Saved preview unavailable. Right-click the tab and choose Open in Studio.'


def read(source, *, guides=False, registration=None):
    """Return a read-only image and page metadata, never executable paths."""
    doc, preview = _sections(source)
    width, height = _page_size(doc)
    art, note = _thumbnail(preview)
    result = dict(art=art, width_in=width, height_in=height, note=note)
    if guides:
        import studio_marks
        result.update(studio_marks.overlay(doc, width, height, registration))
        result.update(studio_dot=[], studio_printable=False)
    return result


def render(blob):
    with io.BytesIO(blob) as source:
        return read(source)
