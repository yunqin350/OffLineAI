from PIL import Image
import os, math
b = "."
p = os.path.join(b, "android_project")
src = Image.open(os.path.join(b, "brand_icon_mark.png")).convert("RGB")
w,h = src.size; px = src.load()
mask = Image.new("L",(w,h),0); mp = mask.load()
minx,miny,maxx,maxy = w,h,0,0
cx, cy = w/2, h/2
R = w*0.37
for y in range(h):
    for x in range(w):
        dx=x-cx; dy=y-cy
        if dx*dx+dy*dy > R*R: continue
        r,g,bl = px[x,y]; v = max(r,g,bl)
        if v > 150:
            a = int(max(0, min(255, (v-150)*255/90)))
            if a > 20:
                mp[x,y] = a
                if x<minx: minx=x
                if x>maxx: maxx=x
                if y<miny: miny=y
                if y>maxy: maxy=y
print("glyph bbox", minx,miny,maxx,maxy)
glyph = mask.crop((minx,miny,maxx+1,maxy+1))
T=432; box=int(T*0.56)
ratio=min(box/glyph.width, box/glyph.height)
glyph=glyph.resize((max(1,int(glyph.width*ratio)), max(1,int(glyph.height*ratio))), Image.LANCZOS)
# adaptive foreground transparent
fg=Image.new("RGBA",(T,T),(0,0,0,0))
white=Image.new("RGBA",glyph.size,(255,255,255,255)); white.putalpha(glyph)
fg.paste(white, ((T-glyph.width)//2,(T-glyph.height)//2), white)
for d,s in {"mdpi":108,"hdpi":162,"xhdpi":216,"xxhdpi":324,"xxxhdpi":432}.items():
    fg.resize((s,s), Image.LANCZOS).save(os.path.join(p,"res","mipmap-"+d,"ic_launcher_fore.png"))
# legacy / full icon: dark squircle-ish background + glyph
bg=Image.new("RGBA",(T,T),(17,17,17,255))
bg.paste(white, ((T-glyph.width)//2,(T-glyph.height)//2), white)
for d,s in {"mdpi":48,"hdpi":72,"xhdpi":96,"xxhdpi":144,"xxxhdpi":192}.items():
    bg.resize((s,s), Image.LANCZOS).save(os.path.join(p,"res","mipmap-"+d,"ic_launcher.png"))
# splash logo: original rounded brand icon on white
orig = Image.open(os.path.join(b,"brand_icon_128.png")).convert("RGBA")
orig.resize((200,200), Image.LANCZOS).save(os.path.join(p,"res","drawable-nodpi","splash_logo.png"))
print("icons ok", glyph.size)
