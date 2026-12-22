"""Local worker for the desktop application. One request at a time, no network."""
import base64
import json
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))
import studio3 as studio
import quick
import sheet_view
import estimate


def _single(req, notify):
    source = Path(req['source'])
    if not source.is_file() or source.suffix.lower() not in studio.IMAGE_SUFFIXES:
        raise ValueError('Choose a PNG, JPG or WebP image.')
    blue = req.get('blue') or (16, 8, 1)
    red = req.get('red') or (38, 8, 1)
    blob, report = studio.sticker_sheet(
        source, overall_in=req['size'], inner_thou=req['inner'], outer_thou=req['outer'],
        gap=req['gap'] / 1000, bridge=req['join'], border=req['border'], progress=notify,
        aggression=req.get('aggression',50), blue_settings=blue, red_settings=red, smoothness=req.get('smoothness'),
        edits=req.get('edits'),draw_blue=req.get('draw_blue',True),draw_red=req.get('draw_red',True),
        draw_perimeter=req.get('draw_perimeter',True),draw_dot=req.get('draw_dot',True),
        red_kiss=req.get('red_kiss',True),paper=req.get('paper','12x12'),
        registration=req.get('registration','5a'),trim=req.get('trim',25),scene=True)
    _, pixels, _ = studio.read_bitmap_resource(studio.sections(blob)[1])
    report['ppi'] = round(25.4 * max(pixels) / max(report['art_mm']))
    return blob, report


def generate(req, folder, notify):
    """Build and verify a complete native job only for Sheet preview or Start."""
    if req.get('stickers') or req.get('balance') or req.get('manual'):
        import mixed
        blob, report = mixed.generate(req, notify)
    else:
        blob, report = _single(req, notify)
    notify('Drawing sheet preview')
    (folder / 'sheet.png').write_bytes(sheet_view.render(blob))
    (folder / 'project.studio3').write_bytes(blob)
    return report


def send(line):
    print(line, flush=True)


def serve(requests):
    # Prefixes distinguish progress, error and completion. The single preview
    # stays in memory and never invokes the packer or the project writer.
    for raw in requests:
        try:
            message = json.loads(raw.decode('utf-8-sig'))
            req = message['job']
            # A 1.3 window left running during an in-place upgrade can
            # restart its private worker. Match that old UI for that window.
            req.setdefault('red_kiss',False)
            if message['mode'] == 'duplicate':
                import mixed_pack
                row = mixed_pack.duplicate(message['outlines'], req['previous'], req['fill_index'],
                                           req['paper'], req['draw_dot'], req['gap'])
                send('=' + json.dumps(dict(placements=[row]), allow_nan=False))
            elif message['mode'] == 'layout':
                import mixed
                _, info = mixed.generate(req, lambda phase: send('+' + phase), layout_only=True)
                send('=' + json.dumps(info, allow_nan=False))
            elif message['mode'] == 'estimate':
                send('=' + json.dumps(dict(copies=int(estimate.count(req)))))
            elif message['mode']=='redraw':
                send('=' + json.dumps(quick.redraw(req),allow_nan=False))
            elif message['mode'] in ('sticker','editor','live'):
                if message['mode'] == 'live':
                    import mixed
                    png, info = mixed.generate(req, lambda phase: send('+' + phase), live=True)
                else:
                    png, info = (quick.preview if message['mode']=='sticker' else quick.editor)(req)
                encoded = base64.b64encode(png)
                send('=' + json.dumps(info, allow_nan=False))
                sys.stdout.buffer.write(encoded + b'\n')
                sys.stdout.buffer.flush()
            elif message['mode'] == 'sheet':
                folder = Path(message['directory'])
                info = generate(req, folder, lambda phase: send('+' + phase))
                send('=' + json.dumps(info, allow_nan=False))
            else:
                raise ValueError('Unknown preview mode.')
        except BrokenPipeError:
            return
        except Exception as exc:
            reason = str(exc).replace('--border keep', 'None for Edge Detection')
            send('!' + json.dumps(reason or 'Check the artwork and settings.'))


if __name__ == '__main__':
    # Warm up image decoders before the first preview.
    from PIL import JpegImagePlugin, PngImagePlugin, WebPImagePlugin
    serve(sys.stdin.buffer)
