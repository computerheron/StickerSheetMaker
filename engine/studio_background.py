"""Render original Studio images for the preview and print at physical page scale."""
import base64
import io
import math

import numpy as np
from PIL import Image, ImageChops, ImageDraw

import studio3 as s
import studio_artwork
import studio_lines


class _Canvas:
    def __init__(self, resources, width, height, dpi=None):
        self.resources = resources
        self.entries = studio_artwork._resources(resources)
        self.cache = {}
        self.decode_budget = 40_000_000
        self.used = False
        scale = dpi if dpi is not None else 1680/max(width, height)
        size = round(width*scale), round(height*scale)
        self.work_budget = max(64_000_000, math.prod(size)*32)
        self.page = Image.new('RGB', size, 'white')
        self.scale = np.array(size)/(25.4*np.array([width, height]))

    def image(self, key):
        if key not in self.entries:
            raise ValueError('Missing Studio image')
        if key in self.cache:
            return self.cache[key]
        (w, h), data, kind = studio_artwork.resource(self.resources, self.entries[key], key)
        if min(w,h) < 1 or max(w,h) > 32768 or w*h > self.decode_budget:
            raise ValueError('Unsupported Studio image size')
        self.decode_budget -= w*h
        with Image.open(io.BytesIO(data), formats=[kind]) as image:
            if getattr(image, 'is_animated', False) or image.size != (w,h):
                raise ValueError('Unsupported Studio image')
            if kind == 'JPEG' and (image.mode not in ('L', 'RGB') or image.getexif().get(274, 1) != 1):
                raise ValueError('Unsupported Studio JPEG color space or orientation')
            image.verify()
        with Image.open(io.BytesIO(data), formats=[kind]) as image:
            self.cache[key] = image.convert('RGBA')
        return self.cache[key]

    def draw(self, key, matrix, page):
        if not page or len(page) > 128 or not all(closed for closed, _ in page):
            raise ValueError('Unrecognized Studio image clipping path.')
        image = self.image(key)
        # Map source pixels directly into full-page display coordinates. A
        # Studio thumbnail has its own margins and must never set this scale.
        affine = matrix.copy()
        affine[:2] *= self.scale[:, None]
        w, h = image.size
        box = np.array([[0,0,1], [w,0,1], [0,h,1], [w,h,1]]) @ affine[:2].T
        # A bitmap is often reused for many small isolated clip regions.
        # Rasterize only the visible intersection, keeping the same origin.
        polygons = [studio_lines._curve(nodes, True)*self.scale for _, nodes in page]
        lower = np.min([p.min(axis=0) for p in polygons], axis=0)
        upper = np.max([p.max(axis=0) for p in polygons], axis=0)
        start = np.maximum(0, np.floor(np.maximum(box.min(axis=0), lower)))
        stop = np.minimum(self.page.size, np.minimum(np.ceil(box.max(axis=0)), np.floor(upper)+1))
        if np.any(stop <= start):
            return
        width, height = map(int, stop-start)
        self.work_budget -= width*height*(1+len(page))
        if self.work_budget < 0:
            raise OverflowError('Studio drawing too complex for preview')
        affine[:2,2] -= start
        inverse = np.linalg.inv(affine)[:2].ravel()
        size = (width, height)
        tile = image.transform(size, Image.Transform.AFFINE, tuple(inverse), Image.Resampling.BICUBIC)
        # Apply native compound clips in page space. Preserve the PNG alpha
        # and holes in the original image without rendering any vector ink.
        mask = Image.new('1', size)
        for polygon in polygons:
            xy = polygon-start
            part = Image.new('1', size)
            ImageDraw.Draw(part).polygon(np.floor(xy).astype(int).ravel().tolist(), fill=1)
            mask = ImageChops.logical_xor(mask, part)
        alpha = ImageChops.multiply(tile.getchannel('A'), mask.convert('L'))
        if alpha.getbbox():
            self.page.paste(tile, tuple(map(int, start)), alpha)
            self.used = True


def page(blob, width_in, height_in, *, dpi=None):
    """Reject incomplete artwork instead of printing a partial document."""
    if (len(blob) > 96*1024*1024 or
            not all(math.isfinite(v) and 0 < v <= 1000 for v in (width_in, height_in)) or
            (dpi is not None and (not 300 <= dpi <= 720 or max(width_in, height_in) > 12))):
        raise ValueError('Unsupported page size.')
    sections = s.sections(blob)
    if len(sections[0]) > 32*1024*1024:
        raise ValueError('Studio file too large.')
    canvas = _Canvas(sections[1], width_in, height_in, dpi)
    if not canvas.entries:
        raise ValueError('Missing Studio artwork.')
    reader = studio_lines._Reader(sections, draw_image=canvas.draw)
    layout = reader.run(sections[0])
    if (not canvas.used or reader.skipped
            or (layout['width_in'], layout['height_in']) != (width_in, height_in)):
        raise ValueError('Unable to verify Studio artwork.')
    return canvas.page, reader.dot


def render(blob, width_in, height_in):
    """Return a clean PNG in base64 or an empty string for unsupported artwork."""
    try:
        image, _ = page(blob, width_in, height_in)
        output = io.BytesIO()
        image.save(output, format='PNG', compress_level=1)
        return base64.b64encode(output.getvalue()).decode('ascii')
    except Exception:
        # The background is optional. Its absence must not hide editable lines.
        return ''
