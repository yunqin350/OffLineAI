# 编译 OffLineAI 入口程序 offline ai.exe（Windows / .NET Framework 4.x）
# 使用方式：在仓库根目录运行  powershell -ExecutionPolicy Bypass -File .\build.ps1
$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Out  = Join-Path $Root 'offline ai.exe'

$CscCandidates = @(
  (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
  (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$Csc = $CscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $Csc) {
  throw '未找到 .NET Framework 4.x 的 csc.exe，请在 Windows 10/11 上运行本脚本。'
}

# WebView2 SDK 的两个托管 DLL（不随仓库分发，请按 docs/开发与构建.md 放到 app\ 目录）
$WvDir = Join-Path $Root 'app'
$CoreDll = Join-Path $WvDir 'Microsoft.Web.WebView2.Core.dll'
$FormsDll = Join-Path $WvDir 'Microsoft.Web.WebView2.WinForms.dll'
if (-not (Test-Path -LiteralPath $CoreDll) -or -not (Test-Path -LiteralPath $FormsDll)) {
  throw '缺少 WebView2 SDK：请将 Microsoft.Web.WebView2.Core.dll 与 Microsoft.Web.WebView2.WinForms.dll 复制到 app\ 目录后再编译（见 docs/开发与构建.md）。'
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
  "/r:$CoreDll", "/r:$FormsDll",
  "/resource:$IconRes,brand_icon_128.png",
  "/resource:$WordmarkRes,brand_wordmark_web.png",
  (Join-Path $Root 'src\Program.cs'),
  (Join-Path $Root 'src\Hub.cs'),
  (Join-Path $Root 'src\ChatForm.cs')
)

Write-Host "Compiling with $Csc ..."
& $Csc @ArgsList
if ($LASTEXITCODE -ne 0) { throw "csc.exe 编译失败，退出码 $LASTEXITCODE" }
if (-not (Test-Path -LiteralPath $Out)) { throw '编译结束但未生成 offline ai.exe' }
Write-Host "Built: $Out ($([math]::Round((Get-Item -LiteralPath $Out).Length / 1KB, 1)) KB)"
