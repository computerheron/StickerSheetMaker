"""Draw just one unrotated sticker. No placement, Studio records or machine data."""
import io
import json
import base64
import refine
from functools import lru_cache
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

import studio3 as studio
import paint


@lru_cache(maxsize=1)
def _artwork(file_key, edge):
    mode, aggression = edge
    return studio.read_sticker(file_key[0], mode, aggression=aggression)


def _visible_art(args):
    # Full-resolution erasures are only needed for display and export. Never
    # substitute this image for the immutable source used to fit the curves.
    image = _artwork(*args[:2])[0]
    changes = args[7]
    return paint.erased(image, json.loads(changes)) if '"erase_art"' in changes else image


def _proof(im, width, height, red, blue, draw_blue=True, draw_red=True, red_kiss=False):
    """Rasterize only the cut geometry at double resolution for smooth strokes."""
    shapes = [[studio.flatten_outline(ring, .001) for ring in group] for group in (red, blue)]
    main = np.vstack((shapes[0][0],shapes[1][0],[[0,0],[width,height]]))
    margin = np.ptp(main, axis=0).max() * .042
    low, high = main.min(axis=0) - margin, main.max(axis=0) + margin
    scale = 1024. / max(high - low)
    dims = tuple(np.ceil((high - low) * scale).astype(int))
    dims2 = tuple(2 * int(v) for v in dims)
    background = '#e9edf3'
    def xy(poly):
        return list(map(tuple, np.rint((poly - low) * (2 * scale)).astype(int).tolist()))
    curves = [[xy(p) for p in family] for family in shapes]
    # Each drawing uses one-channel masks, both to avoid resampling the
    # full RGBA artwork twice and to keep the two inks separate.
    mask = Image.new('L', dims2)
    pen = ImageDraw.Draw(mask)
    boundary = curves[0] if draw_red else (curves[1] if draw_blue else [])
    if boundary: pen.polygon(boundary[0], fill=255)
    for hole in boundary[1:]:
        pen.polygon(hole, fill=0)
    canvas = Image.new('RGB', dims, background)
    canvas.paste('white', (0, 0, *dims), mask.resize(dims, Image.Resampling.BILINEAR))
    art_size = tuple(np.maximum(1, np.rint(np.array([width, height]) * scale).astype(int)))
    img = im.resize(art_size, Image.Resampling.BICUBIC, reducing_gap=2.0)
    canvas.paste(img, tuple(np.rint(-low * scale).astype(int)), img)
    colors=('#143bff','#ef1626') if red_kiss else ('#ef1626','#143bff')
    for enabled, family, color in zip((draw_red,draw_blue),curves,colors):
        if not enabled: continue
        mask.paste(0, (0, 0, *dims2))
        for poly in family:
            pen.line(poly + poly[:1], fill=255, width=5, joint='curve')
        canvas.paste(color, (0, 0, *dims), mask.resize(dims, Image.Resampling.BILINEAR))
    out = io.BytesIO()
    canvas.save(out, format='PNG', compress_level=1)
    return out.getvalue()


@lru_cache(maxsize=8)
def _cached(file_key, edge, overall, inner, outer, bridge, smooth, changes, show_blue, show_red, red_kiss, trim):
    with studio.trim_distance(trim):
        return _fit(file_key, edge, overall, inner, outer, bridge, smooth, changes, show_blue, show_red, red_kiss)


def _fit(file_key, edge, overall, inner, outer, bridge, smooth, changes, show_blue, show_red, red_kiss):
    im, removed = _artwork(file_key, edge)
    detect_gaps = edge[0] in studio.EDGE_MODES[1:]
    # Geometry and stored edit tags use v1.3 role IDs. The external flags,
    # proof colors and native project settings always use literal colors.
    draw_blue,draw_red=show_blue,show_red
    if red_kiss: show_blue,show_red=draw_red,draw_blue
    overall_mm = overall * 25.4
    inner_mm, outer_mm = inner / 1000 * 25.4, outer / 1000 * 25.4
    art_mm = overall_mm - 2 * (inner_mm + outer_mm)
    if art_mm <= 1.e-8:
        raise ValueError('Increase overall size or reduce outline spacing.')
    # This is the same physical-space fitter used before placement in sticker_sheet.
    history = paint.cut_edits(json.loads(changes))
    width, height, blue, red, links, corrected = refine.fit(
        im, art_mm, overall_mm, inner_mm, outer_mm, .045, bridge, smooth, history, show_blue, show_red,
        detect_gaps=detect_gaps)
    blue, red, widths = studio._finish_joins(blue,red,links,bridge,im,width,height,show_blue,show_red,
                                            edited=bool(history),detect_gaps=detect_gaps)
    x0, y0, x1, y1 = studio.bounds([(True, red[0])])
    dimensions = [round((x1 - x0) / 25.4, 6), round((y1 - y0) / 25.4, 6)]
    report = dict(copies=1, connections=len(links), overall_in=max(dimensions),
                  links=[(np.asarray([a,b]).reshape(4)/max(width,height)).tolist() for a,b in links],
                  outer_size_in=dimensions, join_widths_mm=widths, removed_white_pixels=removed,
                  ppi=round(25.4 * max(im.size) / max(width, height)),
                  bridge_target_in=bridge if links else None,
                  art_mm=[round(width, 5), round(height, 5)], offsets_in=[inner / 1000, outer / 1000],
                  draw_blue=draw_blue, draw_red=draw_red, red_kiss=red_kiss, smoothness=smooth,
                  nodes=[len(blue[0])*show_blue, len(red[0])*show_red], self_gap_in=studio.trim_thou()/1000,
                  missing_insets=studio._missing_insets(blue,red) if show_red else 0,
                  corrected=corrected, interior_cuts=[(len(blue) - 1)*show_blue, (len(red) - 1)*show_red])
    return report, blue, red, width, height


