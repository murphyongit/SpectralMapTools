import sys, os, struct, UnityPy
d = sys.argv[1]; owners = set(sys.argv[2:])
env = UnityPy.Environment()
for f in ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1"]:
    env.load_file(os.path.join(d, f))
scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try: s = obj.read(); scripts[(obj.assets_file.name.lower(), obj.path_id)] = s.m_ClassName
        except Exception: pass
def ext_name(af, fid): return af.name if fid == 0 else os.path.basename(af.externals[fid - 1].path)
objs = {(o.assets_file.name, o.path_id): o for o in env.objects}
gon = {}
for k, o in objs.items():
    if o.type.name == 'GameObject':
        try: g = o.read(); gon[k] = (g.m_Name, g.m_IsActive)
        except Exception: pass

def name_of(af, fid, pid):
    if pid == 0: return 'null'
    try: fn = ext_name(af, fid)
    except Exception: return f'?{fid}:{pid}'
    o = objs.get((fn, pid))
    if o is None: return f'{fn}:{pid}'
    if o.type.name == 'GameObject':
        n, a = gon.get((fn, pid), ('?', True)); return f'GO:{n}{"" if a else "[OFF]"}'
    if o.type.name == 'MonoBehaviour':
        raw = o.get_raw_data(); gp = struct.unpack_from('<q', raw, 4)[0]
        sfid = struct.unpack_from('<i', raw, 16)[0]; sp = struct.unpack_from('<q', raw, 20)[0]
        sc = scripts.get((ext_name(o.assets_file, sfid).lower(), sp), '?')
        nl = struct.unpack_from('<i', raw, 28)[0]; nm = raw[32:32+nl].decode('utf-8','replace')
        return f'{sc}:{nm or gon.get((fn, gp), ("?",))[0]}'
    return f'{o.type.name}:{pid}'

class R:
    def __init__(s, b, o): s.b = b; s.o = o
    def i(s): v = struct.unpack_from('<i', s.b, s.o)[0]; s.o += 4; return v
    def f(s): v = struct.unpack_from('<f', s.b, s.o)[0]; s.o += 4; return v
    def q(s): v = struct.unpack_from('<q', s.b, s.o)[0]; s.o += 8; return v
    def bo(s): v = s.b[s.o]; s.o += 4; return bool(v)
    def s(s):
        n = s.i(); v = s.b[s.o:s.o+n].decode('utf-8','replace'); s.o += (n+3)&~3; return v
    def pptr(s, af): fid = s.i(); pid = s.q(); return name_of(af, fid, pid)

def unity_event(r, af, label):
    n = r.i()
    print(f"    {label}: {n} call(s)")
    for _ in range(n):
        tgt = r.pptr(af); tname = r.s(); meth = r.s(); mode = r.i()
        oarg = r.pptr(af); oargt = r.s(); ia = r.i(); fa = r.f(); sa = r.s(); ba = r.bo(); cs = r.i()
        arg = {1: '', 2: f'obj={oarg}', 3: f'int={ia}', 4: f'float={fa}', 5: f'str="{sa}"', 6: f'bool={ba}'}.get(mode, f'mode{mode}')
        print(f"       -> {tgt}.{meth}({arg})")

for k, o in objs.items():
    if o.type.name != 'MonoBehaviour' or k[0] != 'level1': continue
    raw = o.get_raw_data(); gp = struct.unpack_from('<q', raw, 4)[0]
    own = gon.get((k[0], gp), ('?', True))
    if own[0] not in owners: continue
    sfid = struct.unpack_from('<i', raw, 16)[0]; sp = struct.unpack_from('<q', raw, 20)[0]
    sc = scripts.get((ext_name(o.assets_file, sfid).lower(), sp), '?')
    r = R(raw, 28); r.s()
    af = o.assets_file
    print(f"== {sc} on '{own[0]}'{'' if own[1] else ' [OFF]'}")
    try:
        if sc == 'CheckForItem':
            print("    ItemID:", r.s()); unity_event(r, af, 'Success'); unity_event(r, af, 'Failed')
        elif sc == 'PurifyingWell':
            for lab in ('pollutedObjects', 'Infested', 'Purified'):
                n = r.i(); print(f"    {lab}: {[r.pptr(af) for _ in range(n)]}")
        elif sc in ('CheckJournalEntry',):
            ci = r.i(); unity_event(r, af, f'checkedAction (CheckIndex={ci})'); print("    continuous:", r.bo())
            n = r.i(); print("    entries:", [(r.s(), r.i()) for _ in range(n)])
        elif sc == 'CheckIfDead':
            n = r.i(); print("    names:", [r.pptr(af) for _ in range(n)]); n = r.i(); [r.s() for _ in range(n)]; unity_event(r, af, 'checkedAction')
        elif sc in ('AddToJournal',):
            ai = r.i(); n = r.i(); print("    AddIndex", ai, "entries:", [(r.s(), r.i()) for _ in range(n)])
        elif sc == 'CollisionTrigger':
            unity_event(r, af, 'OnPlayerEnter'); unity_event(r, af, 'OnPlayerExit'); unity_event(r, af, 'OnPlayerStay')
        elif sc == 'InteractEvent':
            print("    raw strings")
    except Exception as e:
        print("    parse error", e)
