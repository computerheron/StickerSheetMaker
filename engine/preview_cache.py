"""Reuse exact, unsmoothed outlines between slider releases.

The key includes all parameters that affect a trace, including the cleaned
alpha channel. RGB changes do not affect contours. Only short lists of
anchors and flattened paths are retained, never full-resolution rasters.
"""
from collections import OrderedDict
from functools import wraps
from hashlib import blake2b

import numpy as np


def _alpha(im):
    return im.size, blake2b(im.getchannel('A').tobytes(), digest_size=16).digest()


def _bounded(key_for, clone):
    def decorate(function):
        recent = OrderedDict()

        @wraps(function)
        def cached(*args, **kwargs):
            key = key_for(*args, **kwargs)
            if key in recent:
                recent.move_to_end(key)
                return clone(recent[key])
            value = function(*args, **kwargs)
            recent[key] = clone(value)
            if len(recent) > 4:
                recent.popitem(last=False)
            return value

        cached.cache_clear = recent.clear
        return cached
    return decorate


def _trace_key(im, width, height, links=(), diameter=0., r1=.030*25.4, *, interiors=False):
    # Join diameter is ignored by the tracer on continuous artwork.
    support = None
    if links:
        points = np.asarray(links)
        support = diameter, points.dtype.str, points.shape, points.tobytes()
    return _alpha(im), width, height, support, r1, interiors


def _anchor_key(im, width, height, diameter):
    return _alpha(im), width, height, diameter


inner_trace = _bounded(_trace_key, lambda path: tuple(r.copy() for r in path)
                       if isinstance(path, tuple) else path.copy())
anchors = _bounded(_anchor_key, lambda links: [(a.copy(), b.copy()) for a, b in links])
