# OffLineAI

**开源免费离线 AI 启动器** —— 在 Windows 上本地运行开源大模型，兼容在线 OpenAI 风格 API，附带模型商店与 Windows 安装程序。

界面使用中性极简风格。

> **手机版暂不可用**：Android 手机版目前在 ARM64 真机上加载本地模型失败的问题尚未解决，v1.1.3 不提供手机版安装包；此前发布的手机版也存在加载问题，请暂勿使用。手机版历史源码归档在 `android/` 目录，待修复后再恢复发布。

![OffLineAI 聊天界面](docs/images/ui-chat.png)

## 功能特性

- **一键离线对话**：双击 `offline ai.exe` 直接进入程序内聊天窗口（WebView2，与网页版共用同一套界面）；启动时有品牌 Logo 开屏动画，模型加载时显示进度窗口，完成后打开对话界面。
- **本地模型推理**：基于 llama.cpp（router 多模型模式），仅监听本机回环地址；同一时间加载一个模型，切换模型自动卸载旧模型。
- **模型商店**：内置 38 个主流开源模型（DeepSeek、Qwen、Llama、Gemma、Mistral、Phi、GLM、Yi、InternLM、MiniCPM 等）的 Q4_K_M 配置参考，结合运行电脑硬件给出「流畅运行 / 使用中 / 带不动 / 空间不足」分析；已安装、使用中、流畅运行显示为绿色（使用中加粗），带不动与空间不足显示为红色；支持按本机可跑、推理、通用、编程、多模态、轻量筛选与搜索，支持在应用内下载、断点续传与展开查看配置要求。
- **模型管理**：模型页只显示已下载或已导入的模型，鼠标悬停显示介绍、参数、量化、磁盘占用、内存要求、上下文、许可、来源与本机是否满足；支持导入本地 GGUF；内存不足时选择高要求模型会弹出「配置不足」提示；硬件信息按设备指纹缓存，仅在首次安装或设备变动时重新读取。
- **对话体验**：
  - 多会话侧栏（新建、切换、重命名、置顶、删除）与会话导出（Markdown / TXT / JSON）；
  - 输入框上方并排显示**上下文占用环**与**内存占用环**，鼠标悬停显示已用、上限、剩余等详情；内存占用按 0–50% 绿色、51–70% 橙色、71–90% 深橙色、91–100% 红色分档显示，上下文环同样分档；
  - 每条回答下方显示本轮 Token 消耗（输入 / 输出 / 合计），输入框下方显示当前会话总 Token 消耗；在线模型与离线模型都支持；
  - 输入 `/` 呼出提示词（翻译、总结、润色、写邮件、解释代码，可自定义），导入的技能/提示词也会出现在 `/` 面板；
  - 文本 / 代码附件（单文件 ≤ 512 KB，最多 4 个）、回答重新生成与复制、用户消息编辑重发；
  - **全局右键菜单**：所有输入框支持「剪切 / 复制 / 粘贴」，非输入区域选中文字后右键显示「复制」；支持浏览器快捷键（`Ctrl+V` / `Ctrl+C` / `Ctrl+X` / `Ctrl+A`）；
  - 只保留一个空的新对话：当前对话为空时再次点击「新对话」提示「已经是新对话」；
  - 浅色 / 深色主题切换。
- **编辑菜单**：顶栏「编辑」包含版本、检查更新、开源说明、关于OffLineAI、重启、退出；每次启动时后台检查 GitHub 最新 Release，发现新版本在主页顶部显示蓝色提示条「发现新版本」点击更新；「关于OffLineAI」显示产品介绍（中间普通字重显示「使用ai辅助开发」）、开发者 @yunqin 与其他信息。
- **设置与开发者选项**：顶栏「编辑」旁「设置」包含调整默认打开模型、调整界面布局、发送快捷键、用量状态环、启动时检查更新、诊断信息、导出日志、开发者模式。开发者模式每次重启默认关闭；开启后下方显示「开发者选项」：功能调试、兼容性测试、添加插件文件、打开网页版。所有子附框均为无黑背景的轻量浮层，调整选项时设置附框保持打开。
- **添加插件文件**：支持导入本地文件或输入 GitHub 仓库名下载，兼容豆包开源插件、DSH（DeepSeek Harness）插件/技能、`SKILL.md` 与提示词 JSON；支持 `.zip` / `.tgz` / `.tar.gz` / `.json` / `.md` / `.yml` / `.yaml`。启用的技能/提示词进入输入框 `/` 面板；需要独立运行时的插件（如 DSH Node/Cordis、豆包 MCP/CLI/Hooks）仅解析归档展示，不直接执行。
- **在线模型**：支持 DeepSeek、通义千问、Kimi、智谱 GLM、硅基流动、OpenRouter、OpenAI 等预置及任意 OpenAI 兼容 `/chat/completions` 接口，流式输出并显示 Token 用量。密钥仅保存在本地 `cloud.json`（已加入 `.gitignore`）。
- **Windows 安装程序**：Inno Setup 中文安装向导，提供电脑版与 U盘便携版两个版本，可选择安装位置、桌面快捷方式，注册卸载程序。不打包任何用户个人配置、日志或模型权重。
- **品牌资源与矢量 Logo**：`assets/logos/` 提供 SVG 矢量 Logo（图标 / 字标 / 组合）、PNG 与纯 HTML/CSS/JS 代码动画，可用于二次创作与文档展示。

