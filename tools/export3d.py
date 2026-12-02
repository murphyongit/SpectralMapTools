"""Export level1 collision geometry to a compact binary for the 3D map.
Layers (categories): 0 solid mesh, 1 primitive (box/capsule/sphere), 2 approximate (streamed mesh -> oriented box),
3 kill/reset zone, 4 decor (render-only meshes without colliders).
Output: level.bin = for each category: [u32 nverts][u32 ntris][f32 xyz * nverts][u32 idx * 3*ntris], header json alongside."""
import sys, os, struct, json, collections
import numpy as np
sys.path.insert(0, os.path.dirname(__file__))
from scene import *

SKIP_LAYERS = {3, 11, 14, 21, 25, 26, 6, 13, 18, 5, 15, 16, 19, 23}
cats = {i: ([], []) for i in range(5)}   # verts list of arrays, tri index arrays
counts = [0] * 5

def add(cat, V, F):
    vs, fs = cats[cat]
    base = sum(len(v) for v in vs)
    vs.append(np.asarray(V, np.float32)); fs.append(np.asarray(F, np.int64) + base)

def xf(M, V):
    V = np.asarray(V, np.float64)
    return (V @ M[:3, :3].T) + M[:3, 3]

mesh_cache = {}
def mesh_local(key):
    if key in mesh_cache: return mesh_cache[key]
    res = None
    try:
        m = objs[key].read()
        sd = getattr(m, 'm_StreamData', None)
        if sd and getattr(sd, 'path', ''):
            a = m.m_LocalAABB; res = ('aabb', (a.m_Center.x, a.m_Center.y, a.m_Center.z), (a.m_Extent.x, a.m_Extent.y, a.m_Extent.z), m.m_Name)
        else:
            V = []; F = []
            for line in m.export().splitlines():
                if line.startswith('v '):
                    _, x, y, z = line.split()[:4]; V.append((-float(x), float(y), float(z)))   # UnityPy flips X on export
                elif line.startswith('f '):
                    idx = [int(p.split('/')[0]) - 1 for p in line.split()[1:]]
                    for i in range(1, len(idx) - 1): F.append((idx[0], idx[i + 1], idx[i]))
            res = ('mesh', np.array(V), np.array(F, np.int64), m.m_Name) if V and F else None
    except Exception as e:
        res = None
    mesh_cache[key] = res
    return res