def _settings(req):
    """Return one sticker PNG and geometry metadata. The worker can reuse this cache.

    Artwork, size and border settings affect shape. Page gaps, output names
    and material profiles cannot affect this drawing, so are deliberately omitted.
    """
    path = Path(req['source']).absolute()
    if path.suffix.lower() not in studio.IMAGE_SUFFIXES:
        raise ValueError('Choose a PNG, JPG or WebP image.')
    stat = path.stat()
    file_key = (path, stat.st_dev, stat.st_ino, stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns)
    overall, inner, outer, bridge = (req[k] for k in ('size', 'inner', 'outer', 'join'))
    longest=max(studio.page_inches(req.get('paper','12x12')))
    if not 0 < overall < longest:
        raise ValueError(f'Choose an overall size between 0 and {longest:g} inches.')
    if not 5 <= inner <= 250 or not 5 <= outer <= 250:
        raise ValueError('Choose 0.005 to 0.250 in for each outline.')
    if not .08 <= bridge <= .6:
        raise ValueError('Choose a join width between 0.08 and 0.60 inch.')
    edge = studio.edge_policy(req['border'], req.get('aggression',50))
    return (file_key, edge, overall, inner, outer, bridge, req.get('smoothness',studio.default_smoothness(edge[0])),
            json.dumps(req.get('edits') or [],separators=(',',':'),sort_keys=True),
            req.get('draw_blue', True),req.get('draw_red', True),req.get('red_kiss',True),
            studio.check_trim(req.get('trim',25)))


@lru_cache(maxsize=8)
def _paint(*args):
    info, blue, red, width, height = _cached(*args)
    im = _visible_art(args)
    blue_on,red_on=info['draw_blue'],info['draw_red']
    if info['red_kiss']: blue_on,red_on=red_on,blue_on
    return _proof(im,width,height,red,blue,blue_on,red_on,info['red_kiss']), info


def preview(req):
    png, info = _paint(*_settings(req))
    return png, info.copy()


def editor(req):
    """Give the editor the original fitted paths and a clean, transparent art layer.
    Do not bake moves into the scene. The editor must be able to undo them all.
    """
    args = _settings(dict(req, edits=[]))
    im, _ = _artwork(*args[:2])
    info, blue, red, width, height = _cached(*args)
    span=max(width,height)
    art=im
    if max(im.size)>2100:
        art=im.copy()
        art.thumbnail((2100,2100),Image.Resampling.LANCZOS)
    buf=io.BytesIO()
    art.save(buf,format='PNG',compress_level=1)
    snapshots=[]
    moves=req.get('edits') or []
    # Leave the base paths available even if a new offset makes one of the
    # previous operations unsafe. Undo and Reset must remain accessible.
    # Only the last refit can be visible. Earlier checkpoints are requested
    # on Undo, keeping this response small even for long editing sessions.
    for i in range(len(moves)-1,-1,-1):
        op=moves[i]
        if not op.get('redraw') or paint.erases_art(op): continue
        try:
            result=redraw(dict(req, edits=moves[:i+1]))
            snapshots.append(dict(index=i, contours=result['contours'], art_mm=result['art_mm'],links=result['links']))
            break
        except ValueError as exc:
            snapshots.append(dict(index=i, error=str(exc)))
            break
    scene=dict(info, contours=_contours(blue, red, span), refits=snapshots, crop_px=im.info['crop_px'])
    if snapshots and 'error' not in snapshots[0]:
        scene['missing_insets']=result['missing_insets']
        scene['outer_size_in']=result['outer_size_in']
    return buf.getvalue(),scene


def redraw(req):
    """Refit and validate using the same rules as the exported cut paths."""
    info, blue, red, width, height = _cached(*_settings(req))
    return dict(info, contours=_contours(blue, red, max(width,height)))


def _contours(blue, red, span):
    shapes=[]
    for color,family in (('blue',blue),('red',red)):
        for loop in family:
            points=studio.flatten_outline(loop,.0015)/span
            delta=np.roll(points,-1,axis=0)-points
            # Even long straight edges need drag targets near the brush center.
            n=np.maximum(1,np.ceil(np.linalg.norm(delta,axis=1)*1100).astype(int))
            i=np.repeat(np.arange(len(points)),n)
            t=(np.arange(len(i))-(n.cumsum()-n)[i])/n[i]
            coords=(points[i]+delta[i]*t[:,None]).astype('<f4')
            shapes.append(dict(line=color,xy=base64.b64encode(coords.tobytes()).decode('ascii')))
    return shapes
