import json, os, re, shutil

ROOT = "."
with open(os.path.join(ROOT, "brand_base64.json"), encoding="utf-8") as f:
    B64 = json.load(f)

html_path = os.path.join(ROOT, "index_v3.html")
backup = os.path.join(ROOT, "index_v3_before_brand.html")
if not os.path.exists(backup):
    shutil.copyfile(html_path, backup)
html = open(html_path, encoding="utf-8").read()

def replace_once(text, old, new):
    n = text.count(old)
    if n != 1:
        raise SystemExit(f"expected 1 occurrence, got {n}: {old[:80]!r}")
    return text.replace(old, new)

# Title
html = replace_once(html, "<title>offline ai</title>", "<title>OffLineAI</title>")

# Favicon
favicon_old = re.search(r'<link rel="icon" href="data:image/svg\+xml,[^"]+">', html).group(0)
html = replace_once(html, favicon_old,
    '<link rel="icon" type="image/png" href="data:image/png;base64,' + B64["favicon64"] + '">')

# Brand CSS
css_old = '''  .brand em { font-style: normal; font-weight: 400; color: var(--muted); margin-left: 0.18em; }
  .brand-mark { width: 20px; height: 20px; flex: 0 0 20px; display: block; }
  .brand-mark circle { transition: stroke-width .18s ease; }
  .brand:hover .brand-mark circle { stroke-width: 8; }'''
css_new = '''  .brand-mark { width: 22px; height: 22px; flex: 0 0 22px; display: block; transition: transform .18s ease; }
  .brand-word { height: 18px; width: auto; flex: 0 0 auto; display: block; transition: opacity .18s ease; }
  html[data-theme="dark"] .brand-mark, html[data-theme="dark"] .brand-word { filter: invert(1); }
  .brand:hover .brand-mark { transform: scale(1.06); }
  .brand:hover .brand-word { opacity: .72; }'''
html = replace_once(html, css_old, css_new)

# Brand button
brand_old = '<button class="brand" id="brandBtn" type="button" title="返回对话"><svg class="brand-mark" viewBox="0 0 64 64" aria-hidden="true"><rect width="64" height="64" rx="14" fill="currentColor"/><circle cx="32" cy="32" r="13" fill="none" stroke="var(--bg)" stroke-width="7"/></svg>offline<em>ai</em></button>'
brand_new = ('<button class="brand" id="brandBtn" type="button" title="返回对话" aria-label="OffLineAI">'
             '<img class="brand-mark" src="data:image/png;base64,' + B64["icon128"] + '" alt="" aria-hidden="true">'
             '<img class="brand-word" src="data:image/png;base64,' + B64["wordmark"] + '" alt="OffLineAI"></button>')
html = replace_once(html, brand_old, brand_new)

# Visible brand text (keep literal executable name "offline ai.exe" untouched)
html = replace_once(html, 'placeholder="给 offline ai 发消息，输入 / 使用提示词"', 'placeholder="给 OffLineAI 发消息，输入 / 使用提示词"')
html = replace_once(html, "name: 'offline ai'", "name: 'OffLineAI'")
html = replace_once(html, "m.role === 'user' ? '用户' : 'offline ai'", "m.role === 'user' ? '用户' : 'OffLineAI'")
html = replace_once(html, "请确认 offline ai 正在运行。", "请确认 OffLineAI 正在运行。")

open(html_path, "w", encoding="utf-8", newline="\n").write(html)

# C# display names
for fn in ("Program_new.cs", "ChatForm.cs"):
    p = os.path.join(ROOT, fn)
    b = os.path.join(ROOT, fn.replace(".cs", "_before_brand.cs"))
    if not os.path.exists(b):
        shutil.copyfile(p, b)
    s = open(p, encoding="utf-8").read()
    s = s.replace('"offline ai"', '"OffLineAI"')
    s = s.replace('"offline ai 已经在运行了，请在任务栏或系统托盘中查看。"', '"OffLineAI 已经在运行了，请在任务栏或系统托盘中查看。"')
    open(p, "w", encoding="utf-8", newline="").write(s)

p = os.path.join(ROOT, "Hub.cs")
b = os.path.join(ROOT, "Hub_before_brand.cs")
if not os.path.exists(b):
    shutil.copyfile(p, b)
s = open(p, encoding="utf-8").read()
s = s.replace('"app", "offline ai"', '"app", "OffLineAI"')
open(p, "w", encoding="utf-8", newline="").write(s)

print("html_size", os.path.getsize(html_path))
print("brand_markup", brand_new[:160] + "...")
print("done")
