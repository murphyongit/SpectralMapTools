import sys, os, struct, UnityPy
from collections import Counter

d = sys.argv[1]
env = UnityPy.Environment()
files = ["globalgamemanagers", "globalgamemanagers.assets", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "level1", "level2"]
for f in files:
    p = os.path.join(d, f)
    if os.path.exists(p):
        env.load_file(p)

# map (filename_lower, pathid) -> classname for MonoScripts
scripts = {}
for obj in env.objects:
    if obj.type.name == "MonoScript":
        try:
            s = obj.read()
            scripts[(obj.assets_file.name.lower(), obj.path_id)] = (getattr(s, 'm_Namespace', ''), s.m_ClassName)
        except Exception as e:
            pass
print("monoscripts:", len(scripts))

def resolve(af, fileid, pid):
    if fileid == 0:
        name = af.name
    else:
        ext = af.externals[fileid - 1]
        name = os.path.basename(ext.path)
    return scripts.get((name.lower(), pid))

want = set(sys.argv[2:]) or {"PaniniProjection", "LensDistortion", "Volume", "VolumeProfile", "UniversalAdditionalCameraData",
        "FullScreenPassRendererFeature", "UniversalRendererData", "UniversalRenderPipelineAsset", "ChromaticAberration"}
cnt = Counter()
for obj in env.objects:
    if obj.type.name != "MonoBehaviour":
        continue
    raw = obj.get_raw_data()
    if len(raw) < 28: continue
    fid = struct.unpack_from('<i', raw, 16)[0]
    pid = struct.unpack_from('<q', raw, 20)[0]
    r = resolve(obj.assets_file, fid, pid)
    name = r[1] if r else f"?{fid}:{pid}"
    cnt[name] += 1
    if name in want:
        nl = struct.unpack_from('<i', raw, 28)[0]
        oname = raw[32:32+nl].decode('utf-8', 'replace') if 0 <= nl < 200 else ''
        off = 32 + ((nl + 3) & ~3)
        print(f"--- {name} file={obj.assets_file.name} pid={obj.path_id} name={oname!r} len={len(raw)}")
        print("    body:", raw[off:off+160].hex())
print()
print("classes:", cnt.most_common(400))
