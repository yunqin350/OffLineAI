# -*- coding: utf-8 -*-
import io, os, sys
b = "."
src = os.path.join(b, "index_v3.html")
dst = os.path.join(b, "android_project", "assets", "webui", "index.html")
bak = os.path.join(b, "index_v3.bak_android.html")
s = io.open(src, "r", encoding="utf-8").read()
if not os.path.exists(bak):
    io.open(bak, "w", encoding="utf-8").write(s)

def rep(old, new, count=1):
    global s
    n = s.count(old)
    if n != count:
        raise SystemExit("MISMATCH count=%d expected=%d for: %r" % (n, count, old[:120]))
    s = s.replace(old, new)

# 1) helpers after appInfo
rep("  var appInfo = { version: '1.1.2', edition: '', editionName: '' };",
"""  var appInfo = { version: '1.1.2', edition: '', editionName: '' };
  function isAndroidApp() { return appInfo.edition === 'android' || !!(window.OfflineAIAndroid); }
  function launchName() { return isAndroidApp() ? 'OffLineAI' : 'offline ai.exe'; }
  function openExternalUrl(url) {
    if (window.OfflineAIAndroid && window.OfflineAIAndroid.openExternal) {
      try { window.OfflineAIAndroid.openExternal(url); return; } catch (e) {}
    }
    try { window.open(url, '_blank', 'noopener'); } catch (e) {}
  }""")

# 2) external link button and release page
rep("        { text: '打开 GitHub 仓库', primary: true, onClick: function () { try { window.open(APP_REPO_URL, '_blank', 'noopener'); } catch (e) {} return true; } }",
    "        { text: '打开 GitHub 仓库', primary: true, onClick: function () { openExternalUrl(APP_REPO_URL); return true; } }")
rep("    try { window.open(url || (APP_REPO_URL + '/releases/latest'), '_blank', 'noopener'); } catch (e) {}",
    "    openExternalUrl(url || (APP_REPO_URL + '/releases/latest'));")

# 3) update / hub messages
rep("showModal({ title: '检查更新', bodyHtml: '<div class=\"info-desc\" style=\"margin-top:0\">请通过 offline ai.exe 启动程序后再检查更新。</div>', buttons: [{ text: '确定', primary: true }] });",
    "showModal({ title: '检查更新', bodyHtml: '<div class=\"info-desc\" style=\"margin-top:0\">请通过 ' + launchName() + ' 启动程序后再检查更新。</div>', buttons: [{ text: '确定', primary: true }] });")
rep("if (!hubAvailable) { toast('请通过 offline ai.exe 启动后再更新'); return; }",
    "if (!hubAvailable) { toast('请通过 ' + launchName() + ' 启动后再更新'); return; }")
rep("if (storeOnly) { toast('请从 offline ai.exe 启动后再进入对话。'); return; }",
    "if (storeOnly) { toast('请从 ' + launchName() + ' 启动后再进入对话。'); return; }")
rep("chtml = '<div class=\"empty-row\">' + (hubAvailable ? '还没有在线服务商' : '在线模型需从 offline ai.exe 启动后使用') + '</div>';",
    "chtml = '<div class=\"empty-row\">' + (hubAvailable ? '还没有在线服务商' : '在线模型需从 ' + launchName() + ' 启动后使用') + '</div>';")
rep("if (!hubAvailable) toast('请从 offline ai.exe 启动后再导入');",
    "if (!hubAvailable) toast('请从 ' + launchName() + ' 启动后再导入');", count=1)
rep("if (!hubAvailable) { toast('请从 offline ai.exe 启动后再导入'); return; }",
    "if (!hubAvailable) { toast('请从 ' + launchName() + ' 启动后再导入'); return; }", count=2)
rep("if (!hubAvailable) { toast('请从 offline ai.exe 启动后再下载'); return; }",
    "if (!hubAvailable) { toast('请从 ' + launchName() + ' 启动后再下载'); return; }")
rep("if (!hubAvailable) { toast('请从 offline ai.exe 启动后再添加'); return; }",
    "if (!hubAvailable) { toast('请从 ' + launchName() + ' 启动后再添加'); return; }")
rep("if (active.kind === 'cloud' && !hubAvailable) { toast('请从 offline ai.exe 启动后使用在线模型'); return; }",
    "if (active.kind === 'cloud' && !hubAvailable) { toast('请从 ' + launchName() + ' 启动后使用在线模型'); return; }")
rep("msg = isCloud ? '无法连接本机助手服务，请从 offline ai.exe 启动。' : '无法连接本地服务，请确认 OffLineAI 正在运行。';",
    "msg = isCloud ? ('无法连接本机助手服务，请从 ' + launchName() + ' 启动。') : '无法连接本地服务，请确认 OffLineAI 正在运行。';")

