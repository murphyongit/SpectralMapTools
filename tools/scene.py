"""Shared loader: UnityPy env + script resolution + world transforms + mbparse."""
import os, struct, sys
import numpy as np
import UnityPy
sys.path.insert(0, os.path.dirname(__file__))
from mbparse import Meta, Parser

ROOT = '/home/claude'
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1"]:
    env.load_file(os.path.join(ROOT, 'assets', f))
objs = {(o.assets_file.name, o.path_id): o for o in env.objects}
scripts = {}
for o in env.objects:
    if o.type.name == 'MonoScript':
        try:
            s = o.read(); scripts[(o.assets_file.name.lower(), o.path_id)] = ((s.m_Namespace + '.') if s.m_Namespace else '') + s.m_ClassName
        except Exception: pass
meta = Meta(os.path.join(ROOT, 'sm', 'Assembly-CSharp.dll'))
parser = Parser(meta)

def ext_name(af, fid): return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)

def script_of(o):
    b = o.get_raw_data()
    if len(b) < 28: return None, b
    try: return scripts.get((ext_name(o.assets_file, struct.unpack_from('<i', b, 16)[0]).lower(), struct.unpack_from('<q', b, 20)[0])), b
    except Exception: return None, b

_go_cache = {}
def go_of_mb(o, raw=None):
    raw = raw or o.get_raw_data()
    k = (o.assets_file.name, struct.unpack_from('<q', raw, 4)[0])
    if k not in _go_cache:
        try: _go_cache[k] = objs[k].read()
        except Exception: _go_cache[k] = None
    return _go_cache[k]

def qmat(x, y, z, w):
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])

_tr_cache = {}
def tr_of_go(go):
    for c in go.m_Component:
        p = c.component if hasattr(c, 'component') else c
        try:
            co = p.deref()
            if co.type.name in ('Transform', 'RectTransform'): return co
        except Exception: pass
    return None

_world = {}
def world_of_tr_obj(tobj):
    key = (tobj.assets_file.name, tobj.path_id)
    if key in _world: return _world[key]
    t = tobj.read()
    lp, lr, ls = t.m_LocalPosition, t.m_LocalRotation, t.m_LocalScale
    m = np.eye(4); m[:3, :3] = qmat(lr.x, lr.y, lr.z, lr.w) @ np.diag([ls.x, ls.y, ls.z]); m[:3, 3] = [lp.x, lp.y, lp.z]
    if t.m_Father.path_id:
        try: m = world_of_tr_obj(t.m_Father.deref()) @ m
        except Exception: pass
    _world[key] = m
    return m

def world_of_go(go):
    t = tr_of_go(go)
    return world_of_tr_obj(t) if t is not None else np.eye(4)

def active_in_hierarchy(go):
    t = tr_of_go(go)
    while t is not None:
        tt = t.read(); g = tt.m_GameObject.read()
        if not g.m_IsActive: return False
        t = tt.m_Father.deref() if tt.m_Father.path_id else None
    return True

def resolve_pptr(af, pp):
    """pp = ('pptr', fileID, pathID) -> object or None"""
    if not isinstance(pp, tuple) or len(pp) < 3 or pp[2] == 0: return None
    try: return objs.get((ext_name(af, pp[1]), pp[2]))
    except Exception: return None

def name_of(o):
    if o is None: return None
    if o.type.name == 'GameObject': return o.read().m_Name
    if o.type.name in ('Transform', 'RectTransform'): return o.read().m_GameObject.read().m_Name
    if o.type.name == 'MonoBehaviour':
        g = go_of_mb(o); return g.m_Name if g else '?'
    try: return o.read().m_Name
    except Exception: return o.type.name

def pos_of(o):
    if o is None: return None
    if o.type.name in ('Transform', 'RectTransform'): return world_of_tr_obj(o)[:3, 3]
    if o.type.name == 'GameObject': return world_of_go(o.read())[:3, 3]
    if o.type.name == 'MonoBehaviour':
        g = go_of_mb(o); return world_of_go(g)[:3, 3] if g else None
    return None

def components(cls_full, file='level1'):
    for k, o in objs.items():
        if k[0] != file or o.type.name != 'MonoBehaviour': continue
        c, raw = script_of(o)
        if c == cls_full: yield o, raw

def parse(o, raw, cls_full):
    return parser.parse_mb(raw, cls_full)
