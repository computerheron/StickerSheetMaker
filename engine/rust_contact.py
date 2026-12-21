"""Find the longest narrow return while retaining exact curve parameters."""
import ctypes as ct

import numpy as np
import rust_contour


class _Contact(ct.Structure):
    _fields_ = [('i', ct.c_size_t), ('j', ct.c_size_t), ('t', ct.c_double),
                ('width', ct.c_double), ('center', ct.c_double * 2),
                ('reverse', ct.c_size_t)]


def find(ring, p, par, arc, length, gap, radius):
    """Return None for a clean cut or NotImplemented to request the reference."""
    run = getattr(rust_contour.lib, 'ssm_cut_contact', None)
    if not rust_contour.enabled or run is None:
        return NotImplemented
    n = len(p)
    if (p.shape != (n, 2) or len(ring.p) != n or length.shape != (n,)
            or arc.shape != (n + 1,) or par.shape != (n + 1,)):
        return NotImplemented
    inputs = [np.require(a, dtype=np.float64, requirements=['C', 'A'])
              for a in (p, length, arc)]
    run.argtypes = [ct.c_void_p, ct.c_void_p, ct.c_void_p, ct.c_size_t,
                    ct.c_size_t, ct.c_double, ct.c_double, ct.POINTER(_Contact)]
    run.restype = ct.c_int
    out = _Contact()
    status = run(*(v.ctypes.data for v in inputs), n, ring.block, gap, radius, ct.byref(out))
    if status not in (0, 1):
        return NotImplemented
    rust_contour.record('contact')
    if status == 0:
        return None
    i, j = out.i, out.j
    x = float(par[i])
    y = float(par[j] + out.t * (par[j + 1] - par[j]))
    if out.reverse:
        x, y = y, x
    center = np.array(out.center)
    return x, y, out.width, center, ring.contains(center), p, par, arc
