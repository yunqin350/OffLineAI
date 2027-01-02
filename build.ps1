# OffLineAI 桌面版编译脚本（Windows / .NET Framework 4.x）
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\build.ps1
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -Edition usb
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -Edition pc -OutputDir D:\out
param(
    [ValidateSet('pc', 'usb')]
    [string]$Edition = 'pc',
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$OutDir = if ($OutputDir) { $OutputDir } else { Join-Path $Root 'dist' }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$Out = Join-Path $OutDir 'offline ai.exe'

$CscCandidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$Csc = $CscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $Csc) {
    throw '未找到 .NET Framework 4.x 的 csc.exe，请在 Windows 10/11 上运行本脚本。'
}

# WebView2 SDK 托管 DLL：优先使用源码包内的 app\，否则使用 U 盘根目录的 app\
$AppDir = Join-Path $Root 'app'
if (-not (Test-Path -LiteralPath (Join-Path $AppDir 'Microsoft.Web.WebView2.Core.dll'))) {
    $AppDir = Join-Path (Join-Path $Root '..\..') 'app'
}
$CoreDll = Join-Path $AppDir 'Microsoft.Web.WebView2.Core.dll'
$FormsDll = Join-Path $AppDir 'Microsoft.Web.WebView2.WinForms.dll'
if (-not (Test-Path -LiteralPath $CoreDll) -or -not (Test-Path -LiteralPath $FormsDll)) {
    throw '缺少 WebView2 SDK：请将 Microsoft.Web.WebView2.Core.dll 与 Microsoft.Web.WebView2.WinForms.dll 放到 app\ 目录后再编译。'
}

$Icon = Join-Path $Root 'assets\app.ico'
$Manifest = Join-Path $Root 'src\app.manifest'
$IconRes = Join-Path $Root 'assets\brand_icon_128.png'
$WordmarkRes = Join-Path $Root 'assets\brand_wordmark_web.png'
foreach ($f in @($Icon, $Manifest, $IconRes, $WordmarkRes)) {
    if (-not (Test-Path -LiteralPath $f)) { throw "缺少构建资源：$f" }
}

$ArgsList = @(
    '/nologo', '/target:winexe', '/optimize+', '/codepage:65001',
    "/out:$Out",
    "/win32icon:$Icon",
    "/win32manifest:$Manifest",
    '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/r:System.Web.Extensions.dll', '/r:System.Management.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    "/r:$CoreDll", "/r:$FormsDll",
    "/resource:$IconRes,brand_icon_128.png",
    "/resource:$WordmarkRes,brand_wordmark_web.png"
)
if ($Edition -eq 'usb') { $ArgsList += '/define:USB_EDITION' }
$ArgsList += @(
    (Join-Path $Root 'src\Program.cs'),
    (Join-Path $Root 'src\Hub.cs'),
    (Join-Path $Root 'src\ChatForm.cs'),
    (Join-Path $Root 'src\AppInfo.cs'),
    (Join-Path $Root 'src\PluginManager.cs')
)

Write-Host "Compiling $Edition edition with $Csc ..."
& $Csc @ArgsList
if ($LASTEXITCODE -ne 0) { throw "csc.exe 编译失败，退出码 $LASTEXITCODE" }
if (-not (Test-Path -LiteralPath $Out)) { throw '编译结束但未生成 offline ai.exe' }
Write-Host "Built: $Out ($([math]::Round((Get-Item -LiteralPath $Out).Length / 1KB, 1)) KB)"
