from PIL import Image
import os, collections, struct
b = "."
for n in ["icon.png","wordmark.png"]:
    p = os.path.join(b,n)
    im = Image.open(p).convert("RGBA")
    w,h = im.size
    px = im.load()
    print("==", n, im.size)
    # alpha histogram summary
    hist = im.getchannel("A").histogram()
    nz = [(i,c) for i,c in enumerate(hist) if c]
    print("alpha levels:", nz[:6], "...", nz[-6:], "total nonzero levels", len(nz))
    print("bbox alpha>0:", im.getchannel("A").getbbox())
    # rows/cols with non-transparent
    def rowspan(y):
        xs=[x for x in range(w) if px[x,y][3]>0]
        return (min(xs),max(xs),len(xs)) if xs else None
    def colspan(x):
        ys=[y for y in range(h) if px[x,y][3]>0]
        return (min(ys),max(ys),len(ys)) if ys else None
    # corners non-transparent count
    for name, box in [("TL",(0,0,160,160)),("TR",(w-160,0,w,160)),("BL",(0,h-160,160,h)),("BR",(w-160,h-160,w,h))]:
        c=0; colors=collections.Counter()
        for y in range(box[1],box[3]):
            for x in range(box[0],box[2]):
                r,g,bl,a=px[x,y]
                if a>0:
                    c+=1; colors[(r//32*32,g//32*32,bl//32*32,a//32*32)]+=1
        print(name,"nonzero_alpha",c,"top",colors.most_common(3))
    # PNG text chunks
    with open(p,"rb") as f:
        data=f.read()
    pos=8; chunks=[]
    while pos < len(data):
        ln=struct.unpack(">I",data[pos:pos+4])[0]; typ=data[pos+4:pos+8].decode("latin1"); 
        if typ in ("tEXt","iTXt","zTXt","eXIf","caBX","IDAT","iCCP"):
            if typ!="IDAT": chunks.append((typ,data[pos+8:pos+8+min(ln,200)]))
        pos += 12+ln
    print("text chunks:", [(t, d[:120]) for t,d in chunks if t!="IDAT"][:10])
