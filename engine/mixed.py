"""Explicit copy counts. A trial layout never mutates the previous sheet."""
from collections import Counter
from functools import lru_cache
from pathlib import Path
from io import BytesIO
import math

import numpy as np
from PIL import Image, ImageDraw

import sheet_view
import sheet_scene

import mixed_pack
import quick
import studio3 as s


@lru_cache(maxsize=64)
def _prepare(args):
    # Cache geometry, not full-resolution images. Changing only a quantity
    # must not require retracing even when there are many different designs.
    info, inner, outer, w, h = quick._cached(*args)
    draw_inner, draw_outer = info['draw_red'], info['draw_blue']
    if not info['red_kiss']:
        draw_inner, draw_outer = draw_outer, draw_inner
    shape = s._Design(None, w, h, inner, outer, draw_inner, draw_outer)
    return shape, s.flatten_outline(outer[0], .002), info


@lru_cache(maxsize=40)
def _edit_shape(args, limit):
    design = _prepare(args)[0]
    image = quick._artwork(*args[:2])[0]
    return sheet_scene.shape(design._replace(image=image), limit)


@lru_cache(maxsize=40)
def _live_tile(args, angle, scale):
    """Cache only the small page-resolution art and outline samples per turn."""
    design, _, info = _prepare(args)
    art, _ = quick._artwork(*args[:2])
    t = math.radians(angle)
    c, sn = math.cos(t), math.sin(t)
    rotation = np.array([[c, -sn], [sn, c]])
    matrix = rotation * ([design.width, design.height] / np.asarray(art.size))
    delta = np.minimum(matrix * art.size, 0).sum(axis=1) * scale
    inner_color, outer_color = s._sticker_colors(info['red_kiss'])
    strokes = []
    for rings, ink, show in ((design.outer, outer_color, design.draw_outer),
                             (design.inner, inner_color, design.draw_inner)):
        if show:
            for nodes in rings:
                p = s.flatten_outline(nodes, .18 / scale)
                strokes.append((p @ rotation.T * scale, ink))
    return sheet_view._tile(art, matrix, scale), delta, strokes


def _live_preview(settings, placements, sheet, dot, paper, registration, perimeter, red_kiss):
    """Draw from validated poses, skipping all project serialization and disk I/O."""
    media = s.page_inches(paper)
    dims = tuple(round(660 * d / max(media)) for d in media)
    scale = 1320 / (max(media) * 25.4)
    page = Image.new('RGB', tuple(2*d for d in dims), 'white')
    pen = ImageDraw.Draw(page)
    if perimeter:
        sheet_view._stroke(pen, sheet * scale, s._sticker_colors(red_kiss)[0], 2)
    if dot is not None:
        pen.polygon(np.rint(dot*scale).astype(int).ravel().tolist(), fill='#df0b17')
    for i, a, x, y in placements:
        tile, delta, strokes = _live_tile(settings[i], a, scale)
        origin = np.asarray((x, y)) * scale
        page.paste(tile, tuple(np.rint(origin + delta).astype(int)), tile)
        for points, ink in strokes:
            sheet_view._stroke(pen, points + origin, ink, 2)
    # Reuse the same registration renderer and page settings as the saved proof.
    sheet_view._registration(pen, s.BASE_DOC[:79] + s.page_record(paper, registration), scale)
    out = BytesIO()
    page.reduce(2).save(out, 'PNG', compress_level=1)
    return out.getvalue()


