"""Checked NumPy buffers for the optional, local contour accelerator.

All calls are synchronous. The original geometry code handles a missing
library or a shape that is outside the native limits.
"""
from collections import Counter
import ctypes as ct
from pathlib import Path

import numpy as np

_P, _N, _D, _U = ct.c_void_p, ct.c_size_t, ct.c_double, ct.c_uint32


def _load():
    try:
        dll = ct.CDLL(str(Path(__file__).resolve().with_name('sticker_native.dll')))
        if ct.sizeof(_N) != 8 or dll.ssm_contour_abi() != 1:
            return None
        funcs = {
            'ssm_scatter': [_P, _N, _N, _P, _P, _N, _N, _D, _D, _U],
            'ssm_crossings': [_P, _N, _N, _U, _D, _N, _P, _P, _P],
            'ssm_soften': [_P, _N, _N, _P],
            'ssm_smooth': [_P, _N, _P, _N, _D, _P],
        }
        for name, types in funcs.items():
            fn = getattr(dll, name)
            fn.argtypes = types
            fn.restype = ct.c_int
        return dll
    except (OSError, AttributeError):
        return None


lib = _load()
enabled = lib is not None
_calls = Counter()
_workers = 0


def available():
    return lib is not None


def record(name, workers=1):
    global _workers
    _calls[name] += 1
    _workers = max(_workers, workers)


def stats():
    return dict(calls=dict(_calls), workers=_workers)


def crossings(field, level):
    if (not enabled or lib is None or field.ndim != 2 or
            field.dtype not in (np.float32, np.float64) or
            not field.flags.c_contiguous or not field.flags.aligned or
            np.result_type(field, level) != field.dtype):
        return NotImplemented
    h, w = field.shape
    cap = min(1_000_000, 12*(h+w), field.size)
    horizontal = np.empty(cap, dtype=np.intp)
    vertical = np.empty(cap, dtype=np.intp)
    counts = (_N*2)()
    workers = lib.ssm_crossings(field.ctypes.data, h, w, field.dtype == np.float64,
                                level, cap, horizontal.ctypes.data, vertical.ctypes.data, counts)
    if not workers:
        return NotImplemented
    record('crossings', workers)
    y, x = np.divmod(horizontal[:counts[0]], w)
    v, u = np.divmod(vertical[:counts[1]], w)
    return x, y, u, v


def scatter(band, x, y, radius, sx, sy):
    if (not enabled or lib is None or band.ndim != 2 or band.dtype != np.float32 or
            not band.flags.c_contiguous or not band.flags.writeable or not band.flags.aligned):
        return False
    x, y = (np.require(a, dtype=np.float64, requirements=['A', 'C']) for a in (x,y))
    if (x.ndim != 1 or x.shape != y.shape or np.may_share_memory(x, band)
            or np.may_share_memory(y, band)):
        return False
    precision = int(np.result_type(np.float32, sx) == np.float64)
    precision |= 2*int(np.result_type(np.float32, sy) == np.float64)
    workers = lib.ssm_scatter(band.ctypes.data, *band.shape, x.ctypes.data, y.ctypes.data,
                              len(x), radius, sx, sy, precision)
    if not workers:
        return False
    record('scatter', workers)
    return True


def soften(raw, rounds):
    if not enabled or lib is None:
        return NotImplemented
    values = np.require(raw, dtype=np.complex128, requirements=['C','A'])
    result = np.empty_like(values)
    if values.ndim != 1 or not lib.ssm_soften(values.ctypes.data, len(values), rounds,
                                               result.ctypes.data):
        return NotImplemented
    record('soften')
    return result


def smooth(base, kernel, limit):
    if not enabled or lib is None:
        return NotImplemented
    values = np.require(base, dtype=np.complex128, requirements=['C','A'])
    weights = np.require(kernel, dtype=np.float64, requirements=['C','A'])
    if values.ndim != 1 or weights.ndim != 1:
        return NotImplemented
    result = np.empty((len(values), 2), dtype=np.float64)
    if not lib.ssm_smooth(values.ctypes.data, len(values), weights.ctypes.data,
                          len(weights), limit, result.ctypes.data):
        return NotImplemented
    record('smooth')
    return result
