import json, re, sys, os, math
import numpy as np
D = json.load(open('data3d.json'))

def rdp(P, eps=0.5):
    if len(P) < 3: return P
    A = np.array(P[0]); B = np.array(P[-1]); AB = B - A; L = np.linalg.norm(AB)
    X = np.array(P[1:-1])
    d = np.linalg.norm(np.cross(X - A, AB), axis=1) / L if L > 1e-6 else np.linalg.norm(X - A, axis=1)
    i = int(np.argmax(d))
    if d[i] <= eps: return [P[0], P[-1]]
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
nodes += [('back', [24.1, -34.0, -267.0])]

states, reach = {}, {}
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
    for k, v in pairs.items(): v[3] = rdp(v[3])
    states[key] = pairs; reach.update(PJ.get('reach_up', {}))
    print(key, len(pairs), 'pairs')
if states: D['paths'] = {'states': states, 'reach': reach, 'flingok': json.load(open('flingok.json')) if os.path.exists('flingok.json') else []}
t = open('template3d.html').read()
assert '/*DATA*/null' in t
open('pub/index.html', 'w').write(t.replace('/*DATA*/null', json.dumps(D, separators=(',', ':'))))
print('built', os.path.getsize('pub/index.html') // 1024, 'KB', 'paths' in D)
