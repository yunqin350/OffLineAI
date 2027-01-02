from PIL import Image
import collections
p = "."
im = Image.open(p).convert("RGBA")
w,h = im.size
px = im.load()
# Coordinates of alpha>0 pixels beyond thresholds
for th in [1, 8, 32, 128]:
    xs=[]; ys=[]
    for y in range(h):
        for x in range(w):
            if px[x,y][3] >= th:
                xs.append(x); ys.append(y)
    print("alpha>=", th, "bbox", (min(xs),min(ys),max(xs),max(ys)), "count", len(xs))
# inspect far bottom-right region
pts=[]
for y in range(1380, h):
    for x in range(1380, w):
        a=px[x,y][3]
        if a>0: pts.append((x,y,px[x,y]))
print("BR>1380 pts:", len(pts), pts[:30])
# histogram of alpha in bottom strip y>1400 and right strip x>1400
for desc, cond in [("y>1400",lambda x,y:y>1400),("x>1400",lambda x,y:x>1400),("y>1420 or x>1420",lambda x,y:y>1420 or x>1420)]:
    c=collections.Counter()
    for y in range(h):
        for x in range(w):
            if cond(x,y):
                a=px[x,y][3]
                if a>0: c[a]+=1
    print(desc, sum(c.values()), c.most_common(6))
# row spans in bottom
for y in [1400,1450,1500,1530,1535]:
    xs=[x for x in range(w) if px[x,y][3]>0]
    print("row",y,"span", (min(xs),max(xs),len(xs)) if xs else None)
# non-background bounding box for alpha>=200
