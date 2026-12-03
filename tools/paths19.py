"""Route paths built purely from the in-game physics scan and the game's movement rules, one set per ability state.
usage: paths19.py <out.json> <flame 0/1> <grapple 0/1> <teethdoor 0/1>"""
import json, re, struct, subprocess, sys, math, time, threading
import numpy as np
from scipy.ndimage import label as _label

exec(open('/home/claude/tools/paths17.py').read().split('# ---- triangles ----')[0].replace(
    "OUT = sys.argv[1] if len(sys.argv) > 1 else 'paths.json'", "OUT = sys.argv[1]").replace(
    "html = open(f'{MAP}/pub/index.html').read()\nDATA = json.loads(re.search(r'const DATA = (\\{.*?\\});\\n', html).group(1))",
    "DATA = json.load(open(f'{MAP}/data3d.json'))"))
PLATFORMS = json.load(open('/home/claude/map/platforms.json')); RIDE_SECS = {}
FLAME, GRAPPLE, TEETH = int(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4])
VMAXS = 42.0 if FLAME else 34.0          # top run speed you can carry into a jump
STEP_UP = 1.6                             # jump height (8^2 / 40); walking steps are only 0.1 u
print('state flame=%d grapple=%d teethdoor=%d' % (FLAME, GRAPPLE, TEETH), flush=True)

def door_type(name):
    if name.startswith('OnesidedDoor'): return 1                                   # opens from behind only
    if name == 'SpectralFlameDoor': return 0 if FLAME else 2                       # sporous cave: needs the Spectral Flame
    if name == 'SpectralFlameDoor (1)': return 0 if TEETH else 2                   # Moldwood teeth door: needs 10 teeth
    if name.startswith('PollutedCanal'): return 0 if GRAPPLE else 2               # needs the slime hook
    if name == 'SwitchGate': return 2                                              # Bognus channel (remote)
    if name in ('SwitchGate (3)', 'SwitchGate (1)'): return 0                      # membrane tutorial gates (speed 30 / surf score)
    return 2

