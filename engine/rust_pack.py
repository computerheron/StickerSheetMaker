"""Synchronous bridge to the local 64-bit Rust contour search.

All NumPy arrays stay owned by this worker. No callbacks, files or drawing
operations happen on search threads. Missing/incompatible DLLs use the
original Python search, including on standalone source installations.
"""
import ctypes as ct
import math
from pathlib import Path

import numpy as np

Size, Ptr, Double = ct.c_size_t, ct.c_void_p, ct.c_double


class Turn(ct.Structure):
    _fields_ = [('left', Ptr), ('right', Ptr), ('raw', Ptr), ('limit', Ptr),
                ('span', Size), ('rows', Size), ('width', Double),
                ('height', Double), ('angle', Double)]


class Block(ct.Structure):
    _fields_ = [('left', Ptr), ('right', Ptr), ('base', Size), ('length', Size)]


class Trial(ct.Structure):
    _fields_ = [('steps', Ptr), ('length', Size), ('slope', Double),
                ('first', Double), ('out', Ptr), ('placed', Size)]


def _load():
    try:
        dll = ct.CDLL(str(Path(__file__).resolve().with_name('sticker_native.dll')))
        if ct.sizeof(Size) != 8 or dll.ssm_packing_abi() != 1:
            return None
        dll.ssm_offsets.argtypes = [Ptr, Size, Ptr, Size, ct.c_uint, Ptr]
        dll.ssm_offsets.restype = ct.c_int
        dll.ssm_arrange.argtypes = [Ptr, Size, Double, Size, ct.POINTER(Turn), Size,
                                    ct.POINTER(Block), Size, Ptr, Size, ct.POINTER(Trial), Size]
        dll.ssm_arrange.restype = ct.c_int
        return dll
    except (OSError, AttributeError):
        return None


lib = _load()
enabled = lib is not None
_calls = _workers = 0


def available():
    return lib is not None


def record(workers):
    global _calls, _workers
    _calls += 1
    _workers = max(_workers, workers)


def stats():
    return dict(calls=_calls, workers=_workers)


def offsets(wall, shape, maximum):
    if (not enabled or lib is None or wall.ndim != 1 or shape.ndim != 1 or
            not 0 < len(shape) <= len(wall) <= 2_000_000):
        return None
    wall = np.require(wall, np.float64, ['A', 'C'])
    shape = np.require(shape, np.float64, ['A', 'C'])
    out = np.empty(len(wall)-len(shape)+1)
    if lib.ssm_offsets(wall.ctypes.data, len(wall), shape.ctypes.data, len(shape),
                       bool(maximum), out.ctypes.data):
        return out


def arrange(board, sky, fixed, jobs):
    """Run sweeps sharing one set of rotated contours. None requests fallback."""
    if not enabled or lib is None or not jobs or len(jobs)>32 or len(fixed)>4097:
        return None
    # Do not pin unbounded rotation sets in memory for sheets with thousands
    # of unique designs. The reference uses a bounded on-demand shape cache.
    if any(not 0 < len(order) <= 4096 for order, *_ in jobs):
        return None
    buffers, blocks, shapes, turns, trials, outputs = [], [], [], [], [], []
    lookup, ranges, indices = {}, {}, []

    def address(values):
        values = np.require(values, np.float64, ['A', 'C'])
        if values.ndim != 1:
            raise ValueError('Expected a one-dimensional packing profile.')
        buffers.append(values)
        return values.ctypes.data

    for base, left, right in fixed:
        if len(left) != len(right) or not 0 <= base < len(sky) or base+len(left)>len(sky):
            return None
        blocks.append(Block(address(left), address(right), base, len(left)))

    for order, angles, slope, seed, partial in jobs:
        angles = tuple(angles)
        steps = np.empty((len(order), 2), dtype=np.uintp)
        for step, i in enumerate(order):
            key = i, angles
            if key not in ranges:
                begin = len(indices)
                for angle in (angles+board.aligned[i] if len(angles)>4 else angles):
                    if (i, angle) not in lookup:
                        if len(lookup) >= 2048:
                            return None
                        shape = board.shape(i, angle)
                        if shape is None:
                            lookup[i, angle] = None
                            continue
                        _, _, w, h, raw, a, b, limit = shape
                        if (len(a) != len(b) or len(a) != len(raw)+2*board.pad or
                                not 0 < len(limit) <= len(sky)-len(a)+1):
                            return None
                        lookup[i, angle] = len(shapes)
                        shapes.append(shape)
                        turns.append(Turn(address(a), address(b), address(raw), address(limit),
                                          len(a), len(limit), w, h, angle))
                    index = lookup[i, angle]
                    if index is not None:
                        indices.append(index)
                ranges[key] = begin, len(indices)
            steps[step] = ranges[key]
        buffers.append(steps)
        output = np.empty((len(order), 3))
        outputs.append(output)
        trials.append(Trial(steps.ctypes.data, len(order), slope,
                            math.nan if seed is None else seed, output.ctypes.data, 0))

    choices = np.asarray(indices, dtype=np.uintp)
    trials = (Trial*len(trials))(*trials)
    workers = lib.ssm_arrange(address(sky), len(sky), board.h, board.pad,
                              (Turn*len(turns))(*turns), len(turns),
                              (Block*len(blocks))(*blocks), len(blocks),
                              choices.ctypes.data, len(choices), trials, len(jobs))
    if workers <= 0:
        return None
    record(workers)
    results = []
    for (order, _, _, _, partial), trial, output in zip(jobs, trials, outputs):
        if trial.placed != len(order) and not partial:
            results.append(None)
            continue
        placed = []
        for i, (index, row, x) in zip(order, output[:trial.placed]):
            angle, low = shapes[int(index)][:2]
            dx, dy = x-low[0], board.y0+int(row)*board.h-low[1]
            if board.transpose:
                dx, dy = dy, dx
            placed.append((i, angle, float(dx), float(dy)))
        results.append(placed)
    return results