def box(M, c, e):
    c = np.array(c); e = np.array(e)
    P = [c + e * np.array([sx, sy, sz]) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    F = [(0, 1, 3), (0, 3, 2), (4, 6, 7), (4, 7, 5), (0, 4, 5), (0, 5, 1), (2, 3, 7), (2, 7, 6), (0, 2, 6), (0, 6, 4), (1, 5, 7), (1, 7, 3)]
    return xf(M, P), F

def cylinder(c, axis, r, h, seg=10):
    axis = axis / np.linalg.norm(axis)
    a1 = np.cross(axis, [0, 1, 0] if abs(axis[1]) < 0.9 else [1, 0, 0]); a1 /= np.linalg.norm(a1); a2 = np.cross(axis, a1)
    V = []; F = []
    for s in (-1, 1):
        for i in range(seg):
            t = 2 * np.pi * i / seg; V.append(c + axis * s * h / 2 + (a1 * np.cos(t) + a2 * np.sin(t)) * r)
    V.append(c - axis * (h / 2 + r)); V.append(c + axis * (h / 2 + r))
    b, tp = 2 * seg, 2 * seg + 1
    for i in range(seg):
        j = (i + 1) % seg
        F += [(i, j, seg + j), (i, seg + j, seg + i), (b, j, i), (tp, seg + i, seg + j)]
    return V, F

def sphere(c, r):
    t = (1 + 5 ** 0.5) / 2
    V = np.array([(-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t), (0, -1, -t), (0, 1, -t), (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1)], float)
    V = V / np.linalg.norm(V, axis=1)[:, None] * r + c
    F = [(0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
         (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1)]
    return V, F

has_collider = set()
approx_names = collections.Counter()
for k, o in objs.items():
    if k[0] != 'level1' or o.type.name not in ('BoxCollider', 'MeshCollider', 'SphereCollider', 'CapsuleCollider'): continue
    try: d = o.read_typetree()
    except Exception: continue
    gp = d['m_GameObject']['m_PathID']; has_collider.add(gp)
    if d.get('m_IsTrigger') or not d.get('m_Enabled', 1): continue
    go = objs[('level1', gp)].read()
    if go.m_Layer in SKIP_LAYERS or not active_in_hierarchy(go): continue
    kill = go.m_Layer == 8
    M = world_of_go(go)
    t = o.type.name
    if t == 'BoxCollider':
        c = (d['m_Center']['x'], d['m_Center']['y'], d['m_Center']['z']); e = (d['m_Size']['x'] / 2, d['m_Size']['y'] / 2, d['m_Size']['z'] / 2)
        if max(e) * np.linalg.norm(M[:3, :3], axis=0).max() > 1500: continue
        V, F = box(M, c, e); add(3 if kill else 1, V, F)
    elif t == 'SphereCollider':
        s = np.linalg.norm(M[:3, :3], axis=0); c = xf(M, [(d['m_Center']['x'], d['m_Center']['y'], d['m_Center']['z'])])[0]
        V, F = sphere(c, d['m_Radius'] * s.max()); add(3 if kill else 1, V, F)
    elif t == 'CapsuleCollider':
        s = np.linalg.norm(M[:3, :3], axis=0); di = d['m_Direction']
        axis = M[:3, di] / max(1e-6, s[di]); c = xf(M, [(d['m_Center']['x'], d['m_Center']['y'], d['m_Center']['z'])])[0]
        rs = max(s[i] for i in range(3) if i != di); r = d['m_Radius'] * rs; h = max(0, d['m_Height'] * s[di] - 2 * r)
        V, F = cylinder(c, axis, r, h); add(3 if kill else 1, V, F)
    else:
        mp = d['m_Mesh']
        if not mp['m_PathID']: continue
        key = (ext_name(o.assets_file, mp['m_FileID']), mp['m_PathID'])
        ml = mesh_local(key)
        if ml is None: continue
        if ml[0] == 'aabb':
            V, F = box(M, ml[1], ml[2]); add(3 if kill else 2, V, F); approx_names[ml[3]] += 1
        else:
            add(3 if kill else 0, xf(M, ml[1]), ml[2])

# decor: renderers on objects without colliders, inline meshes only
decor_tris = 0
for k, o in objs.items():
    if k[0] != 'level1' or o.type.name != 'MeshFilter': continue
    try: d = o.read_typetree()
    except Exception: continue
    gp = d['m_GameObject']['m_PathID']
    if gp in has_collider: continue
    go = objs[('level1', gp)].read()
    if go.m_Layer in SKIP_LAYERS or not active_in_hierarchy(go): continue
    mp = d['m_Mesh']
    if not mp['m_PathID']: continue
    key = (ext_name(o.assets_file, mp['m_FileID']), mp['m_PathID'])
    ml = mesh_local(key)
    if ml is None or ml[0] != 'mesh' or len(ml[2]) > 6000: continue
    if decor_tris + len(ml[2]) > 180000: continue
    add(4, xf(world_of_go(go), ml[1]), ml[2]); decor_tris += len(ml[2])

out = open(sys.argv[1], 'wb'); header = []
for c in range(5):
    vs, fs = cats[c]
    V = np.concatenate(vs).astype(np.float32) if vs else np.zeros((0, 3), np.float32)
    F = np.concatenate(fs).astype(np.uint32) if fs else np.zeros((0, 3), np.uint32)
    header.append(dict(nv=int(len(V)), nt=int(len(F))))
    out.write(struct.pack('<II', len(V), len(F))); out.write(V.tobytes()); out.write(F.tobytes())
out.close()
print('categories', header, 'MB', round(os.path.getsize(sys.argv[1]) / 1e6, 2))
print('approximated (streamed) meshes:', approx_names.most_common(8))
