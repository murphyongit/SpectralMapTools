import sys, dnfile

pe = dnfile.dnPE(sys.argv[1])
md = pe.net.mdtables
TD = md.TypeDef.rows
TR = md.TypeRef.rows

PRIM = {0x01:'void',0x02:'bool',0x03:'char',0x04:'sbyte',0x05:'byte',0x06:'short',0x07:'ushort',
        0x08:'int',0x09:'uint',0x0a:'long',0x0b:'ulong',0x0c:'float',0x0d:'double',0x0e:'string',
        0x18:'IntPtr',0x19:'UIntPtr',0x1c:'object',0x16:'TypedRef'}

def blob(b):
    if b is None: return b''
    v = getattr(b, 'value', None)
    if v is None: v = getattr(b, 'raw_data', b'')
    return bytes(v or b'')

def ru(b, i):
    x = b[i]
    if x & 0x80 == 0: return x, i+1
    if x & 0xC0 == 0x80: return ((x&0x3f)<<8)|b[i+1], i+2
    return ((x&0x1f)<<24)|(b[i+1]<<16)|(b[i+2]<<8)|b[i+3], i+4

def tname_coded(v):
    tag, idx = v & 3, v >> 2
    try:
        if tag == 0: r = TD[idx-1]; return (str(r.TypeNamespace)+'.' if str(r.TypeNamespace) else '')+str(r.TypeName)
        if tag == 1: r = TR[idx-1]; return str(r.TypeName)
        if tag == 2: return f'spec{idx}'
    except Exception: pass
    return '?'

def rtype(b, i):
    t = b[i]; i += 1
    if t in PRIM: return PRIM[t], i
    if t in (0x11, 0x12):
        v, i = ru(b, i); return tname_coded(v), i
    if t == 0x1d:
        s, i = rtype(b, i); return s+'[]', i
    if t == 0x0f:
        s, i = rtype(b, i); return s+'*', i
    if t == 0x10:
        s, i = rtype(b, i); return 'ref '+s, i
    if t == 0x15:
        g, i = rtype(b, i); n, i = ru(b, i); args = []
        for _ in range(n):
            a, i = rtype(b, i); args.append(a)
        return f"{g}<{','.join(args)}>", i
    if t in (0x13, 0x1e):
        n, i = ru(b, i); return ('!' if t == 0x13 else '!!')+str(n), i
    if t == 0x14:
        s, i = rtype(b, i); rank, i = ru(b, i)
        nb, i = ru(b, i)
        for _ in range(nb): _, i = ru(b, i)
        nl, i = ru(b, i)
        for _ in range(nl): _, i = ru(b, i)
        return s+'['+','*(rank-1)+']', i
    if t in (0x1f, 0x20):
        _, i = ru(b, i); return rtype(b, i)
    if t == 0x45:
        return rtype(b, i)
    return f'?{t:x}', i

def fsig(b):
    b = blob(b)
    try: return rtype(b, 1)[0]
    except Exception: return '??'

def msig(b):
    b = blob(b)
    try:
        i = 0; cc = b[i]; i += 1
        if cc & 0x10: _, i = ru(b, i)
        n, i = ru(b, i)
        ret, i = rtype(b, i)
        ps = []
        for _ in range(n):
            p, i = rtype(b, i); ps.append(p)
        return ret, ps
    except Exception: return '??', []

out = []
for t in TD:
    ns = str(t.TypeNamespace or '')
    base = ''
    try:
        e = t.Extends
        if e and e.row is not None: base = str(getattr(e.row, 'TypeName', '') or '')
    except Exception: pass
    out.append(f"TYPE {ns+'.' if ns else ''}{t.TypeName} : {base}")
    for f in (t.FieldList or []):
        r = f.row
        st = ' static' if r.Flags.fdStatic else ''
        out.append(f"  F {fsig(r.Signature)} {r.Name}{st}")
    for m in (t.MethodList or []):
        r = m.row
        ret, ps = msig(r.Signature)
        out.append(f"  M {ret} {r.Name}({', '.join(ps)})  rva={r.Rva:x}")
print("\n".join(out))
