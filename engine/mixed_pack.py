"""Count-constrained nesting for mixed sheets. Dimensions and gaps are in mm.

Each pose is (design index, degrees clockwise on paper, x, y). The origin
matches studio3._move_path, not the top-left corner of the rotated bounds.
The search only proposes layouts. Each accepted layout also has to pass a
separate continuous segment-distance test on the actual flattened outlines.
"""
import heapq
import math
import random

import numpy as np

import studio3 as s
import rust_pack


class NoRoom(ValueError):
    """A search exhausted its candidates, as distinct from invalid geometry."""


def _rotate(edge, angle):
    a = math.radians(angle)
    c, t = math.cos(a), math.sin(a)
    return edge @ np.array(((c, t), (-t, c)))


def _polygon(edges, pose):
    i, angle, x, y = pose
    return _rotate(edges[i], angle) + (x, y)


def _aligned(edge):
    # A long straight side often identifies the true artwork orientation
    # more accurately than a fixed angular increment can.
    delta = np.roll(edge, -1, axis=0)-edge
    dx, dy = delta[np.sum(delta*delta, axis=1).argmax()]
    base = round(-math.degrees(math.atan2(dy, dx)) % 90, 6)
    return () if base % 5 == 0 else tuple(base+a for a in (0, 90, 180, 270))


def _valid(polys, sheet, dot, gap):
    wall = s._CheckRing(sheet)
    rings = [s._CheckRing(poly) for poly in polys]
    # A sliding window leaves only near neighbours for detailed checks.
    # Touching a clearance boundary is allowed; use the same epsilon in
    # this filter as in the independent export check.
    separation = max(0., gap - 1e-9)
    active = []
    marker = None if dot is None else s._CheckRing(dot)
    if marker is not None:
        rings.append(marker)
    for shape in sorted(rings, key=lambda r: r.left):
        if (shape is not marker and
                (not wall.contains(shape.p[0]) or
                 s._check_distance(shape, wall, separation) < separation)):
            return False
        active = [r for r in active if shape.left - r.right < separation]
        for other in active:
            if shape.top-other.bottom >= separation or other.top-shape.bottom >= separation:
                continue
            if (s._check_distance(shape, other, separation) < separation or
                    shape.contains(other.p[0]) or other.contains(shape.p[0])):
                return False
        active.append(shape)
    return True


def _retained(previous, counts):
    # A prior layout is a hint only. Never mutate it (undo on failure),
    # and never trust it to still fit after a size, gap or paper change.
    left = list(counts)
    poses = []
    for i, a, x, y in previous or ():
        if (i == int(i) and 0 <= i < len(left) and left[int(i)] and
                all(math.isfinite(v) for v in (a, x, y))):
            i = int(i)
            poses.append((i, a, x, y))
            left[i] -= 1
    return poses, left


