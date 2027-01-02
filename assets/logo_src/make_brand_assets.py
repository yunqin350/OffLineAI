from PIL import Image
import os, struct, base64, json

ROOT = "."
SRC = os.path.join(ROOT, "logo_src")
OUT = ROOT

def strip_metadata(src_path, dst_path, clear_stray=False):
    im = Image.open(src_path).convert("RGBA")
    w, h = im.size
    if clear_stray:
        # Remove the stray low-alpha pixel at the extreme bottom-right corner.
        clean = Image.new("RGBA", im.size, (0, 0, 0, 0))
        clean.paste(im.crop((0, 0, w - 1, h - 1)), (0, 0))
        im = clean
    else:
        # Deep copy without inherited PNG text metadata.
        im2 = Image.new("RGBA", im.size, (0, 0, 0, 0))
        im2.paste(im, (0, 0))
        im = im2
    im.info = {}
    im.save(dst_path, "PNG", optimize=True, compress_level=9)
    return im

def check_chunks(path):
    with open(path, "rb") as f:
        data = f.read()
    pos = 8
    bad = []
    while pos < len(data):
        ln = struct.unpack(">I", data[pos:pos+4])[0]
        typ = data[pos+4:pos+8].decode("latin1")
        if typ in ("tEXt", "iTXt", "zTXt", "eXIf"):
            bad.append(typ)
        pos += 12 + ln
    return bad

icon = strip_metadata(os.path.join(SRC, "icon.png"), os.path.join(SRC, "icon_clean.png"), clear_stray=True)
word = strip_metadata(os.path.join(SRC, "wordmark.png"), os.path.join(SRC, "wordmark_clean.png"), clear_stray=False)

# Crop to visible artwork with a tiny uniform transparent padding.
def crop_pad(im, pad=6):
    bbox = im.getchannel("A").getbbox()
    l, t, r, b = bbox
    l = max(0, l - pad); t = max(0, t - pad)
    r = min(im.width, r + pad); b = min(im.height, b + pad)
    return im.crop((l, t, r, b)), bbox

icon_mark, icon_bbox = crop_pad(icon, 0)
word_mark, word_bbox = crop_pad(word, 16)
icon_mark.save(os.path.join(OUT, "brand_icon_mark.png"), "PNG", optimize=True)
word_mark.save(os.path.join(OUT, "brand_wordmark_mark.png"), "PNG", optimize=True)

# Web assets
icon_128 = icon_mark.resize((128, 128), Image.LANCZOS)
icon_128.save(os.path.join(OUT, "brand_icon_128.png"), "PNG", optimize=True)
favicon_64 = icon_mark.resize((64, 64), Image.LANCZOS)
favicon_64.save(os.path.join(OUT, "brand_favicon_64.png"), "PNG", optimize=True)
word_h = 120
word_w = round(word_mark.width * word_h / word_mark.height)
word_web = word_mark.resize((word_w, word_h), Image.LANCZOS)
word_web.save(os.path.join(OUT, "brand_wordmark_web.png"), "PNG", optimize=True)

# ICO with independently resampled PNG frames (16..256)
sizes = [16, 24, 32, 48, 64, 128, 256]
frames = []
for s in sizes:
    frame = icon_mark.resize((s, s), Image.LANCZOS)
    tmp = os.path.join(OUT, "logo_src", f"_ico_{s}.png")
    frame.save(tmp, "PNG", optimize=True)
    with open(tmp, "rb") as f:
        frames.append((s, f.read()))
    os.remove(tmp)

ico_path = os.path.join(OUT, "app.ico")
with open(ico_path, "wb") as f:
    f.write(struct.pack("<HHH", 0, 1, len(frames)))
    offset = 6 + 16 * len(frames)
    for s, data in frames:
        f.write(struct.pack("<BBBBHHII", 0 if s >= 256 else s, 0 if s >= 256 else s, 0, 0, 1, 32, len(data), offset))
        offset += len(data)
    for s, data in frames:
        f.write(data)

# Preview sheet
pv = Image.new("RGB", (460, 190), (245, 245, 244))
positions = [(24, 28, 128), (186, 60, 64), (272, 76, 32), (322, 84, 16)]
for x, y, s in positions:
    glyph = icon_mark.resize((s, s), Image.LANCZOS)
    pv.paste(glyph, (x, y), glyph)
# Show the wordmark in the preview as well.
wm = word_web.resize((180, round(word_web.height * 180 / word_web.width)), Image.LANCZOS)
pv.paste(wm, (24, 154), wm) if False else None
pv.save(os.path.join(OUT, "icon_preview.png"), "PNG", optimize=True)

b64 = {}
for name, fn in [("icon128", "brand_icon_128.png"), ("favicon64", "brand_favicon_64.png"), ("wordmark", "brand_wordmark_web.png")]:
    with open(os.path.join(OUT, fn), "rb") as f:
        b64[name] = base64.b64encode(f.read()).decode("ascii")
with open(os.path.join(OUT, "brand_base64.json"), "w", encoding="utf-8") as f:
    json.dump(b64, f, ensure_ascii=False)

print("icon_size", icon.size, "bbox", icon_bbox, "mark", icon_mark.size)
print("word_size", word.size, "bbox", word_bbox, "mark", word_mark.size, "web", word_web.size)
print("chunks icon_clean", check_chunks(os.path.join(SRC, "icon_clean.png")), "wordmark_clean", check_chunks(os.path.join(SRC, "wordmark_clean.png")))
for fn in ["icon_clean.png", "wordmark_clean.png", "brand_icon_128.png", "brand_wordmark_web.png", "brand_favicon_64.png", "app.ico", "icon_preview.png"]:
    path = os.path.join(SRC if fn.endswith("_clean.png") else OUT, fn)
    print(fn, os.path.getsize(path))
print("b64 lens", {k: len(v) for k, v in b64.items()})
