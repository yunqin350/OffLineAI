# OffLineAI

**开源免费离线 AI 启动器** —— 在 Windows 上本地运行开源大模型，兼容在线 OpenAI 风格 API，附带模型商店与 Windows 安装程序。

界面使用中性极简风格：白底 / 近黑双主题、黑色单一强调色，无多余装饰、无小字免责声明，次要信息收进悬停附框。

> **手机版暂不可用**：Android 手机版目前在 ARM64 真机上加载本地模型失败的问题尚未解决，暂不提供手机版安装包；此前发布的手机版也存在加载问题，请暂勿使用。待修复后再恢复发布。

![OffLineAI 聊天界面](docs/images/ui-chat.png)

## 功能特性

- **一键离线对话**：双击 `offline ai.exe` 直接进入程序内聊天窗口（WebView2，与网页版共用同一套界面）；首次使用在模型页选择已下载模型或到「模型商店」下载，加载时显示进度，完成后即可对话。
- **本地模型推理**：基于 llama.cpp（router 多模型模式），仅监听本机回环地址；同一时间加载一个模型，切换模型自动卸载旧模型。
- **模型商店**：内置 38 个主流开源模型（DeepSeek、Qwen、Llama、Gemma、Mistral、Phi、GLM、Yi、InternLM、MiniCPM 等）的 Q4_K_M 配置参考，结合本机硬件给出「流畅运行 / 可运行偏慢 / 带不动 / 空间不足」分析；支持按本机可跑、推理、通用、编程、多模态、轻量筛选与搜索，支持在应用内下载、断点续传与展开查看配置要求。
- **模型管理**：模型页只显示已下载或已导入的模型，鼠标悬停显示介绍、参数、量化、磁盘占用、内存要求、上下文、许可、来源与本机是否满足；支持导入本地 GGUF；内存不足时选择高要求模型会弹出「配置不足」提示。
- **对话体验**：
  - 多会话侧栏（新建、切换、重命名、置顶、删除）与会话导出（Markdown / TXT / JSON）；
  - 输入框右侧上下文占用圆环，悬停显示已用、上限、剩余与输出预留；
  - 每条回答下方显示本轮 Token 消耗（输入 / 输出 / 合计），输入框下方显示当前会话总消耗；本地与在线模型都支持；
  - 输入 `/` 呼出提示词（翻译、总结、润色、写邮件、解释代码，可自定义）；
  - 文本 / 代码附件（单文件 ≤ 512 KB，最多 4 个）、回答重新生成与复制、用户消息编辑重发；
  - 输入框右键菜单「剪切 / 复制 / 粘贴」，支持浏览器快捷键（`Ctrl+V` / `Ctrl+C` / `Ctrl+X` / `Ctrl+A`）；
  - 浅色 / 深色主题切换。
- **在线模型**：支持 DeepSeek、通义千问、Kimi、智谱 GLM、硅基流动、OpenRouter、OpenAI 等预置及任意 OpenAI 兼容 `/chat/completions` 接口，流式输出并显示 Token 用量。密钥仅保存在本地 `cloud.json`（已加入 `.gitignore`）。
- **硬件缓存**：首次运行或更换电脑时通过 Windows 设备指纹读取并缓存 CPU / GPU / 内存信息（`cache/system-cache.json`），之后直接复用；可用磁盘空间和可用内存实时读取。
- **Windows 安装程序**：Inno Setup 中文安装向导，提供电脑版与 U 盘便携版两个版本，可选择安装位置、桌面快捷方式，注册卸载程序。不打包任何用户个人配置或日志。

![模型商店](docs/images/model-store.png)

## 下载与安装

前往 [Releases](../../releases/latest) 下载最新 v1.1.2 Windows 安装程序：

- **`OffLineAI-PC-Setup.exe`**（约 60 MB）：电脑版安装程序，包含主程序、WebView2 / llama.cpp 运行环境、模型目录与文档。
- **`OffLineAI-USB-Setup.exe`**（约 60 MB）：U 盘便携版安装程序，按便携使用场景调整命名与说明。

