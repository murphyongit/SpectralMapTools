"""Minimal Unity MonoBehaviour deserializer driven by Assembly-CSharp metadata (no typetrees needed).
Handles: primitives, enums, string, Vector2/3/4, Quaternion, Color, Rect, Bounds, LayerMask, AnimationCurve,
PPtr to UnityEngine.Object types, arrays/List<T>, [Serializable] classes/structs from Assembly-CSharp,
UnityEvent, FMOD EventReference / GUID. Unknown external value types raise so you notice."""
import struct, dnfile

ELEM = {0x02: 'bool', 0x03: 'char', 0x04: 'sbyte', 0x05: 'byte', 0x06: 'short', 0x07: 'ushort', 0x08: 'int', 0x09: 'uint',
        0x0a: 'long', 0x0b: 'ulong', 0x0c: 'float', 0x0d: 'double', 0x0e: 'string', 0x1c: 'object'}

UNITY_OBJECTS = set("""Object Component Behaviour MonoBehaviour ScriptableObject Transform RectTransform GameObject Rigidbody Rigidbody2D
Collider BoxCollider SphereCollider CapsuleCollider MeshCollider CharacterController Camera Animator Animation Material Mesh MeshFilter
MeshRenderer SkinnedMeshRenderer Renderer LineRenderer TrailRenderer SpriteRenderer AudioSource AudioClip ParticleSystem Light Sprite
Texture Texture2D RenderTexture Shader Font TextAsset AnimationClip RuntimeAnimatorController Canvas CanvasGroup Terrain
NavMeshAgent VideoPlayer VideoClip PhysicsMaterial StudioEventEmitter Image RawImage Text Slider Scrollbar Graphic GridLayoutGroup
EventSystem TMP_Text TextMeshPro TextMeshProUGUI TMP_InputField TMP_Dropdown TMP_FontAsset Volume VolumeProfile ReflectionProbe
LODGroup Joint HingeJoint SpringJoint ConfigurableJoint Cubemap PlayableDirector TimelineAsset AudioMixer AudioMixerGroup""".split())

class Meta:
    def __init__(self, path):
        self.pe = dnfile.dnPE(path); md = self.pe.net.mdtables; self.md = md
        self.types = {}  # full name -> row
        self.rows = md.TypeDef.rows
        for t in self.rows:
            self.types[self.full(t)] = t
        # SerializeField / Serializable attribute detection
        self.ser_fields = set(); self.serializable_types = set()
        for ca in (md.CustomAttribute.rows if md.CustomAttribute else []):
            try:
                ctor = ca.Type.row
                cls = ctor.Class.row if hasattr(ctor, 'Class') else None
                cname = str(cls.TypeName) if cls is not None and hasattr(cls, 'TypeName') else ''
            except Exception:
                continue
            par = ca.Parent
            tbl = type(par.row).__name__
            if cname == 'SerializeField' and 'Field' in tbl:
                self.ser_fields.add(par.row_index)
            if cname == 'SerializableAttribute' and 'TypeDef' in tbl:
                self.serializable_types.add(par.row_index)
        self.field_index = {}
        for t in self.rows:
            for f in (t.FieldList or []):
                self.field_index[id(f.row)] = f.row_index

    def full(self, t):
        ns = str(t.TypeNamespace or '')
        return (ns + '.' if ns else '') + str(t.TypeName)

    def base_name(self, t):
        try:
            e = t.Extends
            if e and e.row is not None: return str(getattr(e.row, 'TypeName', '') or ''), e.row
        except Exception: pass
        return '', None

    def is_enum(self, t): return self.base_name(t)[0] == 'Enum'
    def is_struct(self, t): return self.base_name(t)[0] == 'ValueType'

    def is_unity_object(self, t):
        seen = 0
        while t is not None and seen < 20:
            seen += 1
            bn, brow = self.base_name(t)
            if bn in UNITY_OBJECTS: return True
            if brow is not None and hasattr(brow, 'FieldList'): t = brow  # TypeDef
            else: return False
        return False

    def type_index(self, t):
        return self.rows.index(t) + 1

def ru(b, i):
    x = b[i]
    if x & 0x80 == 0: return x, i + 1
    if x & 0xC0 == 0x80: return ((x & 0x3f) << 8) | b[i + 1], i + 2
    return ((x & 0x1f) << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3], i + 4

class Sig:
    """parsed type: kind in prim/class/valuetype/array/generic/var"""
    def __init__(s, kind, name=None, row=None, elem=None, args=None): s.kind, s.name, s.row, s.elem, s.args = kind, name, row, elem, args
    def __repr__(s): return f"{s.kind}:{s.name}" + (f"[{s.elem}]" if s.elem else "") + (f"<{s.args}>" if s.args else "")

