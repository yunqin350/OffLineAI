; OffLineAI 电脑版 安装程序（Inno Setup 6）
; 不打包任何个人/运行时文件：cloud.json、panel.json、logs\*、cache\*、webui\hub-config.js
; 不包含离线模型权重，模型可在安装后于模型商店下载或手动放入 models\ 目录。

#define MyAppName "OffLineAI 电脑版"
#define MyAppVersion "1.1.3"
#define MyAppPublisher "OffLineAI"
#define MyAppExeName "offline ai.exe"
#define SourceRoot "..\stage-pc"
#define OutputDir "..\dist"

[Setup]
AppId={{B7C4F2D1-5E6A-4D9B-8A3F-7C1D2E4F6A90}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppComments=开源免费离线 AI 启动器 · 电脑本机版
VersionInfoVersion=1.1.3.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装程序
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\OffLineAI
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0
ArchitecturesAllowed=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=OffLineAI-PC-Setup
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=none
SolidCompression=no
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
Name: "full"; Description: "电脑版标准安装（主程序与运行环境）"

[Components]
Name: "app"; Description: "OffLineAI 电脑版 主程序与运行环境"; Types: full; Flags: fixed

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
Source: "{#SourceRoot}\offline ai.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\launcher.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\START.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\STOP.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\CLI.bat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\config.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceRoot}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceRoot}\llama\*"; DestDir: "{app}\llama"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceRoot}\webui\index.html"; DestDir: "{app}\webui"; Flags: ignoreversion
Source: "{#SourceRoot}\models\catalog.json"; DestDir: "{app}\models"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\使用说明.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\故障排查.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\更新记录.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#SourceRoot}\docs\licenses\*"; DestDir: "{app}\docs\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs

[Dirs]
Name: "{app}\logs"
Name: "{app}\cache"

[Icons]
Name: "{group}\OffLineAI 电脑版"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\使用说明"; Filename: "{app}\docs\使用说明.md"
Name: "{group}\卸载 OffLineAI 电脑版"; Filename: "{uninstallexe}"
Name: "{userdesktop}\OffLineAI 电脑版"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,OffLineAI 电脑版}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\panel.json"
Type: files; Name: "{app}\cloud.json"
Type: files; Name: "{app}\webui\hub-config.js"
Type: filesandordirs; Name: "{app}\logs"
Type: filesandordirs; Name: "{app}\cache"
