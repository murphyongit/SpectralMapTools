import sys, os, struct, UnityPy
import numpy as np
d = sys.argv[1]
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1"]:
    env.load_file(os.path.join(d, f))
sc = {}
for o in env.objects:
    if o.type.name == 'MonoScript':
        try: s = o.read(); sc[(o.assets_file.name.lower(), o.path_id)] = s.m_ClassName
        except: pass
def en(af, f): return af.name if f == 0 else os.path.basename(af.externals[f - 1].path)
objs = {(o.assets_file.name, o.path_id): o for o in env.objects}

def q(qq):
    x, y, z, w = qq
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])
def world(tr):
    M = np.eye(4); mats = []; t = tr
    while t is not None:
        lp, lr, ls = t.m_LocalPosition, t.m_LocalRotation, t.m_LocalScale
        m = np.eye(4); m[:3, :3] = q((lr.x, lr.y, lr.z, lr.w)) @ np.diag([ls.x, ls.y, ls.z]); m[:3, 3] = [lp.x, lp.y, lp.z]; mats.append(m)
        t = t.m_Father.read() if t.m_Father.path_id else None
    for m in reversed(mats): M = M @ m
    return M
def go_tr(go):
    for c in go.m_Component:
        p = c.component if hasattr(c, 'component') else c
        co = p.deref()
        if co.type.name in ('Transform', 'RectTransform'): return co.read()
def colliders(go, M, depth=0, out=None):
    out = out if out is not None else []
    for c in go.m_Component:
        p = c.component if hasattr(c, 'component') else c
        co = p.deref()
        if co.type.name == 'BoxCollider':
            t = co.read_typetree(); sz = np.array([t['m_Size']['x'], t['m_Size']['y'], t['m_Size']['z']])
            out.append(('box', go.m_Name, np.round(np.abs(np.diag(M[:3, :3]) if False else np.linalg.norm(M[:3, :3], axis=0)) * sz, 2).tolist(), t['m_IsTrigger']))
        elif co.type.name == 'MeshCollider':
            t = co.read_typetree(); out.append(('mesh', go.m_Name, None, t.get('m_IsTrigger')))
        elif co.type.name == 'Rigidbody':
            t = co.read_typetree(); out.append(('rb', go.m_Name, 'kinematic' if t['m_IsKinematic'] else 'dynamic', None))
    tr = go_tr(go)
    for ch in tr.m_Children:
        ct = ch.read(); cg = ct.m_GameObject.read()
        colliders(cg, world(ct), depth + 1, out)
    return out

def curve(tt):
    try: return [(round(k['time'], 2), round(k['value'], 2)) for k in tt['m_Curve']]
    except Exception: return '?'

want = set(sys.argv[2:])
for k, o in objs.items():
    if k[0] != 'level1' or o.type.name != 'MonoBehaviour': continue
    b = o.get_raw_data()
    try: cls = sc.get((en(o.assets_file, struct.unpack_from('<i', b, 16)[0]).lower(), struct.unpack_from('<q', b, 20)[0]))
    except: continue
    if cls not in want: continue
    go = objs[('level1', struct.unpack_from('<q', b, 4)[0])].read()
    tr = go_tr(go); M = world(tr); pos = np.round(M[:3, 3], 1).tolist()
    extra = ''
    try:
        tt = o.read_typetree()
    except Exception:
        tt = None
    if cls == 'ShrinkStep' and tt: extra = f"dur={tt.get('shrinkDuration')} curve={curve(tt['Curve'])}"
    if cls == 'MovingPlatform' and tt:
        tg = []
        for p in tt['Targets']:
            try:
                tgo = objs[('level1', p['m_PathID'])].read(); tg.append(np.round(world(tgo)[:3, 3], 1).tolist())
            except Exception: tg.append('?')
        extra = f"dur={tt['Duration']} pingpong={tt['pingPong']} ridable={tt['Ridable']} cap={tt['MomentumCap']} targets={tg}"
    if cls == 'HiddenArea' and tt: extra = f"hidden={tt['hiddenPosition']} revealed={tt['revealedPosition']} dur={tt['movementDur']}"
    cols = colliders(go, M)
    print(f"{cls:15s} {go.m_Name:28s} {'on ' if go.m_IsActive else 'OFF'} pos={pos} {extra}")
    print(f"{'':15s}   colliders: {[c for c in cols][:6]}")
