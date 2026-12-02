import sys, dnfile
from dncil.cil.body import CilMethodBody
from dncil.cil.body.reader import CilMethodBodyReaderBase
from dncil.clr.token import Token, StringToken, InvalidToken
from dncil.cil.error import MethodBodyFormatError

pe = dnfile.dnPE(sys.argv[1])
md = pe.net.mdtables

class R(CilMethodBodyReaderBase):
    def __init__(self, rva):
        self.off = pe.get_offset_from_rva(rva)
    def read(self, n):
        d = pe.get_data(pe.get_rva_from_offset(self.off), n); self.off += n; return d
    def tell(self): return self.off
    def seek(self, o): self.off = o; return o

def tdname(r):
    ns = str(r.TypeNamespace or '')
    return (ns + '.' if ns else '') + str(r.TypeName)

def parent_name(p):
    try:
        r = p.row
        if hasattr(r, 'TypeName'): return str(r.TypeName)
        return '?'
    except Exception: return '?'

def resolve(tok):
    if isinstance(tok, StringToken):
        try: return repr(pe.net.user_strings.get(tok.rid).value)
        except Exception: return 'str?'
    if not isinstance(tok, Token): return str(tok)
    t, rid = tok.table, tok.rid
    try:
        if t == 0x06:
            m = md.MethodDef.rows[rid-1]
            for td in md.TypeDef.rows:
                for x in (td.MethodList or []):
                    if x.row_index == rid: return tdname(td) + '::' + str(m.Name)
            return str(m.Name)
        if t == 0x04:
            f = md.Field.rows[rid-1]
            for td in md.TypeDef.rows:
                for x in (td.FieldList or []):
                    if x.row_index == rid: return tdname(td) + '::' + str(f.Name)
            return str(f.Name)
        if t == 0x0a:
            m = md.MemberRef.rows[rid-1]
            return parent_name(m.Class) + '::' + str(m.Name)
        if t == 0x02: return tdname(md.TypeDef.rows[rid-1])
        if t == 0x01: return str(md.TypeRef.rows[rid-1].TypeName)
        if t == 0x2b:
            ms = md.MethodSpec.rows[rid-1]
            mm = ms.Method.row
            return 'spec:' + str(mm.Name)
        if t == 0x1b: return f'typespec{rid}'
    except Exception as e:
        return f'tok{t:x}:{rid}'
    return f'tok{t:x}:{rid}'

want = sys.argv[2:]
for td in md.TypeDef.rows:
    tn = tdname(td)
    for x in (td.MethodList or []):
        m = x.row
        full = tn + '::' + str(m.Name)
        if not any(full == w or (w.endswith('::*') and tn == w[:-3]) for w in want): continue
        print(f'==== {full}')
        if not m.Rva: print('  (no body)'); continue
        try:
            body = CilMethodBody(R(m.Rva))
        except MethodBodyFormatError as e:
            print('  err', e); continue
        for ins in body.instructions:
            op = ins.operand
            s = ''
            if isinstance(op, (Token, StringToken)): s = resolve(op)
            elif op is not None: s = str(op)
            print(f'  {ins.offset:04x} {ins.opcode.name} {s}')
