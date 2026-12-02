import sys, os, struct, UnityPy, json
import numpy as np

d = sys.argv[1]
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1", "level2"]:
    p = os.path.join(d, f)
    if os.path.exists(p): env.load_file(p)

scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try:
            s = obj.read(); scripts[(obj.assets_file.name.lower(), obj.path_id)] = s.m_ClassName
        except Exception: pass

files = {}
for obj in env.objects:
    files.setdefault(obj.assets_file.name, {})[obj.path_id] = obj

def ext_name(af, fid):
    return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)

def script_of(obj):
    raw = obj.get_raw_data()
    fid = struct.unpack_from('<i', raw, 16)[0]; pid = struct.unpack_from('<q', raw, 20)[0]
    return scripts.get((ext_name(obj.assets_file, fid).lower(), pid)), raw

def mb_name_and_body(raw):
    nl = struct.unpack_from('<i', raw, 28)[0]
    name = raw[32:32 + nl].decode('utf-8', 'replace')
    off = 32 + ((nl + 3) & ~3)
    return name, off

def read_str(raw, off):
    n = struct.unpack_from('<i', raw, off)[0]
    s = raw[off + 4: off + 4 + n].decode('utf-8', 'replace')
    return s, off + 4 + ((n + 3) & ~3)

# Tooth definitions (ScriptableObjects)
defs = {}
pickups = []
for obj in env.objects:
    if obj.type.name != "MonoBehaviour": continue
    sc, raw = script_of(obj)
    if sc == "ToothObject":
        name, off = mb_name_and_body(raw)
        tid, off = read_str(raw, off)
        defs[(obj.assets_file.name, obj.path_id)] = (name, tid)
    elif sc == "ToothPickup":
        name, off = mb_name_and_body(raw)
        dfid = struct.unpack_from('<i', raw, off)[0]; dpid = struct.unpack_from('<q', raw, off + 4)[0]; off += 12
        tid, off = read_str(raw, off)
        go_fid = struct.unpack_from('<i', raw, 0)[0]; go_pid = struct.unpack_from('<q', raw, 4)[0]
        enabled = raw[12]
        pickups.append(dict(file=obj.assets_file.name, af=obj.assets_file, pid=obj.path_id, data=(ext_name(obj.assets_file, dfid), dpid), id=tid, go=go_pid, enabled=enabled))

def quat_mat(q):
    x, y, z, w = q
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)],
                     [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)],
                     [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])

def go_info(af, go_pid):
    go = files[af.name][go_pid].read()
    tr = None
    comps = []
    for c in go.m_Component:
        ptr = c.component if hasattr(c, 'component') else c
        try:
            co = ptr.deref()
            comps.append(co.type.name)
            if co.type.name in ("Transform", "RectTransform"): tr = co.read()
        except Exception:
            pass
    return go, tr, comps

out = []
for pk in pickups:
    af = pk['af']
    go, tr, comps = go_info(af, pk['go'])
    # walk up hierarchy
    chain = []
    M = np.eye(4)
    t = tr
    active_all = bool(go.m_IsActive)
    mats = []
    while t is not None:
        lp = t.m_LocalPosition; lr = t.m_LocalRotation; ls = t.m_LocalScale
        m = np.eye(4); m[:3, :3] = quat_mat((lr.x, lr.y, lr.z, lr.w)) @ np.diag([ls.x, ls.y, ls.z]); m[:3, 3] = [lp.x, lp.y, lp.z]
        mats.append(m)
        g = t.m_GameObject.read()
        chain.append((g.m_Name, bool(g.m_IsActive)))
        if not g.m_IsActive: active_all = False
        try:
            t = t.m_Father.read() if t.m_Father.path_id != 0 else None
        except Exception:
            t = None
    for m in reversed(mats): M = M @ m
    wp = M[:3, 3]
    dname = defs.get(pk['data'], ("?", "?"))
    out.append(dict(name=go.m_Name, file=pk['file'], id=pk['id'], def_name=dname[0], def_id=dname[1], pos=[round(float(v), 2) for v in wp],
                    go_active=bool(go.m_IsActive), active_in_hierarchy=active_all, comp_enabled=pk['enabled'],
                    path=" / ".join(f"{n}{'' if a else ' [OFF]'}" for n, a in reversed(chain)), layer=go.m_Layer))

print("TOOTH DEFINITIONS:", len(defs))
for k, v in sorted(defs.items(), key=lambda kv: kv[1][0]): print("  ", v, k[0])
print()
print("PICKUPS PLACED:", len(out))
for o in sorted(out, key=lambda o: o['path']):
    print(json.dumps(o))
used = set(o['def_name'] for o in out)
print()
print("Definitions with no pickup in any scene:", sorted(v[0] for v in defs.values() if v[0] not in used))
