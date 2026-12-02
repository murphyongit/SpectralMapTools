import sys, os, struct, UnityPy
import numpy as np
d = sys.argv[1]; names = set(sys.argv[2:])
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1"]:
    env.load_file(os.path.join(d, f))
files = {}
for obj in env.objects: files.setdefault(obj.assets_file.name, {})[obj.path_id] = obj
scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try: s = obj.read(); scripts[(obj.assets_file.name.lower(), obj.path_id)] = s.m_ClassName
        except Exception: pass
def ext_name(af, fid): return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)
def q(qq):
    x, y, z, w = qq
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])
lvl = files['level1']
for pid, obj in lvl.items():
    if obj.type.name != 'GameObject': continue
    g = obj.read()
    if g.m_Name not in names: continue
    tr = None; comps = []
    for c in g.m_Component:
        ptr = c.component if hasattr(c, 'component') else c
        try:
            co = ptr.deref();
            if co.type.name in ('Transform', 'RectTransform'): tr = co.read()
            elif co.type.name == 'MonoBehaviour':
                raw = co.get_raw_data(); fid = struct.unpack_from('<i', raw, 16)[0]; sp = struct.unpack_from('<q', raw, 20)[0]
                comps.append(scripts.get((ext_name(co.assets_file, fid).lower(), sp), '?') + ('' if raw[12] else '(disabled)'))
        except Exception: pass
    chain = []; mats = []; t = tr; act = True
    while t is not None:
        gg = t.m_GameObject.read(); chain.append(gg.m_Name + ('' if gg.m_IsActive else ' [OFF]'))
        if not gg.m_IsActive: act = False
        lp, lr, ls = t.m_LocalPosition, t.m_LocalRotation, t.m_LocalScale
        m = np.eye(4); m[:3, :3] = q((lr.x, lr.y, lr.z, lr.w)) @ np.diag([ls.x, ls.y, ls.z]); m[:3, 3] = [lp.x, lp.y, lp.z]; mats.append(m)
        t = t.m_Father.read() if t.m_Father.path_id != 0 else None
    M = np.eye(4)
    for m in reversed(mats): M = M @ m
    print(f"{g.m_Name:22s} active={act} pos={np.round(M[:3,3],1).tolist()} path={' / '.join(reversed(chain))}  comps={comps}")
