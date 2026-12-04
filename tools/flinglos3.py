"""Prop-fling arcs (low or high ballistic arc at fling speed, gravity 20) between standing spots in the same zone.
An arc counts only if it misses every exact collision triangle AND every solid cell of the in-game physics scan
(the scan holds the big streamed meshes - temple roofs, mold - that the triangle export only has as boxes). Writes map/flingok.json."""
import json, struct, numpy as np, sys, math, ctypes, io, contextlib
SPEED = float(sys.argv[1]) if len(sys.argv) > 1 else 120.0
src = open('/home/claude/tools/paths17.py').read()
exec(src[src.index('def load_scan'):src.index('REACH_UP = {}')])
with contextlib.redirect_stdout(io.StringIO()): SCAN = load_scan('/home/claude/scan/level_scan.bin')
exec(src[src.index('def zone'):src.index('# ---- route nodes')])
D = json.load(open('/home/claude/map/data3d.json'))
nodes = [('start', D['start'])] + [('t:' + t['key'], t['p']) for t in D['teeth']] + [('g', D['toad'])] + [('u:' + u['key'], u['p']) for u in D['unlocks']]
for i, w in enumerate(D['warps']):
    if not w['active'] and w['name'] != 'PurifyingWellPortal': continue
    nodes += [(f'wa:{i}', w['a']), (f'wb:{i}', w['b'])]
nodes += [('back', [24.1, -34.0, -267.0])] + [('cp:%d' % i, c['a']) for i, c in enumerate(D['checkpoints'])]
nodes += [('i:' + it['key'], it['p']) for it in D.get('items', [])]
STAND = {}
for f in ('p20_110.json', 'p20_100.json', 'p20_000.json'):
    PJ = json.load(open('/home/claude/map/' + f))['pairs']
    for k, v in PJ.items():
        a_, b_ = k.split('|'); STAND.setdefault(a_, v[3][0]); STAND.setdefault(b_, v[3][-1])
b = open('/home/claude/map/level_col.bin', 'rb').read(); o = 0; T = []
for c in range(5):
    nv, nt = struct.unpack_from('<II', b, o); o += 8
    V = np.frombuffer(b, np.float32, nv * 3, o).reshape(-1, 3); o += nv * 12
    F = np.frombuffer(b, np.uint32, nt * 3, o).reshape(-1, 3).astype(np.int64); o += nt * 12
    if c in (0, 1): T.append(V[F])
T = np.concatenate(T).astype(np.float32); tmn = T.min(1); tmx = T.max(1)
L = ctypes.CDLL('/home/claude/tools/libseg.so'); L.seg_body.restype = ctypes.c_int; L.seg_body.argtypes = [ctypes.c_float] * 6
L.seg_init.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_int, ctypes.c_int, ctypes.c_int]
def arcs(a, b):
    d = b - a; X = math.hypot(d[0], d[2]); g = 20.0; v = SPEED
    disc = v ** 4 - g * (g * X * X + 2 * d[1] * v * v)
    if disc < 0 or X < 1e-3: return
    for sgn in (-1, 1):
        th = math.atan((v * v + sgn * math.sqrt(disc)) / (g * X))
        if sgn > 0 and th > 1.2: return
        vh = v * math.cos(th); vy = v * math.sin(th); Tt = X / vh; n = int(Tt / 0.02) + 2
        f = np.linspace(0, 1, n + 1); t = Tt * f
        yield np.stack([a[0] + d[0] * f, a[1] + vy * t - 10 * t * t, a[2] + d[2] * f], 1)
ok = []; why = {}
for zn in sorted(set(zone(p) for _, p in nodes if zone(p))):
    zn_nodes = [(i, np.array(STAND.get(i, np.array(p) + [0, 1, 0]), float)) for i, p in nodes if zone(p) == zn]
    P = np.array([p for _, p in zn_nodes]); lo = P.min(0) - 60; hi = P.max(0) + [60, 320, 60]
    zt = np.ascontiguousarray(T[np.all(tmx >= lo, 1) & np.all(tmn <= hi, 1)])
    ext = np.ceil(hi - lo).astype(int) + 1
    L.seg_init(zt.ctypes.data, len(zt), float(lo[0]), float(lo[1]), float(lo[2]), int(ext[0]), int(ext[1]), int(ext[2]))
    sz = SCAN.get(zn); good = 0
    for ia, pa in zn_nodes:
        for ib, pb in zn_nodes:
            if ia == ib or math.hypot(*(pb - pa)[[0, 2]]) < 10: continue
            clear = False
            for A in arcs(pa, pb):
                hd0 = np.hypot(A[:, 0] - pa[0], A[:, 2] - pa[2]); hd1 = np.hypot(A[:, 0] - pb[0], A[:, 2] - pb[2]); mid = (hd0 > 3) & (hd1 > 3)
                if sz is not None:
                    q = np.floor((A[mid] + [0, 0.5, 0] - np.array(sz['lo'])) / sz['cell']).astype(int); dims = np.array(sz['dims'])
                    inb = np.all((q >= 0) & (q < dims), 1); q = q[inb]
                    if len(q) and sz['occ'][q[:, 0], q[:, 1], q[:, 2]].any(): continue
                feet = A - [0, 1, 0]; m2 = (hd0 > 1.5) & (hd1 > 1.5); hit = False
                for k in range(len(A) - 1):
                    if m2[k] and m2[k + 1] and L.seg_body(*map(float, feet[k]), *map(float, feet[k + 1])): hit = True; break
                if not hit: clear = True; break
            if clear: ok.append(f'{ia}|{ib}'); good += 1
    print(zn, 'clear arcs', good, flush=True)
json.dump(ok, open('/home/claude/map/flingok.json', 'w'))
print('total', len(ok))
for k in ok:
    if k.startswith('t:Bluelight') or k.endswith('AdvancedShroomWall') or k.endswith('OnMyFace'): print('  ', k)
