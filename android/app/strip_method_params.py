import os, struct, sys

def parse_class(data):
    pos = 0
    def u1():
        nonlocal pos; v=data[pos]; pos+=1; return v
    def u2():
        nonlocal pos; v=struct.unpack_from('>H',data,pos)[0]; pos+=2; return v
    def u4():
        nonlocal pos; v=struct.unpack_from('>I',data,pos)[0]; pos+=4; return v
    if data[:4] != b'\xca\xfe\xba\xbe': raise ValueError('bad magic')
    pos = 8
    cp_count = u2()
    cp = [None]*cp_count
    i = 1
    while i < cp_count:
        tag = u1()
        if tag == 1:
            l = u2(); cp[i] = data[pos:pos+l].decode('utf-8','replace'); pos += l
        elif tag in (3,4): pos += 4
        elif tag in (5,6): pos += 8; i += 1
        elif tag in (7,8,16,19,20): pos += 2
        elif tag in (9,10,11,12,17,18): pos += 4
        elif tag == 15: pos += 3
        else: raise ValueError('tag %d' % tag)
        i += 1
    def attrs(remove_names):
        nonlocal pos
        cnt = u2(); out = bytearray()
        for _ in range(cnt):
            name_idx = u2(); l = u4(); raw = data[pos:pos+l]; pos += l
            name = cp[name_idx] if name_idx < len(cp) else ''
            if name not in remove_names:
                out += struct.pack('>HI', name_idx, l) + raw
        return struct.pack('>H', cnt - sum(1 for _ in [])) if False else None
    # We'll rebuild with explicit attribute lists
    prefix_end_start = 8
    pos_after_cp = pos
    access = u2(); this = u2(); sup = u2()
    icount = u2(); interfaces = data[pos:pos+2*icount]; pos += 2*icount
    def read_attrs():
        nonlocal pos
        cnt = u2(); lst = []
        for _ in range(cnt):
            name_idx = u2(); l = u4(); raw = data[pos:pos+l]; pos += l
            lst.append((name_idx, raw))
        return lst
    fcount = u2(); fields = []
    for _ in range(fcount):
        head = data[pos:pos+6]; pos += 6
        fields.append((head, read_attrs()))
    mcount = u2(); methods = []
    for _ in range(mcount):
        head = data[pos:pos+6]; pos += 6
        methods.append((head, read_attrs()))
    cattrs = read_attrs()
    out = bytearray(data[:pos_after_cp])
    out += struct.pack('>HHH', access, this, sup)
    out += struct.pack('>H', icount) + interfaces
    out += struct.pack('>H', len(fields))
    for head, al in fields:
        out += head + write_attrs(cp, al, {'MethodParameters'})
    out += struct.pack('>H', len(methods))
    for head, al in methods:
        out += head + write_attrs(cp, al, {'MethodParameters'})
    out += write_attrs(cp, cattrs, {'MethodParameters'})
    return bytes(out)

def write_attrs(cp, al, remove):
    kept = []
    for name_idx, raw in al:
        name = cp[name_idx] if name_idx < len(cp) else ''
        if name in remove: continue
        kept.append((name_idx, raw))
    b = struct.pack('>H', len(kept))
    for name_idx, raw in kept:
        b += struct.pack('>HI', name_idx, len(raw)) + raw
    return b

root = sys.argv[1]
for dp, dn, fn in os.walk(root):
    for f in fn:
        if f.endswith('.class'):
            p = os.path.join(dp, f)
            d = open(p,'rb').read()
            nd = parse_class(d)
            open(p,'wb').write(nd)
print('stripped')
