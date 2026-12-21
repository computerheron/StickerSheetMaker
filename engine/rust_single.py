"""Bridge the precomputed single-design clearance profiles into the Rust packer."""
import ctypes as ct

import numpy as np
import rust_pack


def search(lo, hi, width, forbidden, h, reach, slopes, grid):
    if not rust_pack.enabled or not rust_pack.available():
        return None
    run = getattr(rust_pack.lib, 'ssm_single_search', None)
    if run is None:
        return None
    count, n = lo.shape
    if (hi.shape != lo.shape or width.shape != (count, 1)
            or forbidden.shape != (count, count, 2 * reach + 1)):
        return None
    profiles = [np.require(a, dtype=np.float64, requirements=['C', 'A'])
                for a in (lo, hi, width, forbidden, slopes)]
    out = np.empty((4096, 3), dtype=np.float64)
    size, ptr = ct.c_size_t, ct.c_void_p
    run.argtypes = [size, size, size, ct.c_double, size, ptr, ptr, ptr, ptr,
                    ptr, size, ptr, size, ct.POINTER(size)]
    run.restype = ct.c_ssize_t
    workers = size()
    length = run(n, count, reach, h, grid, *(a.ctypes.data for a in profiles),
                 profiles[-1].size, out.ctypes.data, len(out), ct.byref(workers))
    if not 0 <= length <= len(out):
        return None
    rust_pack.record(workers.value)
    return out[:length]
