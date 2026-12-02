import sys, os, struct, re, UnityPy
d = sys.argv[1]; needles = [a.encode() for a in sys.argv[2:]]
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1"]:
    env.load_file(os.path.join(d, f))
scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try: s = obj.read(); scripts[(obj.assets_file.name.lower(), obj.path_id)] = s.m_ClassName
        except Exception: pass
def ext_name(af, fid): return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)
gon = {}
for obj in env.objects:
    if obj.type.name == 'GameObject':
        try:
            g = obj.read(); gon[(obj.assets_file.name, obj.path_id)] = (g.m_Name, g.m_IsActive)
        except Exception: pass
strre = re.compile(rb'[\x20-\x7e]{3,}')
for obj in env.objects:
    if obj.type.name != "MonoBehaviour": continue
    raw = obj.get_raw_data()
    if not any(n in raw for n in needles): continue
    fid = struct.unpack_from('<i', raw, 16)[0]; sp = struct.unpack_from('<q', raw, 20)[0]
    sc = scripts.get((ext_name(obj.assets_file, fid).lower(), sp), '?')
    if sc in ('NPCDialogue',): continue
    own = gon.get((obj.assets_file.name, struct.unpack_from('<q', raw, 4)[0]), ('?', None))
    # list PPtr targets in UnityEvents: find "SetActive"/method strings with preceding pptr
    strs = [s.decode() for s in strre.findall(raw[28:])]
    # resolve local gameobject pptrs (fileID 0) anywhere in raw
    tgts = []
    for i in range(28, len(raw) - 12, 4):
        f0 = struct.unpack_from('<i', raw, i)[0]
        if f0 != 0: continue
        pid = struct.unpack_from('<q', raw, i + 4)[0]
        if pid and (obj.assets_file.name, pid) in gon and pid != struct.unpack_from('<q', raw, 4)[0]:
            n, a = gon[(obj.assets_file.name, pid)]
            tgts.append(f"{n}{'' if a else '[OFF]'}")
    print(f"{sc:24s} on '{own[0]}'{'' if own[1] else ' [OFF]'} ({obj.assets_file.name})")
    print("      strings:", [s for s in strs if not s.startswith('UnityEngine')][:14])
    print("      gameobject refs:", tgts[:12])