class _Sweep:
    """Slide each rotated profile along a stepped page or the current skyline.

    Horizontal translation is continuous. The vertical pitch only affects the
    candidate positions, not the required clearance. Strip extrema and the
    round expansion include the entire curve segment between samples.
    """

    def __init__(self, edges, sheet, dot, gap, h, transpose=False):
        self.edges, self.gap, self.h, self.transpose = edges, gap, h, transpose
        wall = self.axis(sheet)
        x, y = wall.T
        side = x <= (x.min() + x.max()) / 2
        cross = side != np.roll(side, -1)
        ends = np.c_[y[cross], np.roll(y, -1)[cross]]
        top, bottom = ends[np.argsort(ends.mean(axis=1))]
        self.y0 = float(top.max() + gap)
        self.span = float(bottom.min() - gap - self.y0)
        self.width = float(np.ptp(x) - 2*gap)
        self.pad = int(gap/h) + 1
        self.n = int(max(0, self.span)/h) + 1 + 2*self.pad
        left, right = s._nest_strips(wall, h, self.n, self.y0-self.pad*h, True)
        self.left = np.maximum(left, x.min())
        self.right = np.minimum(right, x.max())
        self.rows = h*np.arange(self.n)
        self.cache = {}
        self.turns = {}
        # One hard-sort pass can need 76 turns per distinct design. A fixed
        # 2048-turn limit used to drop the whole search back to Python at 27
        # designs, then discard the profiles mid-pass. Scale the bound with
        # page resolution so small stickers can share more orientations.
        self.capacity = min(16384, (128 << 20)//(self.n*12+2048))
        dy = (max(0, k-1)*h for k in range(self.pad+1))
        self.clearance = np.array([max(0, gap*gap-d*d)**.5 for d in dy], dtype=np.float64)
        self.aligned = [_aligned(p) for p in edges]
        # The real marker is next to a stepped corner. Where no lane can
        # pass between the dot and the wall, fold it into the wall once.
        self.marker = []
        if dot is not None and (obs := self.obstacle(dot)) is not None:
            base, a, b = obs
            sl = slice(base, base+len(a))
            if np.all(a-self.left[sl] < 2*gap):
                self.left[sl] = np.maximum(self.left[sl], b)
            elif np.all(self.right[sl]-b < 2*gap):
                self.right[sl] = np.minimum(self.right[sl], a)
            else:
                self.marker = [obs]

    def axis(self, p):
        return p[:, ::-1] if self.transpose else p

    def shape(self, i, angle):
        key = i, angle
        if key in self.cache:
            return self.cache[key]
        p = self.axis(_rotate(self.edges[i], angle))
        low = p.min(axis=0)
        w, h = p.max(axis=0)-low
        choice = None
        if w <= self.width+1e-9 and h <= self.span+1e-9:
            m = min(int(h/self.h) + 1, self.n-2*self.pad)
            rows = int(max(0, self.span-h)/self.h)+1
            points = p-low
            profile = rust_pack.profile(self, points, m, rows)
            if profile is None:
                raw = s._nest_strips(points, self.h, m)
                a, b = s._nest_expand(raw, self.gap, self.h, self.pad)
                limit = s._nest_offsets(self.right, b, False)[:rows]
                profile = raw[1], a, b, limit
            choice = (angle, low, w, h, *profile)
        # Keep a mixed job with hundreds of distinct small designs from
        # retaining a full page of offsets for every single orientation.
        if len(self.cache) >= self.capacity:
            self.cache.clear()
            self.turns.clear()
        self.cache[key] = choice
        return choice

    def obstacle(self, poly):
        p = self.axis(poly)
        base = self.y0-self.pad*self.h
        lo = max(0, int((p[:, 1].min()-base)/self.h))
        end = min(self.n, int((p[:, 1].max()-base)/self.h)+1)
        if end > lo:
            left, right = s._nest_strips(p, self.h, end-lo, base+lo*self.h)
            return lo, left, right

    def starts(self, sky, a, b, rows, fixed):
        first = s._nest_offsets(sky, a)[:rows]
        if not fixed:
            return first
        # Frozen copies can have usable space behind them. Compute forbidden
        # x intervals at each candidate y and walk to the first free x.
        intervals = []
        pad = len(a)-1
        for base, left, right in fixed:
            start = max(0, base-pad)
            end = min(rows, base+len(left))
            if start >= end:
                continue
            section = slice(start-base+pad, end-base+pad)
            low = s._nest_offsets(np.pad(left, pad, constant_values=np.inf),
                                  b, False)[section]
            high = s._nest_offsets(np.pad(right, pad, constant_values=-np.inf), a)[section]
            intervals.append((slice(start, end), low, high))
        for _ in range(len(intervals)+1):
            moved = False
            for where, low, high in intervals:
                view = first[where]
                bad = (view > low) & (view < high)
                if bad.any():
                    view[bad] = high[bad]
                    moved = True
            if not moved:
                break
        return first

    def _obstacles(self, frozen, skyline_only):
        sky = self.left.copy()
        fixed = self.marker.copy()
        for p in frozen:
            obs = self.obstacle(p)
            if obs is None:
                continue
            if skyline_only:
                base, _, right = obs
                sl = slice(base, base+len(right))
                sky[sl] = np.maximum(sky[sl], right)
            else:
                fixed.append(obs)
        fixed.sort(key=lambda obs: obs[1].min())
        return sky, fixed

    def batch(self, jobs):
        # Multiple independent hard-sort passes share the same shape cache.
        # Replay in input order so thread scheduling never breaks a tie.
        sky, fixed = self._obstacles((), False)
        results = rust_pack.arrange(self, sky, fixed, jobs)
        if results is not None:
            return results
        return [self._reference(order, angles, slope, sky.copy(), fixed, seed, partial)
                for order, angles, slope, seed, partial in jobs]

    def arrange(self, order, angles, slope, frozen=(), first_turn=None, skyline_only=False, partial=False):
        sky, fixed = self._obstacles(frozen, skyline_only)
        results = rust_pack.arrange(self, sky, fixed, [(order, angles, slope, first_turn, partial)])
        if results is not None:
            return results[0]
        return self._reference(order, angles, slope, sky, fixed, first_turn, partial)

    def _reference(self, order, angles, slope, sky, fixed, first_turn, partial):
        placed = []
        penalty = self.rows*slope
        cache = {}
        profiles = {}
        reuse = not fixed and len(order) >= 6
        for step, i in enumerate(order):
            best, pick = math.inf, None
            for angle in (angles+self.aligned[i] if len(angles) > 4 else angles):
                shape = self.shape(i, angle)
                if shape is None:
                    continue
                _, low, w, h, right, a, b, limit = shape
                if reuse and angle in profiles:
                    x = profiles[angle][0]
                else:
                    x = self.starts(sky, a, b, len(limit), fixed)
                    if reuse:
                        profiles[angle] = x, a
                score = x + penalty[:len(x)]
                score[x > limit+1e-9] = np.inf
                row = int(score.argmin())
                cost = score[row]+w+slope*h
                if cost < best:
                    best, pick = cost, (angle, float(x[row]), row, low, right)
                    if not placed and first_turn == angle:
                        break
            if pick is None:
                return placed if partial else None
            angle, x, row, low, right = pick
            dx, dy = x-low[0], self.y0+row*self.h-low[1]
            if self.transpose:
                dx, dy = dy, dx
            placed.append((i, angle, float(dx), float(dy)))
            start = row+self.pad
            view = sky[start:start+len(right)]
            np.maximum(view, x+right, out=view)
            if not reuse or step+1 == len(order):
                continue
            if order[step+1] != i:
                profiles.clear()
                cache.clear()
                continue
            # Each added copy can only push the skyline to the right. For a
            # repeated design update the affected offsets from the relative
            # separation of two orientations, instead of rescanning the page.
            for turn, (starts, a) in profiles.items():
                key = angle, turn
                if key not in cache:
                    padded = np.pad(right, len(a)-1, constant_values=-np.inf)
                    cache[key] = s._nest_offsets(padded, a)
                base = start-len(a)+1
                lo, hi = max(0, base), min(len(starts), start+len(right))
                if hi > lo:
                    window = starts[lo:hi]
                    np.maximum(window, x+cache[key][lo-base:hi-base], out=window)
        return placed

    def shelves(self, order, partial=False):
        """Allow exactly touching clearance zones on tightly tiled rows.

        Unlike the contour sweep, bounding boxes can be stacked vertically
        without advancing to a sampled y. This preserves, for example, the
        last row of squares when the available space is an exact multiple.
        """
        x, y, bottom = -math.inf, self.y0, self.y0
        placed = []
        for i in order:
            pick = None
            for top, start in ((y, x), (bottom+self.gap, -math.inf)):
                for angle in (0, 90):
                    shape = self.shape(i, angle)
                    if shape is None:
                        continue
                    _, low, w, h = shape[:4]
                    if top+h > self.y0+self.span+1e-9:
                        continue
                    a = self.pad + math.floor((top-self.y0-self.gap)/self.h)
                    b = self.pad + math.floor((top+h-self.y0+self.gap)/self.h)
                    sl = slice(max(0, a), b+1)
                    left = max(start, self.left[sl].max()+self.gap)
                    if left+w > self.right[sl].min()-self.gap+1e-9:
                        continue
                    cost = max(bottom, top+h), left+w
                    if pick is None or cost < pick[0]:
                        pick = cost, angle, left-low[0], top-low[1], top
            if pick is None:
                return placed if partial else None
            (bottom, right), angle, dx, dy, y = pick
            x = right+self.gap
            if self.transpose:
                dx, dy = dy, dx
            placed.append((i, angle, float(dx), float(dy)))
        return placed


def _cost(polys):
    # Empty lanes are more useful than small scraps scattered across the
    # sheet. Prefer the tightest occupied rectangle, then the shortest span.
    lo = np.min([p.min(axis=0) for p in polys], axis=0)
    hi = np.max([p.max(axis=0) for p in polys], axis=0)
    w, h = hi-lo
    return float(w*h), float(w+h)


def pack(edges, counts, sheet, dot, gap, hard=False, previous=None, notify=None, *, _boards=None):
    """Place *all* requested copies, or fail without changing the prior sheet."""
    if (not len(edges) or len(edges) != len(counts) or
            any(type(c) is not int or c < 0 for c in counts) or not sum(counts)):
        raise ValueError('Choose a positive number of stickers for this sheet.')
    if not math.isfinite(gap) or gap <= 0:
        raise ValueError('Clearance must be positive.')
    edges = [s._CheckRing(p).p for p in edges]
    sheet = s._CheckRing(sheet).p
    if dot is not None:
        dot = s._CheckRing(dot).p
    notify = notify or (lambda _: None)
    overflow = 'No room for all requested stickers with the current size and gap.'
    retained, remaining = _retained(previous, counts)
    old = [_polygon(edges, pose) for pose in retained]
    if old and not _valid(old, sheet, dot, gap):
        retained, remaining, old = [], counts, []
    best, score = None, (math.inf, math.inf)
    if not sum(remaining):
        if not hard:
            return retained
        best, score = retained, _cost(old)

    areas = [abs(s._area(p)) for p in edges]
    # Disjoint half-gap expansions must fit within the sheet. A disk has
    # the least possible expanded area for a given original area.
    demand = sum(c*(math.sqrt(area)+math.sqrt(math.pi)*gap/2)**2
                 for c, area in zip(counts, areas))
    if demand > abs(s._area(sheet))+1e-7 or min(np.ptp(sheet, axis=0)) < 2*gap:
        notify('Hard sort: checking minimum area and clearance')
        raise NoRoom(overflow)
    ids = sorted(range(len(edges)), key=areas.__getitem__, reverse=True)
    all_copies = [i for i in ids for _ in range(counts[i])]
    add = [i for i in ids for _ in range(remaining[i])]
    n = len(all_copies)
    quarters = (0, 90, 180, 270)
    pitch = min(.65, max(.22, min(math.sqrt(a) for a in areas)/95))
    # A fill retries the same artwork, paper, gap and marker at different
    # quantities. Share only immutable profiles within that one request.
    def get_board(step, swap):
        key = step, swap
        if _boards is None:
            return _Sweep(edges, sheet, dot, gap, step, swap)
        if key not in _boards:
            _boards[key] = _Sweep(edges, sheet, dot, gap, step, swap)
        return _boards[key]

    board = get_board(pitch, False)

    def accept(trial):
        nonlocal best, score
        if not trial:
            return False
        polys = [_polygon(edges, pose) for pose in trial]
        rank = _cost(polys)
        if rank < score and _valid(polys, sheet, dot, gap):
            best, score = trial, rank
            return True
        return False

    if add:
        trial = board.arrange(add, quarters, 1., old, skyline_only=True)
        if trial is None and old:
            trial = board.arrange(add, quarters, 1., old)
        if trial and accept(retained+trial) and not hard:
            return best

    notify('Hard sort: testing rotations and interlocking contours')
    angles = quarters + tuple(a for a in range(0, 360, 5) if a % 90)
    if old and len(add) == 1:
        trial = board.arrange(add, angles, 1., old)
        if trial and accept(retained+trial) and not hard:
            return best

    # Search across and down the page. Vary the order, the first orientation
    # and the relative cost of expanding each axis to escape greedy dead ends.
    rng = random.Random(497)
    passes = max(6, min(20, 480//n))
    for swap in (False, True):
        sweep = get_board(pitch, True) if swap else board
        accept(sweep.shelves(all_copies))
        jobs = []
        for k in range(passes//2):
            order = all_copies.copy()
            if k % 4 == 1:
                order.reverse()
            elif k % 4 == 2:
                rng.shuffle(order)
            elif k % 4 == 3:
                order.sort(key=lambda i: np.ptp(edges[i], axis=0).max(), reverse=True)
            slope = (1., .06, .4, 2.4, .02)[k % 5]
            turns = angles
            if k > 0 and n > 60:
                turns = quarters + tuple(range((k*5) % 30, 360, 30))
            seed = None
            if k >= 3:
                seed = angles[rng.randrange(len(angles))]
                turns = (seed,) + turns
            jobs.append((order, turns, slope, seed, False))
        for trial in sweep.batch(jobs):
            accept(trial)

    # Finer strips recover narrow fits that a coarse skyline might miss.
    if best is None:
        notify('Hard sort: refining tight fits')
        for swap in (False, True):
            fine = get_board(max(.09, pitch/3), swap)
            jobs = [(all_copies, angles if n <= 35 else quarters, slope, None, False)
                    for slope in (.1, 1., 5.)]
            for trial in fine.batch(jobs):
                if accept(trial):
                    return best
        raise NoRoom(overflow)
    return best


def pack_balanced(edges, counts, sheet, dot, gap, previous=None, notify=None, *,
                  equal_additions=False, families=None):
    """Fill in fair rounds, then re-test individual additions after every sort.

    Equal Fill balances only the additions. Automatic previews balance the
    final quantities. Existing counts are lower bounds. A failed attempt never
    replaces the last verified layout, including a page that was already full.
    """
    notify = notify or (lambda _: None)
    if sum(counts) > 4096:
        raise ValueError('Print and Cut supports up to 4096 stickers per sheet.')
    # The sweep bounds its rotation cache. Reuse it across every candidate
    # count, especially the final one-per-design attempts on a crowded sheet.
    sort_boards = {}
    best = pack(edges, counts, sheet, dot, gap, previous=previous, notify=notify,
                _boards=sort_boards)
    totals = list(counts)
    areas = [abs(s._area(edge)) for edge in edges]
    costs = [(math.sqrt(a)+math.sqrt(math.pi)*gap/2)**2 for a in areas]
    capacity = abs(s._area(sheet)) + 1e-7
    pitch = min(.65, max(.22, min(math.sqrt(a) for a in areas)/95))
    boards = []
    # Different sizes of the same source have distinct packing outlines but
    # share one quantity. Only the first size gets extra copies during fill.
    fixed = [0]*len(counts)
    eligible = range(len(totals))
    if families is not None:
        eligible = range(max(families)+1)
        for i in range(len(eligible), len(counts)):
            fixed[families[i]] += counts[i]

    def priority(i, total):
        # Keep the same starting point across all hard-sort passes. For
        # an odd last slot prefer the less represented design on a tie.
        added = total - fixed[i] - counts[i]
        return (added if equal_additions else total, total, costs[i], i)

    def candidates():
        # Use the same conservative area bound as pack().
        free = capacity - sum(n*c for n, c in zip(totals, costs))
        queue = [priority(i, totals[i]+fixed[i]) for i in eligible]
        heapq.heapify(queue)
        order = []
        while queue and len(best)+len(order) < 4096:
            _, n, cost, i = heapq.heappop(queue)
            if cost <= free:
                order.append(i)
                free -= cost
                heapq.heappush(queue, priority(i, n+1))
        return order

    def extend(order):
        # Each sweep tries a whole round-robin run. Mandatory copies come
        # first, so any longer prefix has all of them plus fair additions.
        if not boards:
            for swap in (False, True):
                if (pitch, swap) not in sort_boards:
                    sort_boards[pitch, swap] = _Sweep(edges, sheet, dot, gap, pitch, swap)
                boards.append(sort_boards[pitch, swap])
        required = [i for i in sorted(range(len(totals)), key=areas.__getitem__, reverse=True)
                    for _ in range(totals[i])]
        old = [_polygon(edges, p) for p in best]
        longest = best
        for board in boards:
            fresh = board.arrange(order, (0, 90, 180, 270), 1., old,
                                  skyline_only=True, partial=True)
            for trial in (best+fresh, board.shelves(required+order, partial=True),
                          board.arrange(required+order, (0, 90, 180, 270), 1., partial=True)):
                if len(trial)>len(longest) and _valid(
                        [_polygon(edges, p) for p in trial], sheet, dot, gap):
                    longest = trial
                    if len(longest) == len(best)+len(order):
                        return longest
        return longest

    while len(best) < 4096:
        order = candidates()
        if not order:
            break
        trial = extend(order)
        if len(trial) > len(best):
            for i in order[:len(trial)-len(best)]:
                totals[i] += 1
            best = pack(edges, totals, sheet, dot, gap, hard=True, previous=trial,
                        notify=notify, _boards=sort_boards)
            # Compression can open up another balanced run.
            continue

        # A blocked design must not prevent a smaller or rotated sticker
        # from using the final pocket. Test the new copy *inside* Hard Sort
        # so the existing sheet can move to make room for it.
        free = capacity - sum(n*c for n, c in zip(totals, costs))
        for i in sorted(eligible, key=lambda i: priority(i, totals[i]+fixed[i])):
            if costs[i] > free:
                continue
            request = totals.copy()
            request[i] += 1
            try:
                trial = pack(edges, request, sheet, dot, gap, hard=True,
                             previous=best, notify=notify, _boards=sort_boards)
            except NoRoom:
                continue
            best, totals = trial, request
            break
        else:
            break
    return best


def duplicate(outlines, rows, donor, paper, draw_dot, gap_thou):
    """Place one copy around a fixed editor selection, without repacking it."""
    from sheet_scene import read_pose
    if not rows or type(donor) is not int or not 0 <= donor < len(rows):
        raise ValueError('Choose a sticker on the sheet to duplicate.')
    if len(rows) >= 4096:
        raise NoRoom('A sheet can have up to 4096 stickers.')
    poses = [read_pose(row) for row in rows]
    edges = [np.asarray(points, dtype=float).reshape(-1, 2) for points in outlines]
    sheet, dot = s._sheet_guides(draw_dot, paper)
    gap = gap_thou*.0254
    if not .05*25.4-1.e-6 <= gap <= 25.4 or any(not 0 <= p[0] < len(edges) for p in poses):
        raise ValueError('Check the sheet gap and sticker list.')
    frozen = [_polygon(edges, p[:4]) if len(p)==4 else
              _rotate(edges[p[0]]*p[4], p[1])+p[2:4] for p in poses]
    if not _valid(frozen, sheet, dot, gap+.004):
        raise ValueError('Move overlapping stickers or fix sheet clearance before adding a copy.')
    source = poses[donor]
    shape = edges[source[0]]*(source[4] if len(source)>4 else 1.)
    board = _Sweep([shape], sheet, dot, gap+.012, .32)
    quarters = (0, 90, 180, 270)
    # Prefer the original orientation. Keep each placed copy exactly where
    # the user left it, including nonuniform sizes within a single design.
    for angles, skyline in (((source[1],), True), (quarters, False),
                            (tuple(range(0,360,15)), False)):
        trial = board.arrange([0], angles, 1., frozen, skyline_only=skyline, partial=True)
        if trial and _valid(frozen+[_polygon([shape], trial[0])], sheet, dot, gap+.004):
            return [source[0], *map(float, trial[0][1:]), *source[4:]]
    raise NoRoom('No open space for another copy. Move or shrink a sticker, or use Hard Sort.')


def pack_up_to(edges, counts, sheet, dot, gap, index, limit=None, previous=None, notify=None):
    '''Add as many copies of one design as possible, never dropping another.

    counts is the last accepted request. limit is an absolute target for the
    selected design, or None for Max. A failed search keeps the original
    positions. A burst of clicks runs one search, not one per copy.
    '''
    if (type(index) is not int or not 0 <= index < len(counts) or
            limit is not None and (type(limit) is not int or limit < counts[index])):
        raise ValueError('Choose a sticker and a valid target quantity.')
    notify = notify or (lambda _: None)
    # Usually a cheap validity check. Do not trust positions from a different
    # paper size, outline edit, or gap setting.
    best = pack(edges, counts, sheet, dot, gap, previous=previous, notify=notify)
    start = len(best)
    target = 4096 if limit is None else min(4096, start + limit - counts[index])
    if target <= start:
        return best

    areas = [abs(s._area(p)) for p in edges]
    # Disjoint half-gap expansions give a safe upper bound. A maximum
    # request need never search beyond this many copies.
    costs = [(math.sqrt(area)+math.sqrt(math.pi)*gap/2)**2 for area in areas]
    available = abs(s._area(sheet)) - sum(c*v for c, v in zip(counts, costs))
    ceiling = start + math.floor((available+1e-7) / costs[index])
    if ceiling <= start:
        notify('Hard sort: checking minimum area and clearance')
        return best
    goal = min(target, ceiling)
    pitch = min(.65, max(.22, min(math.sqrt(a) for a in areas)/95))
    board = _Sweep(edges, sheet, dot, gap, pitch)
    old = [_polygon(edges, p) for p in best]
    original = best
    add = [index]*(goal-start)
    quarters = (0, 90, 180, 270)

    def consider(trial):
        nonlocal best
        # Only same-design copies are optional; each complete reflow puts
        # its mandatory designs first. A shorter prefix cannot replace best.
        if len(trial)>len(best) and _valid([_polygon(edges, p) for p in trial], sheet, dot, gap):
            best = trial
        return len(best) == goal

    # Rapid increments normally extend the current layout without disturbing
    # any placed copy. Keep the useful prefix when several won't fit.
    fresh = board.arrange(add, quarters, 1., old, skyline_only=True, partial=True)
    if consider(original+fresh):
        return best
    # Look for gaps behind the silhouette before moving any existing copy.
    if (len(old) <= 64 and len(add) <= 32) or len(add) <= 4:
        fresh = board.arrange(add, quarters, 1., old, partial=True)
        if consider(original+fresh):
            return best

    notify('Hard sort: testing rotations and interlocking contours')
    fixed = [i for i in sorted(range(len(counts)), key=areas.__getitem__, reverse=True)
             if i != index for _ in range(counts[i])]
    extras = [index]*(goal-start)
    selected = [index]*counts[index]
    order = fixed+selected+extras
    angles = quarters + tuple(a for a in range(0, 360, 5) if a%90)
    # The two sweep axes, shelf tiling and several priorities share one
    # capacity search. No repeated all-or-nothing binary searches.
    sweeps = board, _Sweep(edges, sheet, dot, gap, pitch, True)
    for sweep in sweeps:
        if consider(sweep.shelves(order, partial=True)):
            return best
        jobs = [(order, quarters, slope, None, True) for slope in (.05, 1.)]
        for trial in sweep.batch(jobs):
            if consider(trial):
                return best
    # A rotated final copy can occupy a remaining pocket. An exact test
    # against frozen outlines is only worthwhile on modest sheets.
    if start <= 32 and len(best) == start:
        trial = board.arrange([index], angles, .5, old)
        if trial and consider(original+trial):
            return best
    jobs = []
    for k, (required, slope) in enumerate(((fixed+selected, .15),
                                           (selected+fixed, 1.),
                                           (fixed[::-1]+selected, 2.4))):
        # Vary turns for dense sheets without trying every orientation
        # on every copy. Small layouts use the full 5 degree sweep.
        turns = angles if len(best) <= 32 else quarters+tuple(range(5*k+5, 360, 30))
        jobs.append((required+extras, turns, slope, None, True))
    for sweep in sweeps:
        for trial in sweep.batch(jobs):
            if consider(trial):
                return best

    if fixed:
        # A run of N copies can block a row that N-1 leaves open for
        # another design. Try those earlier breaks even on a repeat Max
        # with no new placements yet. Every prefix longer than best has
        # passed the whole fixed block, so no other design can be lost.
        # Check newly reachable breaks if a pass gained room, bounded to
        # three batches per direction even on sheets with tiny stickers.
        tried = {(counts[index], 1.)}
        for _ in range(3):
            before = len(best)
            n = before-len(fixed)
            turns = angles if before <= 32 else quarters+tuple(range(10,360,30))
            breaks = [(n, 1.), (n-1, 1.)]
            if before <= 32:
                breaks.extend(((n-2, 1.), (n//2, 1.), (n, 2.4), (0, 2.4)))
            jobs = []
            for split, slope in breaks:
                if split < 0 or (split, slope) in tried:
                    continue
                tried.add((split, slope))
                order = [index]*split+fixed+[index]*(goal-len(fixed)-split)
                jobs.append((order, turns, slope, None, True))
            for sweep in sweeps:
                for trial in sweep.batch(jobs):
                    if consider(trial):
                        return best
            if len(best) == before:
                break
    # Revisit pockets behind the final skyline. This catches pieces that
    # can be inserted between copies from a previous sweep.
    if len(best) > start:
        frozen = [_polygon(edges, p) for p in best]
        additions = [index]*(goal-len(best))
        # A new skyline may expose exactly the angled pocket found by
        # pressing Max a second time. Use the same small-sheet search.
        turns, slope = (angles, .5) if len(best) <= 32 else (quarters, 1.)
        more = board.arrange(additions, turns, slope, frozen, partial=True)
        consider(best+more)
    return best
