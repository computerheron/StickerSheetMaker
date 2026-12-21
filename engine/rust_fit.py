"""Local curve fitter. NumPy owns every contiguous buffer through each call."""
import ctypes as ct

import numpy as np


def _function(name, types):
    try:
        import rust_contour
    except ImportError:
        return None
    if not rust_contour.enabled or not rust_contour.available():
        return None
    fn = getattr(rust_contour.lib, name, None)
    if fn is not None:
        fn.argtypes = types
        fn.restype = ct.c_ssize_t
    return fn


def _array(values, dtype=np.complex128):
    return np.require(values, dtype=dtype, requirements=['A', 'C'])


_P, _N, _D = ct.c_void_p, ct.c_size_t, ct.c_double


def fit_cubic(z, arc, left, right, tol):
    """Fit an open span, including local redraws from the contour editor."""
    fn = _function('ssm_fit_cubic', [_P, _P, _N, _P, _D, _P])
    if fn is None:
        return NotImplemented
    z, arc = _array(z), _array(arc, np.float64)
    directions = _array((left, right))
    if z.ndim != 1 or arc.shape != z.shape or directions.shape != (2,):
        return NotImplemented
    handles = np.empty(2, dtype=np.complex128)
    split = fn(z.ctypes.data, arc.ctypes.data, len(z), directions.ctypes.data,
               tol, handles.ctypes.data)
    if split < 0:
        return NotImplemented
    import rust_contour
    rust_contour.record('fit_cubic')
    return split, None if split else tuple(handles)


def fit_closed(z, arc, first, last, corners, anchors, tol):
    """Fit, split and merge a whole loop with physical-space tolerance."""
    fn = _function('ssm_fit_closed', [_P, _P, _P, _P, _P, _N, _P, _N, _D, _P])
    if fn is None:
        return NotImplemented
    z, arc = _array(z), _array(arc, np.float64)
    first, last = _array(first), _array(last)
    starts = _array(anchors, np.uintp)
    n = first.size
    if (first.shape != (n,) or last.shape != (n,) or z.shape != (2*n,)
            or arc.shape != z.shape or starts.ndim != 1 or not 3 <= n <= 1_000_000):
        return NotImplemented
    flags = np.zeros(n, dtype=np.uint8)
    flags[list(corners)] = 1
    result = np.empty((n, 6), dtype=np.float64)
    size = fn(z.ctypes.data, arc.ctypes.data, first.ctypes.data, last.ctypes.data,
              flags.ctypes.data, n, starts.ctypes.data, len(starts), tol, result.ctypes.data)
    if not 3 <= size <= n:
        return NotImplemented
    import rust_contour
    rust_contour.record('fit_closed')
    return result[:size].tolist()