两个版本均为轻量安装包，不包含 GGUF 模型权重；安装后可在应用内「模型 → 模型商店」按需下载，也可把已有 `.gguf` 文件放入 `models\` 目录或通过「导入模型」导入。

> **手机版暂不可用**：Android 手机版目前在 ARM64 真机上加载本地模型失败的问题尚未解决，本版本不提供手机版安装包；此前发布的手机版也存在加载问题，请暂勿使用，待修复后再恢复发布。

安装向导支持选择安装位置（默认 `%LOCALAPPDATA%\Programs\OffLineAI`，无需管理员权限）和桌面快捷方式。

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

1. 运行 `OffLineAI-PC-Setup.exe`（电脑版）或 `OffLineAI-USB-Setup.exe`（U 盘便携版）完成安装；
2. 双击桌面快捷方式或安装目录下的 `offline ai.exe`，直接进入程序聊天窗口；
3. 点击顶栏模型名进入「模型」页：选择本地模型、导入 GGUF、进入「模型商店」下载模型，或添加在线服务商；
4. 模型加载完成后在输入框直接提问；输入框右键支持「剪切 / 复制 / 粘贴」；
5. 退出程序：顶栏「编辑 → 退出」或托盘右键「退出」，启动脚本会停止本地推理服务。

> 安装后需要下载模型时，打开「模型 → 模型商店」，展开未安装模型（例如 Qwen2.5-7B-Instruct）点击「下载」即可。硬件不足的模型会显示红色「带不动 / 空间不足」提示。

更多说明见：

- [使用说明](docs/使用说明.md)
- [故障排查](docs/故障排查.md)
- [开发与构建](docs/开发与构建.md)
- [更新记录](docs/更新记录.md)

## 仓库结构

```text
OffLineAI/
├─ offline ai.exe          由源码构建的 Windows 入口程序（不提交二进制，发布版由安装程序提供）
├─ src/
│  ├─ Program.cs           WinForms 入口：快速启动进度窗、托盘、Hub 宿主
│  ├─ Hub.cs               本机助手服务（127.0.0.1:18080–18159）：模型管理、下载、云 API 转发等
│  ├─ ChatForm.cs          WebView2 程序聊天窗口
│  ├─ app.manifest         Windows 应用清单
│  └─ ...
├─ webui/index.html        单文件前端界面（无外部 CDN 依赖，完全离线）
├─ models/catalog.json     模型目录与模型商店数据
├─ launcher.ps1            PowerShell 启动器（端口探测、router 启动与清理）
├─ START.bat / STOP.bat / CLI.bat
├─ config.json             默认模型、端口、上下文等配置
├─ assets/                 应用图标、字标与品牌图片
├─ installer/              Inno Setup 安装程序脚本与向导图片
└─ docs/                   使用说明、故障排查、开发文档、更新记录、许可证与界面截图
```

运行时生成的 `cloud.json`、`panel.json`、`logs/`、`cache/`、`webui/hub-config.js` 以及模型文件、构建产物均被 `.gitignore` 忽略，不会进入版本库。

## 从源码构建

需要 Windows 10/11 x64、.NET Framework 4.x 的 `csc.exe`、[Microsoft Edge WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) 的 `Microsoft.Web.WebView2.Core.dll` / `Microsoft.Web.WebView2.WinForms.dll`，以及可选的 llama.cpp Windows x64 CPU 运行库和 Inno Setup 6。

```powershell
# 1. 将 WebView2 SDK 的两个托管 DLL 放到 app\ 目录（该目录已被 .gitignore 忽略）
# 2. 编译 offline ai.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1
# 3. 安装 Inno Setup 6 后编译安装程序
ISCC.exe installer\OffLineAI.iss
```

完整步骤、目录约定与安装包构建见 [docs/开发与构建.md](docs/开发与构建.md)。

## 安全与隐私

- 离线模型推理完全在本机进行，不向外部发送对话内容；
- 在线模型请求由本机 Hub 转发到你配置的 API 服务商，API Key 以明文保存在程序目录的 `cloud.json` 中（界面仅显示尾部掩码），请勿提交或分享该文件；
- 日志仅写入程序目录 `logs/`，仅保存在本机；界面会话保存在程序 WebView2 数据目录 / 浏览器本地存储中。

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