out = {'pairs': {}, 'state': [FLAME, GRAPPLE, TEETH]}
import os
for zn in (os.environ.get('ZONES') or 'moldwood,bognus,depths,membrane,moldisland,mushroom,sky').split(','):
    zn_nodes = [(i, p) for i, p in nodes if zone(p) == zn]
    if len(zn_nodes) < 2 or zn not in SCAN: continue
    sz = SCAN[zn]; cell = sz['cell']; lo = np.array(sz['lo']); nx, ny, nz = sz['dims']; dims = np.array([nx, ny, nz])
    t0 = time.time()
    solid = sz['occ'].copy()
    grid = np.where(solid, 1, 2).astype(np.uint8)
    fy = np.full((nx, ny, nz), np.nan, np.float32)
    IGN = {21, 14, 11, 19, 16}    # NPCs, pickups, enemies, gibs, icons don't count as ceilings
    for (x, k), hits in sz['cols'].items():
        above = None
        for (hy, hn, hf, hl) in hits:                 # top to bottom
            ok = (hf & 1) and hl not in (8,) and hl not in IGN and (above is None or above - hy >= 1.8)
            if hl not in IGN: above = hy
            if not ok: continue
            j = int(math.ceil((hy - lo[1]) / cell - 0.05))
            if 0 <= j < ny and (np.isnan(fy[x, j, k]) or hy > fy[x, j, k]):
                grid[x, j, k] = 3; fy[x, j, k] = hy
    # doors, as on a fresh save
    door = np.full((nx, ny, nz), -1, np.int16); dlist = []
    for dr in DOORS:
        M = np.array(dr['M']); Mi = np.linalg.inv(M); hs = np.array(dr['size']) / 2 + np.array([0.4, 0.0, 0.6]); cc = np.array(dr['c'])
        corners = np.array([[sx, sy, sz_] for sx in (-1, 1) for sy in (-1, 1) for sz_ in (-1, 1)]) * hs + cc
        W_ = (M[:3, :3] @ corners.T).T + M[:3, 3]
        i0 = np.clip(np.floor((W_.min(0) - lo) / cell).astype(int) - 1, 0, dims - 1); i1 = np.clip(np.floor((W_.max(0) - lo) / cell).astype(int) + 2, 0, dims)
        if np.any(i1 <= i0): continue
        gx, gy, gz = np.meshgrid(*[np.arange(i0[a2], i1[a2]) for a2 in range(3)], indexing='ij')
        ctr = lo + (np.stack([gx, gy, gz], -1) + 0.5) * cell
        loc = (Mi[:3, :3] @ ctr.reshape(-1, 3).T).T + Mi[:3, 3] - cc
        inside = (np.all(np.abs(loc) <= hs, 1) & (loc[:, 1] > -hs[1] + 0.3 / max(1e-6, np.linalg.norm(M[:3, 1])))).reshape(gx.shape)
        if not inside.any(): continue
        di = len(dlist); t = door_type(dr['name']); fwd = M[:3, 2].copy(); fwd[1] = 0; fwd /= (np.linalg.norm(fwd) + 1e-9)
        dlist.append((t, float(fwd[0]), float(fwd[2])))
        sub = grid[i0[0]:i1[0], i0[1]:i1[1], i0[2]:i1[2]]; dsub = door[i0[0]:i1[0], i0[1]:i1[1], i0[2]:i1[2]]
        sub[inside & (sub == 1)] = 2                       # the door leaf itself: handled by its rule, not as wall
        dsub[inside] = di
        print('   door', dr['name'], ['open', 'one-way', 'locked'][t], int(inside.sum()), 'cells', flush=True)
    # route points -> standing spots
    _lab, _n = _label(grid == 3, structure=np.ones((3, 3, 3)))
    _sizes = np.bincount(_lab.ravel()); _sizes[0] = 0
    big = _sizes >= 600.0 / (cell * cell)
    soffs = sorted(((dx, dy, dz) for dx in range(-8, 9) for dy in range(-3, 7) for dz in range(-8, 9)), key=lambda o: o[0]**2 + (o[1] * 1.5)**2 + o[2]**2)
    cells = []
    for nid, pp in zn_nodes:
        c0 = np.floor((np.array(pp) - lo) / cell).astype(int); pick = None
        if nid.startswith('wb:') or nid in ('start', 'back'):
            x0, y0, z0 = [int(v) for v in np.clip(c0, 0, dims - 1)]
            for y in range(y0, -1, -1):
                for dx, dz in ((0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)):
                    if 0 <= x0 + dx < nx and 0 <= z0 + dz < nz and grid[x0 + dx, y, z0 + dz] == 3: pick = (x0 + dx, y, z0 + dz); break
                if pick or (y < y0 - 1 and grid[x0, y, z0] == 1): break
        if pick is None:
            best_any = best_big = None
            for o in soffs:
                q = c0 + o
                if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3:
                    if best_any is None: best_any = q
                    if big[_lab[q[0], q[1], q[2]]]: best_big = q; break
            pick = best_big if best_big is not None and (best_any is None or not big[_lab[tuple(best_any)]]) else best_any
        if pick is None and nid.startswith('t:'):          # tooth floating over a pit: from the floor below
            for dy in range(1, int(30 / cell)):
                for dx, dz in sorted(((a, b) for a in range(-3, 4) for b in range(-3, 4)), key=lambda o: o[0]**2 + o[1]**2):
                    q = c0 + np.array([dx, -dy, dz])
                    if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3: pick = q; REACH_UP[nid] = round(dy * cell, 1); break
                if pick is not None: break
        if pick is None: pick = np.clip(c0, 0, dims - 1); print('   !! no standing spot near', nid, flush=True)
        cells.append(int((pick[0] * ny + pick[1]) * nz + pick[2]))
    pads = []; pad_vy = {}
    for bp in DATA.get('bouncers', []):
        if zone(bp['a']) != zn: continue
        c0 = np.floor((np.array(bp['a']) - lo) / cell).astype(int)
        for o in sorted(((dx, dy, dz) for dx in range(-2, 3) for dy in range(0, 6) for dz in range(-2, 3)), key=lambda o: o[0]**2 + o[1]**2 * 0.5 + o[2]**2):
            q = c0 + o
            if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3:
                ci = int((q[0] * ny + q[1]) * nz + q[2]); vy = math.sqrt(40.0 * bp['h']); pads.append((ci, vy)); pad_vy[ci] = vy; break
    # moving platforms you can ride: a standing spot at each stop (made if the scan caught the platform elsewhere)
    rides = []
    for pl in PLATFORMS:
        ends = []
        for tp in pl['targets']:
            if zone(tp) != zn: break
            c0 = np.floor((np.array(tp) - lo) / cell).astype(int); best = None
            for o in sorted(((dx, dy, dz) for dx in range(-2, 3) for dy in range(-2, 4) for dz in range(-2, 3)), key=lambda o: o[0]**2 + o[1]**2 + o[2]**2):
                q = c0 + o
                if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3: best = q; break
            if best is None:
                q = np.clip(c0 + [0, 1, 0], 0, dims - 1); grid[q[0], q[1], q[2]] = 3; fy[q[0], q[1], q[2]] = tp[1] + 0.5; best = q
            ends.append(int((best[0] * ny + best[1]) * nz + best[2]))
        if len(ends) == 2:
            secs = pl['dur'] * 1.5        # half a cycle waiting on average + the ride
            rides.append((ends[0], ends[1], secs * 15.0 / cell)); RIDE_SECS[(ends[0], ends[1])] = RIDE_SECS[(ends[1], ends[0])] = secs
            print('   platform', pl['name'], 'ride', round(secs, 1), 's', flush=True)
    print(zn, 'standing cells', int((grid == 3).sum()), 'pads', len(pads), f'prep {time.time() - t0:.0f}s', flush=True)
    head = struct.pack('<iiiffff f', nx, ny, nz, cell, float(FLAME), float(GRAPPLE), VMAXS, STEP_UP) if False else struct.pack('<iiifffff', nx, ny, nz, cell, float(FLAME), float(GRAPPLE), VMAXS, STEP_UP)
    head += grid.tobytes() + np.nan_to_num(fy, nan=-1e9).astype(np.float32).tobytes() + door.astype(np.int16).tobytes()
    head += struct.pack('<i', len(dlist)) + b''.join(struct.pack('<iff', t, a, b_) for t, a, b_ in dlist)
    head += struct.pack('<i', len(pads)) + b''.join(struct.pack('<if', c, v) for c, v in pads)
    head += struct.pack('<i', len(rides)) + b''.join(struct.pack('<iif', a, b_, c_) for a, b_, c_ in rides)
    tg = struct.pack('<i', len(cells)) + np.array(cells, np.int32).tobytes()
    halves = [list(range(0, len(cells), 2)), list(range(1, len(cells), 2))]
    outs = [None, None]
    def run(k):
        pr = subprocess.Popen(['/home/claude/tools/vpath9'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        o_, e_ = pr.communicate(head + struct.pack('<i', len(halves[k])) + np.array([cells[i] for i in halves[k]], np.int32).tobytes() + tg)
        outs[k] = o_.decode()
        if k == 0: print('   ', e_.decode().strip(), flush=True)
    t0 = time.time(); th = [threading.Thread(target=run, args=(k,)) for k in range(2)]; [t.start() for t in th]; [t.join() for t in th]
    print('   search', f'{time.time() - t0:.0f}s', flush=True)
    flat = grid.reshape(-1); fyf = fy.reshape(-1)
    def cpos(c): return np.array([c // (ny * nz), (c // nz) % ny, c % nz])
    def wpos(c):
        p = lo + (cpos(c) + 0.5) * cell
        if flat[c] == 3: p[1] = fyf[c] + 1.0
        return p
    def on_floor(p):
        q = np.floor((p - lo) / cell).astype(int)
        for dy in (0, -1, 1):
            r = q + [0, dy, 0]
            if np.all(r >= 0) and np.all(r < dims) and grid[r[0], r[1], r[2]] == 3: return fy[r[0], r[1], r[2]]
        return None
    def los_walk(a, b):
        d = np.linalg.norm((b - a)[[0, 2]]); n = max(2, int(d / (cell * 0.4)))
        prev = None
        for f in np.linspace(0, 1, n + 1):
            p = a + (b - a) * f; h = on_floor(p)
            if h is None: return False
            if prev is not None and h - prev > STEP_UP: return False
            q = np.floor((np.array([p[0], h + 1.0, p[2]]) - lo) / cell).astype(int)
            if np.any(q < 0) or np.any(q >= dims) or door[q[0], q[1], q[2]] >= 0: return False
            prev = h
        return True
    kUp = int(math.ceil(STEP_UP / cell)) + 1
    unreached = 0
    for k in range(2):
        for line in outs[k].splitlines():
            q = line.split()
            if q[0] == 'N': unreached += 1; continue
            s = halves[k][int(q[1])]; t = int(q[2]); n = int(q[3]); cs = [int(x) for x in q[4:4 + n]]
            pts = [wpos(c) for c in cs]
            simp = [pts[0]]; i = 0; vreq = 0.0; nr = 0; ngp = 0; jumps = 0; seg0 = 0; nride = 0.0; wclimb = 0.0
            def pull(i0, i1):
                i = i0
                while i < i1:
                    j = i1
                    while j > i + 1 and not (flat[cs[i]] == 3 and flat[cs[j]] == 3 and all(flat[cs[m]] == 3 for m in range(i, j + 1)) and los_walk(pts[i], pts[j])): j -= 1
                    simp.append(pts[j]); i = j
            for k2 in range(len(cs) - 1):
                a, b_ = cpos(cs[k2]), cpos(cs[k2 + 1]); d = b_ - a
                walk_ok = abs(d[0]) <= 1 and abs(d[2]) <= 1 and -2 <= d[1] <= kUp
                if (cs[k2], cs[k2 + 1]) in RIDE_SECS: pull(seg0, k2); simp.append(pts[k2 + 1]); nride += RIDE_SECS[(cs[k2], cs[k2 + 1])]; seg0 = k2 + 1; continue
                if walk_ok:
                    if d[0] == 0 and d[2] == 0 and d[1] == 1 and flat[cs[k2 + 1]] != 3 or (flat[cs[k2]] == 2 and d[1] == 1): wclimb += cell
                    continue
                pull(seg0, k2)
                A, B = pts[k2], pts[k2 + 1]; dh = B[1] - A[1]; hd = math.hypot(*(B - A)[[0, 2]]); jumps += 1
                if cs[k2] in pad_vy: vy0 = pad_vy[cs[k2]]; kind = 'pad'
                elif dh > STEP_UP + 0.3 and GRAPPLE and (not FLAME or dh > 10.5) and math.dist(A, B) <= 20.5: vy0 = None; kind = 'grapple'
                elif dh > STEP_UP + 0.3 and FLAME: vy0 = 21.0; kind = 'rocket'
                else: vy0 = 8.0; kind = 'jump'
                if kind == 'grapple':
                    ngp += 1; simp.append(B)
                else:
                    Tf = (vy0 + math.sqrt(max(0.0, vy0 * vy0 - 40 * dh))) / 20 + (0.25 if kind == 'jump' else 0.0)
                    v = hd / max(Tf, 1e-3)
                    if kind == 'jump': vreq = max(vreq, v)
                    if kind == 'rocket': nr += 1
                    for f in (0.15, 0.3, 0.45, 0.6, 0.75, 0.9):
                        tau = Tf * f; P_ = A + (B - A) * f; P_ = P_.copy(); P_[1] = A[1] + vy0 * tau - 10 * tau * tau; simp.append(P_)
                    simp.append(B)
                seg0 = k2 + 1
            pull(seg0, len(pts) - 1)
            h = up = dn = 0.0
            for a, b_ in zip(simp, simp[1:]):
                h += math.hypot(b_[0] - a[0], b_[2] - a[2]); dy = b_[1] - a[1]
                if dy > 0: up += dy
                else: dn -= dy
            out['pairs'][f'{zn_nodes[s][0]}|{zn_nodes[t][0]}'] = [round(h, 1), round(up, 1), round(dn, 1), [[round(float(v), 1) for v in p] for p in simp], round(vreq, 1), nr, ngp, round(wclimb, 1), round(nride, 1)]
    print('   pairs', sum(1 for kk in out['pairs'] if kk.split('|')[0] in dict(zn_nodes)), 'unreachable', unreached, flush=True)
out['reach_up'] = REACH_UP
json.dump(out, open(f'{MAP}/{OUT}', 'w'), separators=(',', ':'))
import os; print('wrote', OUT, os.path.getsize(f'{MAP}/{OUT}') // 1024, 'KB')
