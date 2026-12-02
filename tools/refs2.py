import sys, os, struct, UnityPy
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
def sc_of(obj):
    raw = obj.get_raw_data()
    if len(raw) < 28: return None, raw
    fid = struct.unpack_from('<i', raw, 16)[0]; spid = struct.unpack_from('<q', raw, 20)[0]
    try: return scripts.get((ext_name(obj.assets_file, fid).lower(), spid)), raw
    except Exception: return None, raw
def mbname(raw):
    nl = struct.unpack_from('<i', raw, 28)[0]
    return raw[32:32 + nl].decode('utf-8', 'replace') if 0 <= nl < 300 else '?'

defs = {}  # pid in resources.assets -> name
for pid, obj in files['resources.assets'].items():
    if obj.type.name == 'MonoBehaviour':
        sc, raw = sc_of(obj)
        if sc == 'ToothObject': defs[pid] = mbname(raw)

gonames = {}
for fname, objs in files.items():
    for pid, obj in objs.items():
        if obj.type.name == 'GameObject':
            try: gonames[(fname, pid)] = obj.read().m_Name
            except Exception: pass

for fname, objs in files.items():
    af = next(iter(objs.values())).assets_file
    exts = [os.path.basename(e.path).lower() for e in af.externals]
    fid = 0 if fname == 'resources.assets' else (exts.index('resources.assets') + 1 if 'resources.assets' in exts else None)
    if fid is None: continue
    pats = {struct.pack('<iq', fid, pid): n for pid, n in defs.items()}
    for pid, obj in objs.items():
        if obj.type.name != 'MonoBehaviour': continue
        sc, raw = sc_of(obj)
        if sc in ('ToothPickup', 'ToothObject'): continue
        for k, n in pats.items():
            i = raw.find(k)
            while i >= 0:
                own = gonames.get((fname, struct.unpack_from('<q', raw, 4)[0]), '') if len(raw) > 12 else ''
                extra = ''
                if sc == 'Enemy':
                    # DropsTooth bool sits right before ToothData PPtr (after float ChanceToDropPickup)
                    extra = f" DropsTooth={raw[i-4]}"
                print(f"{n:32s} <- {sc} '{mbname(raw) or own}' in {fname}{extra}")
                i = raw.find(k, i + 1)

# Which NPCDialogue assets are referenced by NPCs placed in level1?
print()
dlg = {}
for fname, objs in files.items():
    for pid, obj in objs.items():
        if obj.type.name == 'MonoBehaviour':
            sc, raw = sc_of(obj)
            if sc == 'NPCDialogue': dlg[(fname, pid)] = mbname(raw)
print("NPCDialogue assets:", len(dlg))
level = files['level1']; af = next(iter(level.values())).assets_file
exts = [os.path.basename(e.path).lower() for e in af.externals]
used = {}
for pid, obj in level.items():
    if obj.type.name != 'MonoBehaviour': continue
    sc, raw = sc_of(obj)
    if sc not in ('NPC',): continue
    own = gonames.get(('level1', struct.unpack_from('<q', raw, 4)[0]), '?')
    for (fname, dpid), n in dlg.items():
        f = 0 if fname == 'level1' else (exts.index(fname.lower()) + 1 if fname.lower() in exts else None)
        if f is None: continue
        if struct.pack('<iq', f, dpid) in raw: used.setdefault(n, []).append(own)
for n in sorted(dlg.values()):
    print(f"  {n:40s} used by NPCs: {used.get(n, [])}")