![模型商店](docs/images/model-store.png)

## 下载与安装

前往 [Releases](../../releases/latest) 下载最新 v1.1.3 Windows 安装程序：

- **`OffLineAI-PC-Setup.exe`**（约 60 MB）：电脑版安装程序，包含主程序、WebView2 / llama.cpp 运行环境、模型目录与文档。
- **`OffLineAI-USB-Setup.exe`**（约 60 MB）：U盘便携版安装程序，按 U 盘便携使用场景调整默认路径与说明。

两个版本均为轻量安装包，不包含 GGUF 模型权重；安装后可在应用内「模型 → 模型商店」按需下载，也可把已有 `.gguf` 文件放入 `models\` 目录或通过「导入模型」导入。

> **手机版暂不可用**：Android 手机版目前在 ARM64 真机上加载本地模型失败的问题尚未解决，本版本不提供手机版安装包；请暂勿使用此前发布的手机版 APK，待修复后再恢复发布。

安装向导支持选择安装位置（电脑版默认 `%LOCALAPPDATA%\Programs\OffLineAI`，无需管理员权限）和桌面快捷方式。

> 如系统缺少 WebView2 Runtime，程序聊天窗口会自动回退到系统浏览器；也可选择 `START.bat` 仅启动推理服务后用浏览器访问。

## 内置离线模型

模型权重文件体积较大，**不提交到本仓库**（`models/*.gguf` 已在 `.gitignore` 中忽略）。应用内模型商店 / 模型页可直接下载到 `models/` 目录，也可以手动将 GGUF 文件放入该目录或通过「导入模型」导入。

| 模型 | 定位 | 文件大小 | 最低内存 | 许可 |
|---|---|---|---|---|
| Qwen2.5-0.5B-Instruct Q4_K_M | 极速 | 约 469 MB | 2 GB | Apache-2.0 |
| Qwen2.5-1.5B-Instruct Q4_K_M | 默认 | 约 1.04 GB | 3 GB | Apache-2.0 |
| DeepSeek-R1-Distill-Qwen-1.5B Q4_K_M | 推理 | 约 1.04 GB | 3 GB | MIT |
| Qwen2.5-Coder-1.5B-Instruct Q4_K_M | 代码 | 约 1.04 GB | 3 GB | Apache-2.0 |
| Qwen2.5-3B-Instruct Q4_K_M | 进阶 | 约 1.96 GB | 6 GB | Qwen Research License |
| Qwen2.5-7B-Instruct Q4_K_M | 高级（模型商店下载） | 约 4.36 GB | 10 GB | Qwen Research License |

模型下载源优先使用 ModelScope（国内直连）。模型权重遵循各自的上游许可，详见 [docs/licenses](docs/licenses)。

## 快速使用

1. 运行 `OffLineAI-PC-Setup.exe`（电脑版）或 `OffLineAI-USB-Setup.exe`（U盘便携版）完成安装；
2. 双击桌面快捷方式或安装目录下的 `offline ai.exe`，等待开屏动画与启动进度后进入程序聊天窗口；
3. 点击顶栏模型名进入「模型」页：选择本地模型、导入 GGUF、进入「模型商店」下载模型，或添加在线服务商；
4. 模型加载完成后在输入框直接提问；输入框与所有输入框右键支持「剪切 / 复制 / 粘贴」；
5. 退出程序：顶栏「编辑 → 退出」或托盘右键「退出」，本地推理服务会一并停止。

> 安装后需要下载模型时，打开「模型 → 模型商店」，展开未安装模型（例如 Qwen2.5-7B-Instruct）点击下载即可。硬件不足的模型会显示红色「带不动 / 空间不足」提示。

更多说明见：

- [使用说明](docs/使用说明.md)
- [使用说明（电脑版）](docs/使用说明-电脑版.md)
- [使用说明（U盘便携版）](docs/使用说明-U盘便携版.md)
- [故障排查](docs/故障排查.md)
- [开发与构建](docs/开发与构建.md)
- [更新记录](docs/更新记录.md)
- [安全政策](SECURITY.md)

## 仓库结构

```text
OffLineAI/
├─ src/
│  ├─ Program.cs           WinForms 入口：启动进度窗、托盘、Hub 宿主、更新检查与关于
│  ├─ Hub.cs               本机助手服务（127.0.0.1:18080–18159）：模型管理、下载、在线 API 转发、设置、插件等
│  ├─ ChatForm.cs          WebView2 程序聊天窗口
│  ├─ AppInfo.cs           版本号、版本类型与更新源
│  ├─ PluginManager.cs     插件文件解析与本地插件管理
│  └─ app.manifest         Windows 应用清单
├─ webui/index.html        单文件前端界面（无外部 CDN 依赖，完全离线）
├─ models/catalog.json     模型目录与模型商店数据
├─ launcher.ps1            PowerShell 启动器（端口探测、router 启动与清理）
├─ START.bat / STOP.bat / CLI.bat
├─ config.json             默认模型、端口、上下文等配置
├─ build.ps1               一键编译 offline ai.exe
├─ assets/                 应用图标、品牌图片、logos 矢量/代码动画与生成脚本
├─ installer/              Inno Setup 安装程序脚本与向导图片（电脑版 / U盘便携版）
├─ docs/                   使用说明、故障排查、开发文档、更新记录、许可证与界面截图
├─ app/                    WebView2 托管 DLL（编译与运行依赖）
├─ llama/                  llama.cpp Windows x64 引擎运行库
├─ android/                手机版 v1.1.2 源码归档（当前不可用，不含签名密钥与 APK）
├─ LICENSE                 MIT License
└─ SECURITY.md             安全政策与隐私说明
```

运行时生成的 `cloud.json`、`panel.json`、`logs/`、`cache/`、`webui/hub-config.js`、`plugins/`、模型文件、构建产物与安装包均被 `.gitignore` 忽略，不会进入版本库；`app/` 与 `llama/` 运行库随仓库提供。发布版安装程序由 GitHub Releases 提供。

## 从源码构建

需要 Windows 10/11 x64、.NET Framework 4.x 的 `csc.exe`、仓库自带 `app/` 中的 WebView2 托管 DLL，以及可选的 Inno Setup 6。

```powershell
# 1. 在仓库根目录编译主程序（电脑版默认，输出 dist\offline ai.exe）
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 2. 编译 U盘便携版（加 /define:USB_EDITION）
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Edition usb
# 3. 安装 Inno Setup 6 后编译安装程序（需要按脚本准备 stage-pc 等暂存目录）
ISCC.exe installer\OffLineAI-PC.iss
ISCC.exe installer\OffLineAI-USB.iss
```

完整步骤、目录约定与安装包构建见 [docs/开发与构建.md](docs/开发与构建.md)。

## 安全与隐私

- 离线模型推理完全在本机进行，不向外部发送对话内容；
- 在线模型请求由本机 Hub 转发到你配置的 API 服务商，API Key 以明文保存在程序目录的 `cloud.json` 中（界面仅显示尾部掩码），请勿提交或分享该文件；
- 日志仅写入程序目录 `logs/`，仅保存在本机；界面会话保存在程序 WebView2 数据目录 / 浏览器本地存储中；
- 诊断信息仅包含脱敏后的版本、路径与运行状态；
- 仓库与安装包不包含任何 API Key、个人配置、用户插件、模型权重、Android 签名密钥或浏览器 Cookie。

## 开源协议

- 本项目源码与文档采用 [MIT License](LICENSE)；
- 第三方组件与模型权重遵循各自许可：
  - llama.cpp：MIT（见 [docs/licenses/LICENSE-llama.cpp.txt](docs/licenses/LICENSE-llama.cpp.txt)）
  - LLVM OpenMP：Apache-2.0 with LLVM-exception（见 [docs/licenses/LICENSE-LLVM-OpenMP](docs/licenses/LICENSE-LLVM-OpenMP)）
  - Qwen2.5 系列模型：Apache-2.0 / Qwen Research License（见 [docs/licenses/LICENSE-Qwen2.5.txt](docs/licenses/LICENSE-Qwen2.5.txt)）
  - DeepSeek-R1-Distill-Qwen-1.5B：MIT（模型卡）

## 致谢

界面与交互设计参考了以下开源项目的理念与实践：

- [Uiverse Galaxy](https://github.com/uiverse-io/galaxy)（MIT）
- [Hallmark](https://github.com/Nutlope/hallmark)
- Anthropic `frontend-design`、Impeccable `distill`、Leonxlnx `taste-skill`

以及 [llama.cpp](https://github.com/ggml-org/llama.cpp)、[Qwen](https://github.com/QwenLM/Qwen2.5)、[DeepSeek](https://github.com/deepseek-ai/DeepSeek-R1) 等上游开源项目。

## 开发者

开发者 @yunqin；使用ai辅助开发。
