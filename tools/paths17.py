"""Voxelize the level per zone and precompute real paths between every pair of route nodes in the same zone.
Writes paths.json: {"pairs": {"idA|idB": [h, up, dn, [[x,y,z],...]]}, "cells": {...}}"""
import json, re, struct, subprocess, sys, math, time
import numpy as np

MAP = '/home/claude/map'
DOORS = json.load(open('/home/claude/map/doors.json'))
def load_scan(fn):
    import os
    if not os.path.exists(fn): return None
    b = open(fn, 'rb').read(); assert b[:8] == b'SMSCAN2\0'; o = 8
    capR, capH, mask, nzones = struct.unpack_from('<ffii', b, o); o += 16
    out = {}
    for _ in range(nzones):
        L = b[o]; o += 1; name = b[o:o + L].decode(); o += L
        cell, lx, ly, lz, nx_, ny_, nz_ = struct.unpack_from('<ffffiii', b, o); o += 28
        cols = {}
        for x in range(nx_):
            for k in range(nz_):
                n = b[o]; o += 1
                if n:
                    hs = []
                    for i in range(n):
                        hy, hn, hf, hl = struct.unpack_from('<fbBB', b, o); o += 7; hs.append((hy, hn / 127.0, hf, hl))
                    cols[(x, k)] = hs
        nb = (nx_ * ny_ * nz_ + 7) // 8
        bits = np.unpackbits(np.frombuffer(b, np.uint8, nb, o), bitorder='little')[:nx_ * ny_ * nz_].astype(bool); o += nb
        out[name] = {'cell': cell, 'lo': [lx, ly, lz], 'dims': [nx_, ny_, nz_], 'cols': cols, 'occ': bits.reshape(nx_, ny_, nz_)}
        print('scan zone', name, 'columns with surfaces', len(cols), flush=True)
    print('player capsule r=%.2f h=%.2f' % (capR, capH))
    return out
REACH_UP = {}
DROP = {}
SCAN = load_scan('/home/claude/scan/level_scan.bin')
V0, VMAX = 12.0, 38.0   # standing-jump speed and pre-speeded bhop/blast speed (u/s)
OUT = sys.argv[1] if len(sys.argv) > 1 else 'paths.json'
html = open(f'{MAP}/pub/index.html').read()
DATA = json.loads(re.search(r'const DATA = (\{.*?\});\n', html).group(1))

def zone(p):
    x, y, z = p
    if y > 39000: return 'sky'
    if y < -1000: return 'bognus'
    if 0 <= x <= 90 and -560 <= y <= -440 and -260 <= z <= -140: return 'moldisland'
    if 100 <= x <= 170 and -500 <= y <= -400 and -330 <= z <= -240: return 'mushroom'
    if 300 <= x <= 600 and -760 <= y <= -560 and -460 <= z <= -100: return 'depths'
    if -260 <= x <= -120 and -720 <= y <= -640 and -560 <= z <= -300: return 'membrane'
    return 'moldwood' if y >= -560 else None

# ---- route nodes (ids must match the page) ----
nodes = [('start', DATA['start'])]
nodes += [('t:' + t['key'], t['p']) for t in DATA['teeth']]
nodes += [('g', DATA['toad'])]
nodes += [('u:' + u['key'], u['p']) for u in DATA['unlocks']]
for i, w in enumerate(DATA['warps']):
    if not w['active'] and w['name'] != 'PurifyingWellPortal': continue
    nodes += [(f'wa:{i}', w['a']), (f'wb:{i}', w['b'])]
nodes += [('back', [24.1, -34.0, -267.0])]

# ---- triangles ----
b = open(f'{MAP}/level.bin', 'rb').read(); off = 0; tris = []; cats = []
for cat in range(5):
    nv, nt = struct.unpack_from('<II', b, off); off += 8
    V = np.frombuffer(b, np.float32, nv * 3, off).reshape(-1, 3); off += nv * 12
    F = np.frombuffer(b, np.uint32, nt * 3, off).reshape(-1, 3); off += nt * 12
    if nt and cat != 4: tris.append(V[F].astype(np.float64)); cats.append(np.full(nt, cat))   # decor has no collision
T = np.concatenate(tris); TC = np.concatenate(cats)
TZ = np.array([zone(c) for c in T.mean(1)])

