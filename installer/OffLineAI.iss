; OffLineAI Windows 安装程序（Inno Setup 6）
; 从仓库根目录运行：ISCC.exe installer\OffLineAI.iss
; 分卷完整版（包含 models\ 目录下的 5 个 GGUF）：ISCC.exe /DFULLBUNDLE installer\OffLineAI.iss
;
; 不打包任何个人/运行时文件：cloud.json、panel.json、logs\*、cache\*、webui\hub-config.js。
; 构建前请先完成 docs/开发与构建.md 中的准备步骤（编译 offline ai.exe、准备 app\ 与 llama\ 运行环境）。

#define MyAppName "OffLineAI"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "OffLineAI"
#define MyAppExeName "offline ai.exe"
#define SourceRoot ".."

#ifdef FULLBUNDLE
  #define OutputDir "..\dist\OffLineAI-Setup-Full"
  #define OutputBase "OffLineAI-Setup-Full"
#else
  #define OutputDir "..\dist"
  #define OutputBase "OffLineAI-Setup"
#endif

[Setup]
AppId={{7B3E9E4A-3C5B-4F0A-9C1D-6D2A8F4B1E90}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppComments=开源免费离线 AI 启动器
VersionInfoVersion=1.0.0.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装程序
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\OffLineAI
DefaultGroupName=OffLineAI
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0
ArchitecturesAllowed=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBase}
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=none
SolidCompression=no
#ifdef FULLBUNDLE
DiskSpanning=yes
#endif
WizardStyle=modern
DisableWelcomePage=no
WizardImageFile=wizard_big.bmp
WizardSmallImageFile=wizard_small.bmp
WizardImageStretch=no
ShowLanguageDialog=no
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
CreateUninstallRegKey=yes
Uninstallable=yes
UsePreviousAppDir=yes
UsePreviousGroup=no
UsePreviousTasks=yes

[Languages]
Name: "chs"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Types]
#ifdef FULLBUNDLE
Name: "full"; Description: "完整安装（主程序 + 离线模型，约 5.7 GB）"
Name: "apponly"; Description: "仅安装主程序（不含离线模型，可稍后在模型商店下载）"
Name: "custom"; Description: "自定义安装"; Flags: iscustom
#else
Name: "full"; Description: "标准安装（主程序与运行环境）"
#endif

[Components]
#ifdef FULLBUNDLE
Name: "app"; Description: "OffLineAI 主程序与运行环境"; Types: full apponly custom; Flags: fixed
Name: "models"; Description: "离线模型（5 个 GGUF，约 5.7 GB）"; Types: full
#else
Name: "app"; Description: "OffLineAI 主程序与运行环境"; Types: full; Flags: fixed
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
; 主程序文件
Source: "{#SourceRoot}\offline ai.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\launcher.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\START.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\STOP.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\CLI.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\config.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\README.md"; DestDir: "{app}"; Flags: ignoreversion
; WebView2 组件（编译前放入 app\ 目录的三个 DLL）
Source: "{#SourceRoot}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs
; llama.cpp 运行库与可执行文件（编译前放入 llama\ 目录）
Source: "{#SourceRoot}\llama\*"; DestDir: "{app}\llama"; Flags: ignoreversion recursesubdirs createallsubdirs
; 前端界面（不含运行时生成的 hub-config.js）
Source: "{#SourceRoot}\webui\index.html"; DestDir: "{app}\webui"; Flags: ignoreversion
; 模型目录（未安装模型时也能在模型商店查看和下载）
Source: "{#SourceRoot}\models\catalog.json"; DestDir: "{app}\models"; Flags: ignoreversion
; 使用文档与许可证
Source: "{#SourceRoot}\docs\使用说明.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\故障排查.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\更新记录.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\licenses\*"; DestDir: "{app}\docs\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef FULLBUNDLE
; 可选的离线模型（约 5.7 GB）
Source: "{#SourceRoot}\models\qwen2.5-0.5b-instruct-q4_k_m.gguf"; DestDir: "{app}\models"; Components: models; Flags: ignoreversion
Source: "{#SourceRoot}\models\qwen2.5-1.5b-instruct-q4_k_m.gguf"; DestDir: "{app}\models"; Components: models; Flags: ignoreversion
Source: "{#SourceRoot}\models\qwen2.5-coder-1.5b-instruct-q4_k_m.gguf"; DestDir: "{app}\models"; Components: models; Flags: ignoreversion
Source: "{#SourceRoot}\models\qwen2.5-3b-instruct-q4_k_m.gguf"; DestDir: "{app}\models"; Components: models; Flags: ignoreversion
Source: "{#SourceRoot}\models\deepseek-r1-distill-qwen-1.5b-q4_k_m.gguf"; DestDir: "{app}\models"; Components: models; Flags: ignoreversion
#endif

[Dirs]
Name: "{app}\logs"
Name: "{app}\cache"

[Icons]
Name: "{group}\OffLineAI"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\使用说明"; Filename: "{app}\docs\使用说明.md"
Name: "{group}\卸载 OffLineAI"; Filename: "{uninstallexe}"
Name: "{userdesktop}\OffLineAI"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,OffLineAI}"; Flags: nowait postinstall skipifsilent