class Reader:
    def __init__(s, b, o=0): s.b, s.o = b, o
    def align(s): s.o = (s.o + 3) & ~3
    def i32(s): v = struct.unpack_from('<i', s.b, s.o)[0]; s.o += 4; return v
    def u32(s): v = struct.unpack_from('<I', s.b, s.o)[0]; s.o += 4; return v
    def i64(s): v = struct.unpack_from('<q', s.b, s.o)[0]; s.o += 8; return v
    def f32(s): v = struct.unpack_from('<f', s.b, s.o)[0]; s.o += 4; return v
    def f64(s): v = struct.unpack_from('<d', s.b, s.o)[0]; s.o += 8; return v
    def u8(s): v = s.b[s.o]; s.o += 1; return v
    def str_(s): n = s.i32(); v = s.b[s.o:s.o + n].decode('utf-8', 'replace'); s.o += n; s.align(); return v
    def pptr(s): return (s.i32(), s.i64())

class Parser:
    def __init__(s, meta): s.m = meta

    def coded_typeref(s, v):
        tag, idx = v & 3, v >> 2
        md = s.m.md
        if tag == 0: r = md.TypeDef.rows[idx - 1]; return s.m.full(r), r
        if tag == 1: r = md.TypeRef.rows[idx - 1]; ns = str(r.TypeNamespace or ''); return (ns + '.' if ns else '') + str(r.TypeName), None
        if tag == 2: return 'typespec', None
        return '?', None

    def read_sig(s, b, i):
        t = b[i]; i += 1
        if t in ELEM: return Sig('prim', ELEM[t]), i
        if t in (0x11, 0x12):
            v, i = ru(b, i); n, row = s.coded_typeref(v)
            return Sig('valuetype' if t == 0x11 else 'class', n, row), i
        if t == 0x1d:
            e, i = s.read_sig(b, i); return Sig('array', elem=e), i
        if t == 0x15:
            g, i = s.read_sig(b, i); n, i = ru(b, i); args = []
            for _ in range(n):
                a, i = s.read_sig(b, i); args.append(a)
            return Sig('generic', g.name, g.row, args=args), i
        if t in (0x13, 0x1e):
            n, i = ru(b, i); return Sig('var', str(n)), i
        if t == 0x0f or t == 0x10:
            e, i = s.read_sig(b, i); return Sig('ptr', elem=e), i
        if t in (0x18, 0x19): return Sig('prim', 'IntPtr'), i
        if t in (0x1f, 0x20):
            _, i = ru(b, i); return s.read_sig(b, i)
        return Sig('unknown', hex(t)), i

    def fields_of(s, row):
        """serialized fields of a TypeDef incl. Assembly-CSharp base classes, base first"""
        chain = []
        t = row
        while t is not None:
            chain.append(t)
            bn, brow = s.m.base_name(t)
            t = brow if (brow is not None and hasattr(brow, 'FieldList')) else None
        out = []
        for t in reversed(chain):
            for f in (t.FieldList or []):
                r = f.row; fl = r.Flags
                if fl.fdStatic or fl.fdLiteral or fl.fdNotSerialized or fl.fdInitOnly: continue
                if not (fl.fdPublic or f.row_index in s.m.ser_fields): continue
                b = bytes(getattr(r.Signature, 'value', None) or getattr(r.Signature, 'raw_data', b''))
                sig, _ = s.read_sig(b, 1)
                out.append((str(r.Name), sig))
        return out

    def serializable_sig(s, sig, depth=0):
        if sig.kind == 'prim': return sig.name not in ('object', 'IntPtr')
        if sig.kind == 'array': return s.serializable_elem(sig.elem)
        if sig.kind == 'generic':
            if sig.name in ('System.Collections.Generic.List`1',): return s.serializable_elem(sig.args[0])
            if sig.name == 'UnityEngine.Events.UnityEvent`1': return True
            return False
        if sig.kind in ('class', 'valuetype'): return s.serializable_named(sig, depth)
        return False

    def serializable_elem(s, e):
        if e.kind in ('array', 'generic'): return False  # nested collections not serialized
        return s.serializable_sig(e)

    BUILTIN_VALUES = {'UnityEngine.Vector2', 'UnityEngine.Vector3', 'UnityEngine.Vector4', 'UnityEngine.Quaternion', 'UnityEngine.Color',
                      'UnityEngine.Color32', 'UnityEngine.Rect', 'UnityEngine.Bounds', 'UnityEngine.LayerMask', 'UnityEngine.Vector2Int',
                      'UnityEngine.Vector3Int', 'UnityEngine.AnimationCurve', 'UnityEngine.Events.UnityEvent', 'FMODUnity.EventReference',
                      'FMOD.GUID', 'UnityEngine.Gradient', 'UnityEngine.Matrix4x4'}

    def serializable_named(s, sig, depth=0):
        n = sig.name
        if n in s.BUILTIN_VALUES: return True
        if n.split('.')[-1] in UNITY_OBJECTS: return True
        row = sig.row
        if row is not None:
            if s.m.is_unity_object(row): return True
            if s.m.is_enum(row): return True
            if s.m.type_index(row) in s.m.serializable_types: return depth < 7
            return False
        return False  # other external types (Coroutine, RaycastHit, NavMeshPath...) are not serialized

    def read_value(s, r, sig, depth=0):
        if sig.kind == 'prim':
            n = sig.name
            if n == 'bool': v = bool(r.u8()); r.align(); return v
            if n in ('byte', 'sbyte'): v = r.u8(); r.align(); return v
            if n in ('short', 'ushort', 'char'): v = struct.unpack_from('<h', r.b, r.o)[0]; r.o += 2; r.align(); return v
            if n in ('int', 'uint'): return r.i32()
            if n in ('long', 'ulong'): return r.i64()
            if n == 'float': return r.f32()
            if n == 'double': return r.f64()
            if n == 'string': return r.str_()
        if sig.kind == 'array' or (sig.kind == 'generic' and sig.name == 'System.Collections.Generic.List`1'):
            e = sig.elem if sig.kind == 'array' else sig.args[0]
            n = r.i32()
            if n < 0 or n > 100000: raise ValueError(f'bad array len {n}')
            out = [s.read_value(r, e, depth + 1) for _ in range(n)]
            r.align(); return out
        if sig.kind == 'generic' and sig.name == 'UnityEngine.Events.UnityEvent`1':
            return s.read_unityevent(r)
        n = sig.name
        if n == 'UnityEngine.Vector2': return (r.f32(), r.f32())
        if n == 'UnityEngine.Vector3': return (r.f32(), r.f32(), r.f32())
        if n in ('UnityEngine.Vector4', 'UnityEngine.Quaternion', 'UnityEngine.Color', 'UnityEngine.Rect'): return tuple(r.f32() for _ in range(4))
        if n == 'UnityEngine.Color32': v = tuple(r.b[r.o:r.o + 4]); r.o += 4; return v
        if n == 'UnityEngine.Bounds': return tuple(r.f32() for _ in range(6))
        if n == 'UnityEngine.LayerMask': return r.u32()
        if n == 'UnityEngine.Vector2Int': return (r.i32(), r.i32())
        if n == 'UnityEngine.Vector3Int': return (r.i32(), r.i32(), r.i32())
        if n == 'UnityEngine.Matrix4x4': return tuple(r.f32() for _ in range(16))
        if n == 'UnityEngine.AnimationCurve':
            k = r.i32(); keys = []
            for _ in range(k): keys.append(tuple(r.f32() for _ in range(4)) + (r.i32(), r.f32(), r.f32()))
            r.i32(); r.i32(); r.i32()
            return [(round(a[0], 3), round(a[1], 3)) for a in keys]
        if n == 'UnityEngine.Gradient':
            r.o += 16 * 8 + 2 * 8 + 2 * 8 + 4; r.align(); return 'gradient'
        if n == 'UnityEngine.Events.UnityEvent': return s.read_unityevent(r)
        if n == 'FMODUnity.EventReference' or n == 'FMOD.GUID': return tuple(r.i32() for _ in range(4))
        if n.split('.')[-1] in UNITY_OBJECTS or (sig.row is not None and s.m.is_unity_object(sig.row)): return ('pptr',) + r.pptr()
        row = sig.row
        if row is not None and s.m.is_enum(row): return r.i32()
        if row is not None:
            out = {}
            for fn, fs in s.fields_of(row):
                if not s.serializable_sig(fs, depth + 1): continue
                out[fn] = s.read_value(r, fs, depth + 1)
            return out
        raise ValueError(f'unsupported type {sig}')

    def read_unityevent(s, r):
        calls = []
        for _ in range(r.i32()):
            tgt = r.pptr(); tname = r.str_(); meth = r.str_(); mode = r.i32()
            oarg = r.pptr(); oargt = r.str_(); ia = r.i32(); fa = r.f32(); sa = r.str_(); ba = bool(r.u8()); r.align(); cs = r.i32()
            calls.append(dict(target=tgt, method=meth, mode=mode, obj=oarg, int=ia, float=fa, str=sa, bool=ba))
        return calls

    def parse_mb(s, raw, class_full_name):
        row = s.m.types[class_full_name]
        r = Reader(raw, 28)
        r.str_()  # m_Name
        out = {}
        for fn, fs in s.fields_of(row):
            if not s.serializable_sig(fs): continue
            try:
                out[fn] = s.read_value(r, fs)
            except Exception as e:
                out['__error__'] = f'{fn}: {e}'; break
        out['__end__'] = (r.o, len(raw))
        return out