out = {'pairs': {}, 'cells': {}}
for zn, cell in [('moldwood', 2.0), ('bognus', 2.0), ('depths', 1.0), ('membrane', 1.0), ('moldisland', 1.0), ('mushroom', 1.0), ('sky', 1.5)]:
    zn_nodes = [(i, p) for i, p in nodes if zone(p) == zn]
    if len(zn_nodes) < 2: continue
    Tz = T[TZ == zn]; TCz = TC[TZ == zn]
    P = Tz.reshape(-1, 3)
    lo = np.percentile(P, 0.3, 0); hi = np.percentile(P, 99.7, 0)
    NP = np.array([p for _, p in zn_nodes])
    lo = np.minimum(lo, NP.min(0)) - [12, 6, 12]; hi = np.maximum(hi, NP.max(0)) + [12, 25, 12]
    dims = np.ceil((hi - lo) / cell).astype(int) + 1
    nx, ny, nz = map(int, dims)
    grid = np.zeros((nx, ny, nz), np.uint8)
    t0 = time.time()
    # rasterize triangles by barycentric sampling
    for tri, tc in zip(Tz, TCz):
        a, bb, c = tri
        L = max(np.linalg.norm(bb - a), np.linalg.norm(c - a), np.linalg.norm(c - bb))
        n = max(1, int(math.ceil(L / (cell * 0.45))))
        if n > 1500: n = 1500
        i, j = np.mgrid[0:n + 1, 0:n + 1]; m = (i + j) <= n
        u = (i[m] / n)[:, None]; v = (j[m] / n)[:, None]
        pts = a + u * (bb - a) + v * (c - a)
        idx = np.floor((pts - lo) / cell).astype(int)
        ok = np.all((idx >= 0) & (idx < dims), 1); idx = idx[ok]
        nrm = np.cross(bb - a, c - a); nl = np.linalg.norm(nrm)
        walk = 16 if (nl > 1e-9 and abs(nrm[1]) / nl >= 0.64 and int(tc) != 3) else 0   # floor-like (<= ~50 deg): you can stand on it
        grid[idx[:, 0], idx[:, 1], idx[:, 2]] |= {0: 1, 1: 1, 2: 4, 3: 8}[int(tc)] | walk
    # snap nodes to nearest free cell, preferring above
    offs = sorted(((dx, dy, dz) for dx in range(-4, 5) for dy in range(-2, 6) for dz in range(-4, 5)), key=lambda o: o[0]**2 + (o[1] * 0.8)**2 + o[2]**2)
    cells = []
    for nid, p in zn_nodes:
        c0 = np.floor((np.array(p) - lo) / cell).astype(int)
        best = None
        for o in offs:
            q = c0 + o
            if np.all(q >= 0) and np.all(q < dims) and not grid[q[0], q[1], q[2]]: best = q; break
        if best is None: best = np.clip(c0, 0, dims - 1); grid[best[0], best[1], best[2]] = 0
        cells.append(int((best[0] * ny + best[1]) * nz + best[2]))
    # free cells within ~3.5 u above a solid cell are 'grounded' (walk/jump); the rest is air (fall freely, climb only with blast/grapple)
    k = max(1, int(round(3.5 / cell)))
    # doors that open (one-sided doors, switch gates) are passable; Spectral Flame / canal doors stay shut
    for dr in DOORS:
        if not (dr['name'].startswith('OnesidedDoor') or dr['name'].startswith('SwitchGate')): continue
        M = np.array(dr['M']); Mi = np.linalg.inv(M); hs = np.array(dr['size']) / 2 + 0.6; cc = np.array(dr['c'])
        corners = np.array([[sx, sy, sz] for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]) * hs + cc
        W_ = (M[:3, :3] @ corners.T).T + M[:3, 3]
        i0 = np.floor((W_.min(0) - lo) / cell).astype(int) - 1; i1 = np.floor((W_.max(0) - lo) / cell).astype(int) + 2
        i0 = np.clip(i0, 0, dims - 1); i1 = np.clip(i1, 0, dims)
        if np.any(i1 <= i0): continue
        gx, gy, gz = np.meshgrid(*[np.arange(i0[a2], i1[a2]) for a2 in range(3)], indexing='ij')
        ctr = lo + (np.stack([gx, gy, gz], -1) + 0.5) * cell
        loc = (Mi[:3, :3] @ ctr.reshape(-1, 3).T).T + Mi[:3, 3] - cc
        inside = np.all(np.abs(loc) <= hs, 1).reshape(gx.shape)
        sub = grid[i0[0]:i1[0], i0[1]:i1[1], i0[2]:i1[2]]
        clr = inside & ((sub & 16) == 0)
        sub[clr] = sub[clr] & ~np.uint8(1)
        print('   opened door', dr['name'], int(clr.sum()), 'cells', flush=True)
    real = (grid & 1) > 0; mold = (grid & 4) > 0; kill = (grid & 8) > 0
    solidall = ((grid & 1) | (grid & 4)) > 0
    top = solidall.copy(); top[:, :-1, :] &= ~solidall[:, 1:, :]          # surface voxels with open space above
    def nb(dx, dz):
        # neighbour column has a surface within one step up or down
        r = np.zeros_like(top)
        for dy in (-1, 0, 1):
            sh = np.roll(np.roll(np.roll(top, -dx, 0), -dz, 2), -dy, 1); r |= sh
        return r
    gentle = (nb(1, 0).astype(np.uint8) + nb(-1, 0) + nb(0, 1) + nb(0, -1)) >= 3
    support = ((grid & 16) > 0) | (top & gentle)   # floor-like triangles, or a surface that is gentle overall (bumpy organic floors)
    solid = real | kill                         # walls block; kill zones are never walked through
    grid[:] = solid.astype(np.uint8)
    near = np.zeros_like(solid)
    for d in range(1, k + 1): near[:, d:, :] |= support[:, :-d, :]
    stand = (~solid) & near
    grid[(~solid) & (~stand)] = 2      # gaps are crossed only by simulated jump arcs (in the search program)
    feet = np.zeros_like(solid); feet[:, 1:, :] = support[:, :-1, :]
    grid[feet & stand] = 3              # feet directly on a surface: the only cells jumps take off from and land on
    # ---- ground truth from the in-game scan (replaces everything guessed from extracted files) ----
    if SCAN is not None and zn in SCAN:
        sz = SCAN[zn]
        assert sz['dims'] == [nx, ny, nz] and abs(sz['cell'] - cell) < 1e-6, 'scan grid mismatch'
        solid = sz['occ'].copy()
        g2 = np.where(solid, 1, 2).astype(np.uint8)
        band = max(1, int(round(3.5 / cell)))
        for (x, k), hits in sz['cols'].items():
            for (hy, hn, hf, hl) in hits:
                if (hf & 3) != 3 or hl == 8: continue          # floor-like, player fits, not a reset collider
                j = int(math.ceil((hy - lo[1]) / cell - 0.05))
                if j < 0 or j >= ny: continue
                g2[x, j, k] = 3; solid[x, j, k] = False
                for d in range(1, band + 1):
                    if j + d >= ny or solid[x, j + d, k]: break
                    if g2[x, j + d, k] == 2: g2[x, j + d, k] = 0
        grid[:] = g2
        print('   using in-game scan:', int((g2 == 3).sum()), 'standing cells', flush=True)
    # re-snap every route point to the nearest cell where you can stand (door triggers sit inside frames/walls)
    soffs = sorted(((dx, dy, dz) for dx in range(-8, 9) for dy in range(-3, 7) for dz in range(-8, 9)), key=lambda o: o[0]**2 + (o[1] * 1.5)**2 + o[2]**2)
    from scipy.ndimage import label as _label
    _lab, _n = _label((grid == 0) | (grid == 3), structure=np.ones((3, 3, 3)))
    _sizes = np.bincount(_lab.ravel()); _sizes[0] = 0
    big = _sizes >= 1500.0 / (cell * cell)                 # areas of floor of at least ~1500 u^2 (not little pockets)
    for ii, (nid, pp) in enumerate(zn_nodes):
        c0 = np.floor((np.array(pp) - lo) / cell).astype(int)
        found = False
        if nid.startswith('wb:') or nid in ('start', 'back'):
            # you are placed here and fall: drop straight down to the first surface below
            x0, y0, z0 = [int(v) for v in np.clip(c0, 0, dims - 1)]
            for y in range(y0, -1, -1):
                hitc = None
                for dx, dz in ((0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)):
                    if 0 <= x0 + dx < nx and 0 <= z0 + dz < nz and grid[x0 + dx, y, z0 + dz] == 3: hitc = (x0 + dx, y, z0 + dz); break
                if hitc: cells[ii] = int((hitc[0] * ny + hitc[1]) * nz + hitc[2]); found = True; break
                if y < y0 - 1 and grid[x0, y, z0] == 1: break            # landed on something that isn't standable
            DROP[nid] = round(float(pp[1] - (lo[1] + (cells[ii] // nz % ny + 0.5) * cell)), 1) if found else None
            print('   exit', nid, 'drops', DROP[nid], 'u', flush=True)
            if found: continue
        # ordinary points: nearest standing spot; teeth prefer a spot on a sizeable floor if theirs is a tiny pocket
        best_any = best_big = None
        for o in soffs:
            q = c0 + o
            if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3:
                if best_any is None: best_any = q
                if big[_lab[q[0], q[1], q[2]]]: best_big = q; break
        pick = best_any
        if best_any is not None and nid.startswith('t:') and not big[_lab[best_any[0], best_any[1], best_any[2]]] and best_big is not None: pick = best_big
        if pick is not None:
            cells[ii] = int((pick[0] * ny + pick[1]) * nz + pick[2]); found = True; continue
        for o in soffs:
            q = c0 + o
            if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3:
                cells[ii] = int((q[0] * ny + q[1]) * nz + q[2]); found = True; break
        if not found:
            for o in soffs:
                q = c0 + o
                if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3:
                    cells[ii] = int((q[0] * ny + q[1]) * nz + q[2]); found = True; break
        if not found and nid.startswith('t:'):
            # a tooth floating over a pit: stand on the floor below it and jump/blast up for it
            for dy in range(1, int(30 / cell)):
                for o in sorted(((dx, dz) for dx in range(-3, 4) for dz in range(-3, 4)), key=lambda o: o[0]**2 + o[1]**2):
                    q = c0 + np.array([o[0], -dy, o[1]])
                    if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3 and big[_lab[q[0], q[1], q[2]]]:
                        cells[ii] = int((q[0] * ny + q[1]) * nz + q[2]); found = True; REACH_UP[nid] = round(dy * cell, 1); break
                if found: break
            if found: print('   tooth', nid, 'reached from the floor', REACH_UP.get(nid), 'u below', flush=True)
    for c in cells:
        if grid.reshape(-1)[c] == 1 or grid.reshape(-1)[c] == 2: grid.reshape(-1)[c] = 0
    print(zn, 'grid', dims.tolist(), f'{(grid==1).mean() * 100:.1f}% solid', 'nodes', len(zn_nodes), f'voxelized {time.time() - t0:.0f}s', flush=True)
    t0 = time.time()
    # bounce pads in this zone -> nearest cell you'd stand on over the pad
    bpads = []; bvy_by_cell = {}
    for bp in DATA.get('bouncers', []):
        if zone(bp['a']) != zn: continue
        c0 = np.floor((np.array(bp['a']) - lo) / cell).astype(int)
        for o in sorted(((dx, dy, dz) for dx in range(-2, 3) for dy in range(0, 6) for dz in range(-2, 3)), key=lambda o: o[0]**2 + o[1]**2 * 0.5 + o[2]**2):
            q = c0 + o
            if np.all(q >= 0) and np.all(q < dims) and grid[q[0], q[1], q[2]] == 3:
                ci = int((q[0] * ny + q[1]) * nz + q[2]); vy = math.sqrt(40.0 * bp['h']); bpads.append((ci, vy)); bvy_by_cell[ci] = vy; break
    print('   bounce pads', len(bpads), flush=True)
    head = struct.pack('<iiiffffff', nx, ny, nz, cell, 2.0, 0.9, 12.0, V0, VMAX) + grid.tobytes() + struct.pack('<i', len(bpads)) + b''.join(struct.pack('<if', c, v) for c, v in bpads)
    tg = struct.pack('<i', len(cells)) + np.array(cells, np.int32).tobytes()
    halves = [list(range(0, len(cells), 2)), list(range(1, len(cells), 2))]
    procs = []
    for hv in halves:
        pr = subprocess.Popen(['/home/claude/tools/vpath8'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        procs.append(pr)
    import threading
    outs = [None, None]
    def run(k):
        hv = halves[k]
        outs[k] = procs[k].communicate(head + struct.pack('<i', len(hv)) + np.array([cells[i] for i in hv], np.int32).tobytes() + tg)[0].decode()
    th = [threading.Thread(target=run, args=(k,)) for k in range(2)]
    [t.start() for t in th]; [t.join() for t in th]
    lines = []
    for k in range(2):
        for ln in outs[k].splitlines():
            q = ln.split(); q[1] = str(halves[k][int(q[1])]); lines.append(' '.join(q))
    class R: pass
    res = R(); res.stdout = '\n'.join(lines).encode()
    print('   search', f'{time.time() - t0:.0f}s', flush=True)
    flat = grid.reshape(-1)
    def center(c):
        x = c // (ny * nz); y = (c // nz) % ny; z = c % nz
        return lo + (np.array([x, y, z]) + 0.5) * cell
    def los(a, b):
        d = np.linalg.norm(b - a); n = max(2, int(d / (cell * 0.35)))
        pts = a + (b - a) * (np.arange(n + 1)[:, None] / n)
        idx = np.floor((pts - lo) / cell).astype(int)
        if np.any(idx < 0) or np.any(idx >= dims): return False
        v = grid[idx[:, 0], idx[:, 1], idx[:, 2]]
        if (v == 1).any(): return False
        v = np.where(v == 3, 0, v)
        # don't shortcut upward through open air (keeps the path on the ground the way you'd walk it)
        air = v == 2
        if not air.any(): return True
        if b[1] > a[1] - 0.01: return False                  # never rise or stay level through open air
        hair = math.hypot(b[0] - a[0], b[2] - a[2]) * air.mean()
        return (a[1] - b[1]) >= 10.0 * (hair / V0) ** 2 + 0.5   # must drop at least a real fall
    unreached = 0
    for line in res.stdout.decode().splitlines():
        parts = line.split()
        if parts[0] == 'N': unreached += 1; continue
        s, t, n = int(parts[1]), int(parts[2]), int(parts[3])
        cs = [int(x) for x in parts[4:4 + n]]
        pts = [center(c) for c in cs]
        pts[0] = np.array(zn_nodes[s][1], float); pts[-1] = np.array(zn_nodes[t][1], float)
        # split at jump edges (non-adjacent cells), string-pull only the walking pieces, draw jumps as arcs
        cpos = [np.array([c // (ny * nz), (c // nz) % ny, c % nz]) for c in cs]
        simp = [pts[0]]; i = 0; nspeed = 0; jumps = 0
        def pull(i0, i1):
            i = i0
            while i < i1:
                j = i1
                while j > i + 1 and not los(pts[i], pts[j]): j -= 1
                simp.append(pts[j]); i = j
        seg0 = 0
        for k2 in range(len(cs) - 1):
            if np.abs(cpos[k2 + 1] - cpos[k2]).max() > 1:
                pull(seg0, k2)
                a, bb = pts[k2], pts[k2 + 1]; d = math.hypot(bb[0] - a[0], bb[2] - a[2]); dh = bb[1] - a[1]
                vy0 = bvy_by_cell.get(cs[k2], 8.0)
                Tf = (vy0 + math.sqrt(max(0.0, vy0 * vy0 - 40 * dh))) / 20; v = d / max(Tf, 1e-3); jumps += 1
                if v > V0 * 1.05 and vy0 <= 8.5: nspeed += 1
                for f in ((0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9) if vy0 > 8.5 else (0.2, 0.4, 0.6, 0.8)):
                    tau = Tf * f; q = a + (bb - a) * f; q = q.copy(); q[1] = a[1] + vy0 * tau - 10 * tau * tau; simp.append(q)
                simp.append(bb); seg0 = k2 + 1
        pull(seg0, len(pts) - 1)
        h = up = dn = 0.0
        for a, bb in zip(simp, simp[1:]):
            h += math.hypot(bb[0] - a[0], bb[2] - a[2]); dy = bb[1] - a[1]
            if dy > 0: up += dy
            else: dn -= dy
        # longest straight-up climb through open air (needs Gore Blast / grapple)
        aclimb = 0.0; run = 0.0; flatg = grid.reshape(-1)
        for k2 in range(len(cs) - 1):
            d = cpos[k2 + 1] - cpos[k2]
            if d[0] == 0 and d[2] == 0 and d[1] == 1 and flatg[cs[k2 + 1]] == 2: run += cell; aclimb = max(aclimb, run)
            else: run = 0.0
        up = max(0.0, up - 1.6 * jumps); dn = max(0.0, dn - 1.6 * jumps)   # the jump arc itself is free height
        out['pairs'][f'{zn_nodes[s][0]}|{zn_nodes[t][0]}'] = [round(h, 1), round(up, 1), round(dn, 1), [[round(float(v), 1) for v in q] for q in simp], nspeed, round(aclimb, 1)]
    print('   pairs', sum(1 for k in out['pairs'] if any(k.startswith(n + '|') for n, _ in zn_nodes)), 'unreachable', unreached, flush=True)
out['reach_up'] = REACH_UP
json.dump(out, open(f'{MAP}/{OUT}', 'w'), separators=(',', ':'))
import os; print('paths.json KB', os.path.getsize(f'{MAP}/{OUT}') // 1024)
