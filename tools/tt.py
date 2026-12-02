import sys, os, struct, json, UnityPy
from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
d='assets'
gen = TypeTreeGenerator("6000.3.2f1")
for f in os.listdir('refs'):
    if f.endswith('.dll'):
        try: gen.load_dll(open(os.path.join('refs', f),'rb').read())
        except Exception as e: print('load fail', f, e)
env = UnityPy.Environment(); env.typetree_generator = gen
for f in ["globalgamemanagers","globalgamemanagers.assets","resources.assets","sharedassets0.assets","sharedassets1.assets","level1"]:
    env.load_file(os.path.join(d,f))
want = set(sys.argv[1:])
for o in env.objects:
    if o.type.name!='MonoBehaviour' or o.assets_file.name!='level1': continue
    try:
        sc = o.read(fields=['m_Script']) if False else None
        tree = o.read_typetree()
    except Exception as e:
        continue
    scr = tree.get('m_Script')
    try:
        s = o.assets_file.objects.get(scr['m_PathID']) if scr['m_FileID']==0 else None
    except Exception: s=None
    # resolve class via MonoScript
    try:
        ms = o.read().m_Script.read(); cls = ms.m_ClassName
    except Exception: continue
    if cls in want:
        print('=====', cls, o.path_id)
        print(json.dumps({k: v for k, v in tree.items() if k not in ('m_GameObject','m_Script','m_Name')}, default=str)[:4000])