@s.trim_job
def generate(req, notify, *, layout_only=False, live=False):
    jobs = req.get('stickers')
    manual = req.get('manual', False)
    if manual and not jobs:
        # For a single automatic design, count=1 in the controls does not
        # represent the number of copies on the fully packed sheet.
        previous = req.get('previous')
        if not isinstance(previous, (list, tuple)) or not previous:
            raise ValueError('Open the sheet editor before moving stickers.')
        jobs = [dict(req, count=len(previous))]
    balance = req.get('balance', False) and not (manual or layout_only or live)
    automatic = balance and not jobs
    if automatic:
        jobs = [dict(req, count=1)]
    if not jobs:
        raise ValueError('Add at least one sticker.')
    counts = [job.get('count') for job in jobs]
    if any(type(n) is not int or n < 1 for n in counts):
        raise ValueError('Each design needs at least one copy.')
    if sum(counts) > 4096:
        raise ValueError('Print and Cut supports up to 4096 stickers per sheet.')
    paper = req.get('paper', '12x12')
    media = s.page_inches(paper)
    gap = req['gap']/1000
    if not .050 <= gap < max(media):
        raise ValueError('Choose a gap of at least 0.050 in and smaller than the page.')
    registration = req.get('registration', '5a')
    if registration not in s.REGISTRATIONS:
        raise ValueError('Choose 5a, classic or no registration marks.')
    red_kiss = req.get('red_kiss', True)
    perimeter, dot_on = req.get('draw_perimeter', True), req.get('draw_dot', True)
    blue = s._cut_profile(s.KISS_PRESET, req.get('blue'))[-1]
    red = s._cut_profile(s.DEFAULT_PRESET, req.get('red'))[-1]
    if any(type(v) is not bool for v in (red_kiss, perimeter, dot_on)):
        raise ValueError('Use on or off for each sheet switch.')

    notify('Checking sticker outlines')
    designs, edges, settings, reports, trims = [], [], [], [], []
    for i, job in enumerate(jobs, 1):
        try:
            if any(type(job.get(k, True)) is not bool for k in ('draw_blue', 'draw_red')):
                raise ValueError('Use on or off for each cut.')
            trim = s.check_trim(job.get('trim', s.trim_thou()))
            args = quick._settings(dict(job, paper=paper, red_kiss=red_kiss, trim=trim))
            design, edge, info = _prepare(args)
        except (OSError, ValueError) as exc:
            raise ValueError(f"Sticker {i} ({Path(job['source']).name}): {exc}") from exc
        designs.append(design)
        edges.append(edge)
        settings.append(args)
        reports.append(info)
        trims.append(trim)

    notify('Arranging stickers')
    sheet, dot = s._sheet_guides(dot_on, paper)
    gap_mm = gap * 25.4
    index = req.get('fill_index') if live else None
    if index is not None and (type(index) is not int or not -1 <= index < len(counts)):
        raise ValueError('Choose a sticker on this sheet.')
    previous = req.get('previous')
    minimums = req.get('minimum_counts')
    verified = None
    if minimums is not None and not (manual or live or layout_only):
        if (len(minimums) != len(counts) or
                any(type(n) is not int or not 1 <= n <= c for n, c in zip(minimums, counts))):
            raise ValueError('Invalid minimum sticker quantities.')
        # Check the displayed quantities first. A paper/outline change can
        # make a previously filled sheet too large. Retry from manual minima
        # only if the full set of displayed copies no longer fits.
        try:
            verified = mixed_pack.pack(edges, counts, sheet, dot, gap_mm+.008,
                                       previous=previous, notify=notify)
            previous = verified
        except mixed_pack.NoRoom:
            if counts == minimums:
                raise
            counts = list(minimums)
            balance = True
    if manual:
        poses = sheet_scene.manual_poses(previous, counts)
    elif balance:
        # Equal Fill explicitly asks to compress the displayed copies first,
        # even if this page previously passed the automatic capacity check.
        if req.get('hard'):
            previous = mixed_pack.pack(edges, counts, sheet, dot, gap_mm+.008,
                                       hard=True, previous=previous, notify=notify)
        notify('Balancing copies across the sheet')
        if len(jobs) == 1:
            # Keep the tight rows of the single-design auto layout as a
            # starting point. The contour search can improve on them, and
            # can also find a diagonal fit when no quarter turn works.
            seed = s.nest(edges[0], sheet, gap_mm+.008, keepout=dot)
            seed = s._interlocked_rows(edges[0], sheet, gap_mm+.008, dot, seed)
            if len(seed) > counts[0] or (automatic and seed):
                previous = [(0, a, x, y) for a, x, y in seed[:4096]]
                counts = [len(previous)]
                if not automatic:
                    previous = mixed_pack.pack(edges, counts, sheet, dot, gap_mm+.008,
                                               hard=True, previous=previous, notify=notify)
        poses = mixed_pack.pack_balanced(edges, counts, sheet, dot, gap_mm+.008,
                                        previous=previous, notify=notify,
                                        equal_additions=req.get('hard', False))
        accepted = Counter(p[0] for p in poses)
        if len(poses) > 4096 or any(accepted[i] < n for i, n in enumerate(counts)):
            raise ValueError('Balanced sheet lost a requested sticker.')
        counts = [accepted[i] for i in range(len(jobs))]
    elif index is not None and index >= 0:
        limit = req.get('fill_limit')
        if limit is not None and (type(limit) is not int or limit < counts[index]):
            raise ValueError('Choose a valid copy limit.')
        poses = mixed_pack.pack_up_to(edges, counts, sheet, dot, gap_mm+.008, index,
                                      limit=limit, previous=req.get('previous'), notify=notify)
        accepted = sum(p[0] == index for p in poses)
        if accepted < counts[index] or (limit is not None and accepted > limit) or len(poses)>4096:
            raise ValueError('Unexpected copy count for the selected sticker.')
        counts[index] = int(accepted)
    elif verified is not None:
        poses = verified
    else:
        poses = mixed_pack.pack(edges, counts, sheet, dot, gap_mm+.008,
                                hard=req.get('hard', False), previous=req.get('previous'),
                                notify=notify)
    if Counter(p[0] for p in poses) != dict(enumerate(counts)):
        raise ValueError('No room for all requested stickers.')
    placements = [[int(i), float(a), float(x), float(y)] for i,a,x,y in poses]
    minimum = {}
    if layout_only or (manual and live):
        # Match export's physical-space check for views that have no Studio
        # project. Automatic live proposals were already checked by the packer.
        shells = [s.flatten_outline(s._move_path(designs[i].outer[0], a, x, y), .002)
                  for i,a,x,y in placements]
        minimum = s._validate_placements(shells, sheet, dot, gap_mm+.004)
    output = not (live or layout_only)
    scene = output or req.get('shapes')
    shapes = []
    limit = sheet_scene.preview_limit(len(designs))
    if scene and not output:
        shapes = [_edit_shape(args, limit) for args in settings]
    if live:
        blob = _live_preview(settings, placements, sheet, dot, paper, registration,
                             perimeter, red_kiss)
    elif layout_only:
        blob = None
    else:
        for i, args in enumerate(settings):
            image, _ = quick._artwork(*args[:2])
            designs[i] = designs[i]._replace(image=image)
            shapes.append(_edit_shape(args, limit))
        blob, _, minimum = s._export_sheet(
            designs, placements, sheet, dot, gap_mm, notify, blue_settings=blue,
            red_settings=red, draw_perimeter=perimeter, draw_dot=dot_on,
            red_kiss=red_kiss, paper=paper, registration=registration, trims=trims)
    if manual and dot is not None and minimum['dot_gap_mm'] < gap_mm+.004:
        raise ValueError('Move the sticker farther from the alignment dot.')
    # The app reads common metadata from the first design. Keep its cached
    # sticker report immutable, even when the subsequent export fails.
    report = dict(reports[0], placements=placements, copies=len(placements),
                      counts=counts, balanced=bool(balance), trims=trims, rotations_deg=[p[1] for p in placements],
                      clearance_mm=minimum, paper=paper, registration=registration,
                      width_in=media[0], height_in=media[1], blue_settings=blue,
                      red_settings=red, draw_perimeter=perimeter, draw_dot=dot_on,
                      missing_insets=sum(info['missing_insets'] for info in reports))
    if scene:
        report.update(sheet_scene.describe(shapes, paper, registration, gap_mm,
                                          blob if output else None))
    else:
        # Quick count and layout-only results still commit new copy positions.
        # Send only the artwork dimensions needed to locate their centers.
        report['design_mm'] = [[d.width, d.height] for d in designs]
    return blob, report
