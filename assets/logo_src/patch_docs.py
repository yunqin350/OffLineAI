import io, os
b = "."
def patch(fn, pairs):
    p = os.path.join(b, fn)
    s = open(p, encoding="utf-8").read()
    for old, new in pairs:
        if old not in s:
            print("MISS", fn, old[:60])
        s = s.replace(old, new)
    open(p, "w", encoding="utf-8", newline="\n").write(s)

patch("README_new.md", [
    ("# offline ai — U 盘便携离线 AI 助手", "# OffLineAI — U 盘便携离线 AI 助手"),
    ("> 目录名为 `OfflineAI`；可执行文件、面板、程序聊天窗口和网页显示名统一为 **offline ai**（`offline ai.exe`）。", "> 目录名为 `OfflineAI`；面板、程序聊天窗口和网页显示名为 **OffLineAI**，可执行文件为 `offline ai.exe`。"),
    ("6. 用完在 offline ai 面板点「退出」", "6. 用完在 OffLineAI 面板点「退出」"),
    ("`offline ai.exe` 是基于 Windows 自带 .NET Framework 4.x 的极简面板（约 70 KB）", "`offline ai.exe` 是基于 Windows 自带 .NET Framework 4.x 的极简面板（约 156 KB，含新版图标）"),
    ("左上角为加粗字标 + 圆环 logo；", "左上角为新版黑色圆角方形断口圆环图标 + 三段字重 “OffLineAI” 文字标志（favicon 与图标同源）；"),
    ("托盘图标与窗口图标统一为黑底白环「o」。", "托盘图标、窗口图标与 exe 图标统一为新版黑底断口圆环 + 节点圆点标志。"),
    ("├─ webui\\             offline ai 中文界面", "├─ webui\\             OffLineAI 中文界面"),
    ("| 聊天界面 | offline ai 中文单文件界面", "| 聊天界面 | OffLineAI 中文单文件界面"),
    ("约 70 KB，内置 Hub + WebView2 聊天窗口", "约 156 KB，内置 Hub + WebView2 聊天窗口"),
])
patch("使用说明_new.md", [
    ("# offline ai 使用说明", "# OffLineAI 使用说明"),
    ("> 界面、面板与程序聊天窗口的显示名称是 **offline ai**；目录名为 `OfflineAI`，可执行文件为 `offline ai.exe`。", "> 界面、面板与程序聊天窗口的显示名称是 **OffLineAI**；目录名为 `OfflineAI`，可执行文件为 `offline ai.exe`。"),
    ("2. 出现标题为「offline ai」的白色面板", "2. 出现标题为「OffLineAI」的白色面板"),
    ("重复双击会提示「offline ai 已经在运行了，请在任务栏或系统托盘中查看。」", "重复双击会提示「OffLineAI 已经在运行了，请在任务栏或系统托盘中查看。」"),
    ("`offline ai.exe` 约 70 KB，基于 Windows 10/11 自带的 .NET Framework 4.x", "`offline ai.exe` 约 156 KB（含新版图标），基于 Windows 10/11 自带的 .NET Framework 4.x"),
    ("3. 就绪后自动打开 offline ai 聊天界面", "3. 就绪后自动打开 OffLineAI 聊天界面"),
    ("## 三、开始对话（offline ai 界面）", "## 三、开始对话（OffLineAI 界面）"),
])

with open(os.path.join(b, "测试记录_updated.md"), "a", encoding="utf-8", newline="\n") as f:
    f.write("""

## 2027-01-01 v5 更新测试（新 Logo 替换）

| 测试项 | 结果 |
|---|---|
| AI 水印去除 | 两张新 Logo 原图仅含 PNG 文本元数据 AIGC 标签（无可见水印像素）；重新导出后 tEXt/iTXt/zTXt/eXIf 均为空，图标右下角 1 个孤立低透明像素同时清除 |
| 网页 Logo | 顶栏使用新版图标（128px 内嵌 PNG，显示 22×22）与 “OffLineAI” 文字标志（684×120 内嵌 PNG，显示约 102.6×18）；标题、输入提示、导出署名改为 OffLineAI；浅色/深色截图正常，JS_ERRORS=[] |
| 图标尺寸 | 浅色/深色主题下品牌区宽约 132.6px，无溢出或错位 |
| exe 与托盘图标 | `app.ico` 由新图标生成（16/24/32/48/64/128/256 PNG 帧）；编译后 exe 156,160 字节，窗口标题 OffLineAI；启动面板实测标题 OffLineAI、「启动」可用 |
| 清理 | 启动测试后已结束进程并清理 `webui/hub-config.js`；未调用在线 API |
""")

with open(os.path.join(b, "差异_updated.md"), "a", encoding="utf-8", newline="\n") as f:
    f.write("""

## 2027-01-01 追加实现（v5：新 Logo 替换）

- **品牌名与标志**：显示名改为 **OffLineAI**（O、L、A、I 大写），字标固定为 “OffLineAI”；网页/程序窗口顶栏改为新版黑色圆角方形断口圆环图标 + 三段字重文字标志，favicon 同源；exe、窗口、任务栏与托盘图标统一替换为新图标。
- **素材处理**：新 Logo 的两张原图仅含不可见 PNG 元数据标记（AIGC tEXt）；替换前已重新导出为不含文本元数据的透明 PNG，并清除图标角落 1 个孤立低透明像素。
- **文件名不变**：`offline ai.exe` 文件名与目录 `OfflineAI` 保持不变，避免破坏现有快捷方式和启动脚本。
""")
print("docs updated")
