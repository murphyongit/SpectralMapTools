import sys, os, struct, UnityPy, re
d = sys.argv[1]
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1", "level2"]:
    p = os.path.join(d, f)
    if os.path.exists(p): env.load_file(p)

scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try: s = obj.read(); scripts[(obj.assets_file.name.lower(), obj.path_id)] = s.m_ClassName
        except Exception: pass
files = {}
for obj in env.objects: files.setdefault(obj.assets_file.name, {})[obj.path_id] = obj

def ext_name(af, fid): return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)

level = files['level1']; af = next(iter(level.values())).assets_file
ext = [os.path.basename(e.path).lower() for e in af.externals]
res_fid = ext.index('resources.assets') + 1

# targets: tooth defs in resources.assets, and GameObjects by name
targets = {}
for pid, obj in files['resources.assets'].items():
    if obj.type.name == 'MonoBehaviour':
        raw = obj.get_raw_data()
        fid = struct.unpack_from('<i', raw, 16)[0]; spid = struct.unpack_from('<q', raw, 20)[0]
        if scripts.get((ext_name(obj.assets_file, fid).lower(), spid)) == 'ToothObject':
            nl = struct.unpack_from('<i', raw, 28)[0]; name = raw[32:32 + nl].decode()
            targets[struct.pack('<iq', res_fid, pid)] = 'DEF:' + name

gonames = {}
for pid, obj in level.items():
    if obj.type.name == 'GameObject':
        try:
            g = obj.read(); gonames[pid] = g.m_Name
        except Exception: pass
want_go = set(sys.argv[2:])
for pid, n in gonames.items():
    if n in want_go:
        targets[struct.pack('<iq', 0, pid)] = 'GO:' + n

def owner(obj):
    raw = obj.get_raw_data()
    try:
        gpid = struct.unpack_from('<q', raw, 4)[0]
        return gonames.get(gpid, '?')
    except Exception: return '?'

strre = re.compile(rb'[\x20-\x7e]{4,}')
for pid, obj in level.items():
    if obj.type.name != 'MonoBehaviour': continue
    raw = obj.get_raw_data()
    hits = [(raw.find(k), v) for k, v in targets.items() if k in raw]
    if not hits: continue
    fid = struct.unpack_from('<i', raw, 16)[0]; spid = struct.unpack_from('<q', raw, 20)[0]
    sc = scripts.get((ext_name(obj.assets_file, fid).lower(), spid), '?')
    if sc == 'ToothPickup': continue
    for off, v in sorted(hits):
        # strings shortly after the reference (method names etc)
        tail = raw[off: off + 160]
        strs = [s.decode() for s in strre.findall(tail)][:4]
        head = raw[max(0, off - 120): off]
        hs = [s.decode() for s in strre.findall(head)][-3:]
        print(f"{v:40s} <- {sc} on '{owner(obj)}'  before={hs} after={strs}")
