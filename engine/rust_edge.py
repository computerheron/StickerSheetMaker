"""Soft exterior and sticker-rim removal on a private copy of the RGBA data."""
import ctypes as ct
from pathlib import Path

from PIL import Image


def _load():
    try:
        dll = ct.CDLL(str(Path(__file__).resolve().with_name('sticker_native.dll')))
        if dll.ssm_edge_abi() != 1:
            return None
        dll.ssm_edge.argtypes = (ct.c_void_p, ct.c_size_t, ct.c_size_t, ct.c_size_t, ct.c_uint32)
        dll.ssm_edge.restype = ct.c_int
        dll.ssm_edge_aggression.argtypes = (*dll.ssm_edge.argtypes, ct.c_uint32)
        dll.ssm_edge_aggression.restype = ct.c_int
        return dll
    except (OSError, AttributeError):
        return None


lib = _load()
_MODES = {'background': 1, 'shadow': 2, 'shadow_border': 3}


def apply(img, mode, aggression=50):
    """Keep the coordinate frame unchanged. Caller crops after any other edits."""
    if type(aggression) is not int or not 0 <= aggression <= 100:
        raise ValueError('Edge aggression must be a whole number from 0 to 100.')
    if img.mode != 'RGBA':
        img = img.convert('RGBA')
    if mode == 'none':
        return img
    if mode not in _MODES:
        raise ValueError('Unknown edge detection mode')
    if lib is None:
        raise RuntimeError('Edge detection needs the updated sticker_native.dll. '
                           'Update both programs together or rebuild the native library.')
    pixels = bytearray(img.tobytes())
    if not pixels:
        return img
    changed = lib.ssm_edge_aggression(ct.byref(ct.c_ubyte.from_buffer(pixels)), len(pixels),
                                      img.width, img.height, _MODES[mode], aggression)
    if changed < 0:
        raise ValueError('Could not detect a sticker edge in this image.')
    if changed == 0:
        return img
    return Image.frombuffer('RGBA', img.size, pixels, 'raw', 'RGBA', 0, 1)