# 4) disk word + store dest + device wording
rep("""  function diskWord() {
    return appInfo.edition === 'pc' ? '磁盘' : 'U 盘';
  }""",
"""  function diskWord() {
    if (isAndroidApp()) return '手机存储';
    return appInfo.edition === 'pc' ? '磁盘' : 'U 盘';
  }
  function diskDestWord() {
    if (isAndroidApp()) return '手机存储';
    return appInfo.edition === 'pc' ? '本地磁盘' : 'U 盘';
  }""")
rep("不建议在这台电脑上加载。", "不建议在这台设备上加载。", count=2)
rep("note = '正在下载到' + (appInfo.edition === 'pc' ? '本地磁盘' : ' U 盘') + '，完成后可直接加载。';",
    "note = '正在下载到 ' + diskDestWord() + '，完成后可直接加载。';")

# 5) export bridge on Android
rep("""    var ext = format === 'json' ? 'json' : (format === 'md' ? 'md' : 'txt');
    var mime = format === 'json' ? 'application/json;charset=utf-8' : 'text/plain;charset=utf-8';
    var safe = title.replace(/[\\\\/:*?"<>|\\r\\n]/g, '_').slice(0, 30) || '对话';
    var blob = new Blob([content], { type: mime });""",
"""    var ext = format === 'json' ? 'json' : (format === 'md' ? 'md' : 'txt');
    var mime = format === 'json' ? 'application/json;charset=utf-8' : 'text/plain;charset=utf-8';
    var safe = title.replace(/[\\\\/:*?"<>|\\r\\n]/g, '_').slice(0, 30) || '对话';
    if (window.OfflineAIAndroid && window.OfflineAIAndroid.saveFile) {
      var saveMsg = window.OfflineAIAndroid.saveFile(safe + '.' + ext, mime, content);
      toast(saveMsg || ('已导出 ' + ext.toUpperCase()));
      return;
    }
    var blob = new Blob([content], { type: mime });""")

# 6) Android uses native long-press selection menu for input (cut/copy/paste)
rep("""    inputEl.addEventListener('contextmenu', function (ev) {
      ev.preventDefault();
      ev.stopPropagation();
      showInputCtxMenu(ev.clientX, ev.clientY);
    });""",
"""    inputEl.addEventListener('contextmenu', function (ev) {
      if (window.OfflineAIAndroid) return; // Android WebView 使用系统原生长按菜单
      ev.preventDefault();
      ev.stopPropagation();
      showInputCtxMenu(ev.clientX, ev.clientY);
    });""")

# 7) default prompt panel / suggestions unaffected.
# 8) global external anchor handler + back handler before initTheme
rep("""  initTheme();
  load();""",
"""  document.addEventListener('click', function (ev) {
    var t = ev.target;
    var a = (t && t.closest) ? t.closest('a[href]') : null;
    if (!a) return;
    var href = a.getAttribute('href') || '';
    if (/^https?:\\/\\//i.test(href) && window.OfflineAIAndroid && window.OfflineAIAndroid.openExternal) {
      ev.preventDefault();
      try { window.OfflineAIAndroid.openExternal(href); } catch (e) {}
    }
  }, true);

  window.__offlineaiHandleBack = function () {
    try {
      if (typeof inputCtxMenu !== 'undefined' && inputCtxMenu && !inputCtxMenu.hidden) { hideInputCtxMenu(); return true; }
      if (typeof ctxTipEl !== 'undefined' && ctxTipEl && !ctxTipEl.hidden) { hideCtxTip(); return true; }
      if (typeof promptPanel !== 'undefined' && promptPanel && !promptPanel.hidden) { hidePromptPanel(); return true; }
      if (typeof tipEl !== 'undefined' && tipEl && !tipEl.hidden) { hideTip(); return true; }
      if (!modalEl.hidden) { if (!modalLocked) closeModal(); return true; }
      if (view === 'store') {
        if (storeOpenId) { storeOpenId = ''; renderStoreList(); } else { setView('models'); }
        return true;
      }
      if (view === 'models') { closeModels(); return true; }
      if (window.innerWidth <= 800 && !appEl.classList.contains('sidebar-closed')) {
        appEl.classList.add('sidebar-closed');
        try { localStorage.setItem(SIDEBAR_KEY, '1'); } catch (e) {}
        return true;
      }
    } catch (e) {}
    return false;
  };

  initTheme();
  load();""")

io.open(dst, "w", encoding="utf-8", newline="\n").write(s)
print("patched", len(s), "->", dst)
