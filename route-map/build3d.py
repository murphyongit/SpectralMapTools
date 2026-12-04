import json, re, sys, os, math
import numpy as np
D = json.load(open('data3d.json'))

import ctypes, struct
LIB = ctypes.CDLL('/home/claude/tools/libseg.so'); LIB.seg_body.restype = ctypes.c_int; LIB.seg_body.argtypes = [ctypes.c_float] * 6
LIB.seg_init.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_float, ctypes.c_float, ctypes.c_float, ctypes.c_int, ctypes.c_int, ctypes.c_int]
def _tris():
    b = open('/home/claude/map/level_col.bin', 'rb').read(); o = 0; out = []
    for c in range(5):
        nv, nt = struct.unpack_from('<II', b, o); o += 8
        V = np.frombuffer(b, np.float32, nv * 3, o).reshape(-1, 3); o += nv * 12
        F = np.frombuffer(b, np.uint32, nt * 3, o).reshape(-1, 3).astype(np.int64); o += nt * 12
        if c in (0, 1): out.append(V[F])
    return np.concatenate(out).astype(np.float32)
TRIS = _tris(); TMN = TRIS.min(1); TMX = TRIS.max(1); _cur = [None]
def use_zone(P):
    P = np.array(P); lo = P.min(0) - 10; hi = P.max(0) + 10
    key = tuple(np.round(lo)) + tuple(np.round(hi))
    if _cur[0] == key: return
    zt = np.ascontiguousarray(TRIS[np.all(TMX >= lo, 1) & np.all(TMN <= hi, 1)]); ext = np.ceil(hi - lo).astype(int) + 1
    LIB.seg_init(zt.ctypes.data, len(zt), float(lo[0]), float(lo[1]), float(lo[2]), int(ext[0]), int(ext[1]), int(ext[2])); _cur[0] = key
def clear(a, b):   # path points are feet + 1
    return not LIB.seg_body(float(a[0]), float(a[1] - 1), float(a[2]), float(b[0]), float(b[1] - 1), float(b[2]))
def rdp(P, eps=0.5):
    if len(P) < 3: return P
    A = np.array(P[0]); B = np.array(P[-1]); AB = B - A; L = np.linalg.norm(AB)
    X = np.array(P[1:-1])
    d = np.linalg.norm(np.cross(X - A, AB), axis=1) / L if L > 1e-6 else np.linalg.norm(X - A, axis=1)
    i = int(np.argmax(d))
    if d[i] <= eps and clear(P[0], P[-1]): return [P[0], P[-1]]
    return rdp(P[:i + 2], eps)[:-1] + rdp(P[i + 1:], eps)

def zone(p):
    x, y, z = p
    if y > 39000: return 'sky'
    if y < -1000: return 'bognus'
    if 0 <= x <= 90 and -560 <= y <= -440 and -260 <= z <= -140: return 'moldisland'
    if 100 <= x <= 170 and -500 <= y <= -400 and -330 <= z <= -240: return 'mushroom'
    if 300 <= x <= 600 and -760 <= y <= -560 and -460 <= z <= -100: return 'depths'
    if -260 <= x <= -120 and -720 <= y <= -640 and -560 <= z <= -300: return 'membrane'
    return 'moldwood' if y >= -560 else None

nodes = [('start', D['start'])] + [('t:' + t['key'], t['p']) for t in D['teeth']] + [('g', D['toad'])] + [('u:' + u['key'], u['p']) for u in D['unlocks']]
for i, w in enumerate(D['warps']):
    if w['active'] or w['name'] == 'PurifyingWellPortal': nodes += [(f'wa:{i}', w['a']), (f'wb:{i}', w['b'])]
nodes += [('back', [24.1, -34.0, -267.0])] + [('cp:%d' % i, c['a']) for i, c in enumerate(D['checkpoints'])]
nodes += [('i:' + it['key'], it['p']) for it in D.get('items', [])]
CPS = np.array([c['a'] for c in D['checkpoints']], float)
def last_shrine(P):
    # the last Fungal Shrine the path walks past (within 6 u across, 4 u up/down): you can save there on the way
    ls = -1
    for q in P:
        d = np.hypot(CPS[:, 0] - q[0], CPS[:, 2] - q[2]); m = (d < 6) & (np.abs(CPS[:, 1] - q[1]) < 5)
        if m.any(): ls = int(np.argmin(np.where(m, d, 1e9)))
    return ls

states, reach, passes, manual = {}, {}, {}, {}
for pf in sys.argv[1:]:
    key = re.search(r'_(\d{3})\.json$', pf).group(1)
    PJ = json.load(open(pf)); pairs = PJ['pairs']
    # door triggers that sit inside frames: borrow the paths of the nearest connected point within 12 u
    seen = set()
    for k in pairs: a_, b_ = k.split('|'); seen |= {a_, b_}
    for iso, ip in nodes:
        if iso in seen: continue
        cand = [(math.dist(p, ip), n) for n, p in nodes if n in seen and zone(p) == zone(ip)]
        if not cand: continue
        d, near = min(cand)
        if d > 12: continue
        for k in list(pairs):
            a_, b_ = k.split('|'); v = pairs[k]
            if b_ == near and a_ != iso: pairs[f'{a_}|{iso}'] = [round(v[0] + d, 1), v[1], v[2], v[3] + [list(ip)]] + v[4:]
            if a_ == near and b_ != iso: pairs[f'{iso}|{b_}'] = [round(v[0] + d, 1), v[1], v[2], [list(ip)] + v[3]] + v[4:]
    passes[key] = {k: last_shrine(v[3]) for k, v in pairs.items()}; passes[key] = {k: v for k, v in passes[key].items() if v >= 0}
    for k, v in pairs.items():
        use_zone(v[3]) if len(v[3]) > 2 else None
        v[3] = rdp(v[3])
    states[key] = pairs; reach.update(PJ.get('reach_up', {})); manual.update(PJ.get('manual', {}))
    print(key, len(pairs), 'pairs')
if states: D['paths'] = {'states': states, 'reach': reach, 'passes': passes, 'manual': manual, 'flingok': json.load(open('flingok.json')) if os.path.exists('flingok.json') else []}
t = open('template3d.html').read()
assert '/*DATA*/null' in t
open('pub/index.html', 'w').write(t.replace('/*DATA*/null', json.dumps(D, separators=(',', ':'))))
print('built', os.path.getsize('pub/index.html') // 1024, 'KB', 'paths' in D)
# a second page that follows a recorded run's exact order (run.json: order of stops + the run's split times)
if os.path.exists('run.json'):
    R = json.load(open('run.json')); D['run'] = R
    rt = t.replace('<title>Spectral Map tooth route</title>', '<title>' + R['title'] + '</title>').replace('<h1>Tooth route planner</h1>', '<h1>' + R['title'] + '</h1>')
    os.makedirs('pubrun', exist_ok=True)
    open('pubrun/index.html', 'w').write(rt.replace('/*DATA*/null', json.dumps(D, separators=(',', ':'))))
    print('built run page', os.path.getsize('pubrun/index.html') // 1024, 'KB')
