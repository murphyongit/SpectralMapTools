"""Voxelize the level per zone and precompute real paths between every pair of route nodes in the same zone.
Writes paths.json: {"pairs": {"idA|idB": [h, up, dn, [[x,y,z],...]]}, "cells": {...}}"""
import json, re, struct, subprocess, sys, math, time
import numpy as np

MAP = '/home/claude/map'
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
        grid[idx[:, 0], idx[:, 1], idx[:, 2]] |= {0: 1, 1: 1, 2: 4, 3: 8}[int(tc)]   # bit1 real collision, bit4 mold stand-in, bit8 kill zone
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
    real = (grid & 1) > 0; mold = (grid & 4) > 0; kill = (grid & 8) > 0
    support = real | mold                       # you can stand on real floors and on the mold stand-ins
    solid = real | kill                         # walls block; kill zones are never walked through
    grid[:] = solid.astype(np.uint8)
    near = np.zeros_like(solid)
    for d in range(1, k + 1): near[:, d:, :] |= support[:, :-d, :]
    # jumps: open cells within bhop reach (8 u to each side) of standable ground at the same height also count as ground
    from scipy.ndimage import binary_dilation
    r = max(1, int(round(10.0 / cell)))
    stand = (~solid) & near
    def side(axis, sign):
        # is there standable ground within r cells in this direction (same height)?
        s = stand.astype(np.int32); cs = np.cumsum(s, axis=axis)
        pad = [(0, 0)] * 3; pad[axis] = (r + 1, r + 1)
        c = np.pad(cs, pad, mode='edge'); n = s.shape[axis]
        sl = lambda a0: tuple(slice(a0, a0 + n) if k == axis else slice(None) for k in range(3))
        if sign > 0: return (c[sl(r + 1 + r)] - c[sl(r + 1)]) > 0
        return (c[sl(r)] - c[sl(0)]) > 0
    # a gap cell is jumpable only if ground lies on BOTH sides of it (you jump across, you don't hover alongside a ledge)
    bridge = (side(0, 1) & side(0, -1)) | (side(2, 1) & side(2, -1))
    reach = stand | (bridge & ~solid)
    grid[(~solid) & (~reach)] = 2
    for c in cells: grid.reshape(-1)[c] = 0
    print(zn, 'grid', dims.tolist(), f'{(grid==1).mean() * 100:.1f}% solid', 'nodes', len(zn_nodes), f'voxelized {time.time() - t0:.0f}s', flush=True)
    inp = struct.pack('<iiiffff', nx, ny, nz, 2.0, 0.9, 1.4, 6.0) + grid.tobytes() + struct.pack('<i', len(cells)) + np.array(cells, np.int32).tobytes() + struct.pack('<i', len(cells)) + np.array(cells, np.int32).tobytes()
    t0 = time.time()
    head = struct.pack('<iiiffff', nx, ny, nz, 2.0, 0.9, 1.4, 6.0) + grid.tobytes()
    tg = struct.pack('<i', len(cells)) + np.array(cells, np.int32).tobytes()
    halves = [list(range(0, len(cells), 2)), list(range(1, len(cells), 2))]
    procs = []
    for hv in halves:
        pr = subprocess.Popen(['/home/claude/tools/vpath3'], stdin=subprocess.PIPE, stdout=subprocess.PIPE)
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
        # don't shortcut upward through open air (keeps the path on the ground the way you'd walk it)
        air = v == 2
        if not air.any(): return True
        if b[1] > a[1] - 0.01: return False                  # never rise or stay level through open air
        hair = math.hypot(b[0] - a[0], b[2] - a[2]) * air.mean()
        return (a[1] - b[1]) >= 10.0 * (hair / 22.0) ** 2 + 0.5   # must drop at least a real fall at bhop speed
    unreached = 0
    for line in res.stdout.decode().splitlines():
        parts = line.split()
        if parts[0] == 'N': unreached += 1; continue
        s, t, n = int(parts[1]), int(parts[2]), int(parts[3])
        cs = [int(x) for x in parts[4:4 + n]]
        pts = [center(c) for c in cs]
        pts[0] = np.array(zn_nodes[s][1], float); pts[-1] = np.array(zn_nodes[t][1], float)
        # string pulling
        simp = [pts[0]]; i = 0
        while i < len(pts) - 1:
            j = len(pts) - 1
            while j > i + 1 and not los(pts[i], pts[j]): j -= 1
            simp.append(pts[j]); i = j
        h = up = dn = 0.0
        for a, bb in zip(simp, simp[1:]):
            h += math.hypot(bb[0] - a[0], bb[2] - a[2]); dy = bb[1] - a[1]
            if dy > 0: up += dy
            else: dn -= dy
        out['pairs'][f'{zn_nodes[s][0]}|{zn_nodes[t][0]}'] = [round(h, 1), round(up, 1), round(dn, 1), [[round(float(v), 1) for v in q] for q in simp]]
    print('   pairs', sum(1 for k in out['pairs'] if any(k.startswith(n + '|') for n, _ in zn_nodes)), 'unreachable', unreached, flush=True)
json.dump(out, open(f'{MAP}/{OUT}', 'w'), separators=(',', ':'))
import os; print('paths.json KB', os.path.getsize(f'{MAP}/{OUT}') // 1024)
