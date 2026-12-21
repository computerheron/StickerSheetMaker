"""Native marching-squares connectivity. Return slices of crossing IDs."""
import ctypes as ct

import numpy as np
import rust_contour


def loops(field, level, x, y, u, v):
    if not rust_contour.enabled or rust_contour.lib is None:
        return NotImplemented
    n = len(x) + len(u)
    if not len(x) or not len(u) or n > 2_000_000:
        return NotImplemented
    height, width = field.shape
    if y[0] == 0 or y[-1] == height-1 or u.min() == 0 or u.max() == width-1:
        # Preserve the existing diagnostics at an open image frame.
        return NotImplemented
    run = getattr(rust_contour.lib, 'ssm_level_loops', None)
    if run is None:
        return NotImplemented
    ptr, size = ct.c_void_p, ct.c_size_t
    run.argtypes = [ptr, size, ptr, size, ptr, size, ptr, ptr]
    run.restype = size
    hcode = np.ascontiguousarray(y*width+x, dtype=np.uintp)
    vcode = np.ascontiguousarray(v*width+u, dtype=np.uintp)
    high = np.ascontiguousarray(field[y, x] >= level, dtype=np.uint8)
    order = np.empty(n, dtype=np.uint32)
    ends = np.empty(n, dtype=np.uint32)
    count = run(hcode.ctypes.data, len(x), vcode.ctypes.data, len(u),
                high.ctypes.data, width, order.ctypes.data, ends.ctypes.data)
    if not 0 < count <= n or ends[count-1] != n:
        return NotImplemented
    rust_contour.record('level')
    # Return views retaining ownership of the order array. Keep area reduction,
    # orientation, and island rejection in the shared, precision-sensitive code.
    return (order[0 if i == 0 else ends[i-1]:ends[i]] for i in range(count))
