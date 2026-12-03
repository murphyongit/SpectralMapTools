import json, re, sys, os
src = open('pub/index.html').read() if not os.path.exists('data3d.json') else None
if src is not None:
    D = json.loads(re.search(r'const DATA = (\{.*?\});\n', src).group(1)); D.pop('paths', None)
    json.dump(D, open('data3d.json', 'w'))
D = json.load(open('data3d.json'))
pf = sys.argv[1] if len(sys.argv) > 1 else None
if pf and os.path.exists(pf):
    PJ = json.load(open(pf))
    import numpy as np
    def rdp(P, eps=0.6):
        if len(P) < 3: return P
        A = np.array(P[0]); B = np.array(P[-1]); AB = B - A; L = np.linalg.norm(AB)
        X = np.array(P[1:-1])
        d = np.linalg.norm(np.cross(X - A, AB), axis=1) / L if L > 1e-6 else np.linalg.norm(X - A, axis=1)
        i = int(np.argmax(d))
        if d[i] <= eps: return [P[0], P[-1]]
        return rdp(P[:i + 2], eps)[:-1] + rdp(P[i + 1:], eps)
    # unconnected points (door triggers inside frames) borrow the paths of the nearest connected point within 12 u
    src = open('/home/claude/tools/paths17.py').read()
    pre = src[:src.index("# ---- triangles ----")].replace("html = open(f'{MAP}/pub/index.html').read()\nDATA = json.loads(re.search(r'const DATA = (\\{.*?\\});\\n', html).group(1))", "DATA = json.load(open(f'{MAP}/data3d.json'))")
    g = {}; exec(pre, g)
    pairs = PJ['pairs']; seen = set()
    for k in pairs: a_, b_ = k.split('|'); seen |= {a_, b_}
    nodes = g['nodes']; zone = g['zone']
    for iso, ip in nodes:
        if iso in seen: continue
        cand = [(np.linalg.norm(np.array(p) - np.array(ip)), n) for n, p in nodes if n in seen and zone(p) == zone(ip)]
        if not cand: continue
        d, near = min(cand)
        if d > 12: print('  still unconnected', iso); continue
        for k in list(pairs):
            a_, b_ = k.split('|'); v = pairs[k]
            if b_ == near and a_ != iso: pairs[f'{a_}|{iso}'] = [round(v[0] + d, 1), v[1], v[2], v[3] + [list(ip)], v[4], v[5]]
            if a_ == near and b_ != iso: pairs[f'{iso}|{b_}'] = [round(v[0] + d, 1), v[1], v[2], [list(ip)] + v[3], v[4], v[5]]
        print('  ', iso, 'borrows paths from', near, f'({d:.1f} u)')
    # hug the real floor: drop walking points onto the scanned surface below them (jump arcs over real gaps are left alone)
    SC = g.get('SCAN') or {}
    def floor_below(p):
        for zn_, z in SC.items():
            lo_ = z['lo']; c_ = z['cell']; nx_, ny_, nz_ = z['dims']
            if not (lo_[0] <= p[0] < lo_[0] + nx_ * c_ and lo_[1] - 2 <= p[1] < lo_[1] + ny_ * c_ + 2 and lo_[2] <= p[2] < lo_[2] + nz_ * c_): continue
            best = None
            for h in z['cols'].get((int((p[0] - lo_[0]) // c_), int((p[2] - lo_[2]) // c_)), []):
                if (h[2] & 3) == 3 and h[3] != 8 and h[0] <= p[1] + 0.6 and p[1] - h[0] <= 8.5 and (best is None or h[0] > best): best = h[0]
            return best
        return None
    snapped = 0
    for k, v in PJ['pairs'].items():
        for q in v[3]:
            fb = floor_below(q)
            if fb is not None: q[1] = round(fb + 1.0, 1); snapped += 1
    print('  points dropped onto the floor:', snapped)
    for k, v in PJ['pairs'].items(): v[3] = rdp(v[3])
    D['paths'] = PJ
t = open('template3d.html').read()
assert '/*DATA*/null' in t
open('pub/index.html', 'w').write(t.replace('/*DATA*/null', json.dumps(D, separators=(',', ':'))))
print('built', os.path.getsize('pub/index.html') // 1024, 'KB', 'paths' in D)
