import json, math, numpy as np, sys
sys.argv = ['x', '/tmp/x.json']
exec(open('/home/claude/tools/paths17.py').read().split('# ---- triangles ----')[0].replace(
    "OUT = sys.argv[1] if len(sys.argv) > 1 else 'paths.json'", "OUT = 'x'").replace(
    "html = open(f'{MAP}/pub/index.html').read()\nDATA = json.loads(re.search(r'const DATA = (\\{.*?\\});\\n', html).group(1))",
    "DATA = json.load(open(f'{MAP}/data3d.json'))"))
ok = []
for zn, sz in SCAN.items():
    zn_nodes = [(i, p) for i, p in nodes if zone(p) == zn]
    lo = np.array(sz['lo']); c = sz['cell']; occ = sz['occ']; dims = np.array(sz['dims'])
    for ia, pa in zn_nodes:
        for ib, pb in zn_nodes:
            if ia == ib: continue
            a = np.array(pa) + [0, 1.5, 0]; b = np.array(pb) + [0, 1.5, 0]; L = np.linalg.norm(b - a)
            if L < 10: continue
            n = int(L / (c * 0.5)); clear = True
            for f in np.linspace(0, 1, n + 1):
                d = f * L
                if d < 3 or d > L - 3: continue
                q = np.floor((a + (b - a) * f - lo) / c).astype(int)
                if np.any(q < 0) or np.any(q >= dims): continue
                if occ[q[0], q[1], q[2]]: clear = False; break
            if clear: ok.append(f'{ia}|{ib}')
json.dump(ok, open('/home/claude/map/flingok.json', 'w'))
print('clear fling lines', len(ok)); print([k for k in ok if 'OnMyFace' in k.split('|')[1] or 'PurifyWell' in k.split('|')[1]][:20])
