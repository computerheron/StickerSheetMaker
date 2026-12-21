"""Normalize a local rear logo to one tightly cropped, transparent RGBA image."""
from pathlib import Path
import json
import sys

from PIL import Image, ImageOps


def convert(job):
    with Image.open(job['source'], formats=['PNG', 'WEBP', 'JPEG', 'BMP']) as im:
        if im.width * im.height > 50000000 or getattr(im, 'is_animated', False):
            raise ValueError('Choose a still logo under 50 megapixels.')
        logo = ImageOps.exif_transpose(im).convert('RGBA')
    box = logo.getchannel('A').getbbox()
    if not box:
        raise ValueError('The selected logo is completely transparent.')
    logo = logo.crop(box)
    logo.thumbnail((4000, 4000), Image.Resampling.LANCZOS)
    logo.save(job['path'], format='PNG', compress_level=2)
    return {'path': job['path']}


if __name__ == '__main__':
    try:
        print(json.dumps(convert(json.loads(Path(sys.argv[1]).read_text(encoding='utf-8-sig')))))
    except Exception as exc:
        print(json.dumps({'error': 'Could not load the logo. ' + str(exc)}))
        sys.exit(1)
