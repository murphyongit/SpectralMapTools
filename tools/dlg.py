import sys, os, struct, UnityPy
d = sys.argv[1]; needle = sys.argv[2].encode()
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1"]:
    env.load_file(os.path.join(d, f))
scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try: s = obj.read(); scripts[(obj.assets_file.name.lower(), obj.path_id)] = s.m_ClassName
        except Exception: pass
def ext_name(af, fid): return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)

class R:
    def __init__(s, b, o): s.b = b; s.o = o
    def i(s): v = struct.unpack_from('<i', s.b, s.o)[0]; s.o += 4; return v
    def q(s): v = struct.unpack_from('<q', s.b, s.o)[0]; s.o += 8; return v
    def boolean(s): v = s.b[s.o]; s.o += 4; return bool(v)   # bools are 4-byte aligned
    def str(s):
        n = s.i(); v = s.b[s.o:s.o + n].decode('utf-8', 'replace'); s.o += (n + 3) & ~3; return v

for obj in env.objects:
    if obj.type.name != "MonoBehaviour": continue
    raw = obj.get_raw_data()
    if needle not in raw: continue
    fid = struct.unpack_from('<i', raw, 16)[0]; sp = struct.unpack_from('<q', raw, 20)[0]
    sc = scripts.get((ext_name(obj.assets_file, fid).lower(), sp))
    r = R(raw, 28); name = r.str()
    print(f"===== {sc} '{name}' ({obj.assets_file.name} pid {obj.path_id})")
    if sc != 'NPCDialogue': continue
    n = r.i()
    for k in range(n):
        lines = [r.str() for _ in range(r.i())]
        reqJ = r.boolean(); preId = r.str(); preIdx = r.i()
        reqItem = r.boolean(); reqItemId = r.str()
        addJ = r.boolean(); jId = r.str(); jIdx = r.i(); jLine = r.i()
        addItem = r.boolean(); itemId = r.str(); itemLine = r.i()
        addTooth = r.boolean(); tf = r.i(); tp = r.q(); toothLine = r.i()
        chSpec = r.boolean(); spec = r.i(); specLine = r.i()
        adv = r.boolean(); rep = r.boolean()
        print(f"\n--- stage {k}  advance={adv} repeat={rep}")
        if reqJ: print(f"    REQUIRES journal '{preId}' entry #{preIdx}")
        if reqItem: print(f"    REQUIRES item '{reqItemId}'")
        if addJ: print(f"    adds journal '{jId}' entry #{jIdx} at line {jLine}")
        if addItem: print(f"    GIVES item '{itemId}' at line {itemLine}")
        if addTooth: print(f"    gives tooth at line {toothLine}")
        if chSpec: print(f"    spectrum {spec:+d} at line {specLine}")
        for i, l in enumerate(lines): print(f"      [{i}] {l}")
    print(f"\n(parsed to offset {r.o} of {len(raw)})")
