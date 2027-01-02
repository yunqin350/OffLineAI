param(
    [switch]$Stop,
    [switch]$NoBrowser,
    [switch]$Cli
)

$ErrorActionPreference = 'Stop'

$Root      = Split-Path -Parent $MyInvocation.MyCommand.Path
$LlamaDir  = Join-Path $Root 'llama'
$Exe       = Join-Path $LlamaDir 'llama-server.exe'
$ModelsDir = Join-Path $Root 'models'
$WebUiDir  = Join-Path $Root 'webui'
$LogsDir   = Join-Path $Root 'logs'
$PidFile   = Join-Path $LogsDir 'server.pid'
$CfgPath   = Join-Path $Root 'config.json'
$HubJs     = Join-Path $WebUiDir 'hub-config.js'

function Say($msg) { Write-Host $msg }

function Read-Config {
    $cfg = @{ model = ''; port = 8080; ctx_size = 4096; threads = 0; models_max = 1; extra_args = @() }
    if (Test-Path -LiteralPath $CfgPath) {
        try {
            $j = Get-Content -LiteralPath $CfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($j.model)    { $cfg.model = [string]$j.model }
            if ($j.port)     { $cfg.port = [int]$j.port }
            if ($j.ctx_size) { $cfg.ctx_size = [int]$j.ctx_size }
            if ($j.threads)  { $cfg.threads = [int]$j.threads }
            if ($j.models_max) { $cfg.models_max = [int]$j.models_max }
            if ($j.extra_args) {
                $cfg.extra_args = @($j.extra_args | ForEach-Object { [string]$_ })
            }
        } catch {
            Say "config.json 格式有误，已使用默认配置。"
        }
    }
    return $cfg
}

function Resolve-Model($cfg) {
    if ($cfg.model) {
        $name = [string]$cfg.model
        $p1 = Join-Path $ModelsDir $name
        if (Test-Path -LiteralPath $p1) { return $p1 }
        $p2 = Join-Path $Root ($name -replace '/', '\')
        if (Test-Path -LiteralPath $p2) { return $p2 }
    }
    if (-not (Test-Path -LiteralPath $ModelsDir)) { return $null }
    $cands = @(Get-ChildItem -LiteralPath $ModelsDir -Filter '*.gguf' -File -ErrorAction SilentlyContinue)
    if (-not $cands) { return $null }
    $pref = $cands | Where-Object { $_.Name -like '*1.5b-instruct*q4_k_m*' } | Select-Object -First 1
    if ($pref) { return $pref.FullName }
    $pref = $cands | Where-Object { $_.Name -match 'q4_k_m' } | Select-Object -First 1
    if ($pref) { return $pref.FullName }
    return ($cands | Sort-Object Length -Descending | Select-Object -First 1).FullName
}

function Get-ServerPid {
    if (-not (Test-Path -LiteralPath $PidFile)) { return 0 }
    $t = (Get-Content -LiteralPath $PidFile -ErrorAction SilentlyContinue | Select-Object -First 1)
    $n = 0
    if ([int]::TryParse([string]$t, [ref]$n)) { return $n }
    return 0
}

function Get-ServerPort {
    $portFile = Join-Path $LogsDir 'server.port'
    $n = 0
    if (Test-Path -LiteralPath $portFile) {
        $t = (Get-Content -LiteralPath $portFile -Raw -ErrorAction SilentlyContinue)
        if ($t -and [int]::TryParse($t.Trim(), [ref]$n)) { return $n }
    }
    return 0
}

function Test-OurProcess($procId) {
    if ($procId -le 0) { return $false }
    $p = Get-Process -Id $procId -ErrorAction SilentlyContinue
    if (-not $p) { return $false }
    if ($p.ProcessName -ine 'llama-server') { return $false }
    # 通过命令行里的 --port 确认是本启动器拉起的路由进程：
    # 经 subst 虚拟盘符或不同盘符挂载时，进程 Path 与 $Exe 不一致，不能只比对路径。
    $port = Get-ServerPort
    try {
        $cim = Get-CimInstance Win32_Process -Filter ("ProcessId={0}" -f $procId) -ErrorAction Stop
        if ($cim.CommandLine -and $port -gt 0 -and ($cim.CommandLine -match ("--port\s+" + $port + "(\s|$)"))) { return $true }
    } catch { }
    try { if ($p.Path -and ($p.Path -ieq $Exe)) { return $true } } catch { }
    return $false
}

function Get-OurProcessIds {
    # 兜底：PID 文件丢失或失效时，按“进程名 + 端口”找回路由进程
    $ids = @()
    $port = Get-ServerPort
    if ($port -gt 0) {
        try {
            $all = Get-CimInstance Win32_Process -Filter "Name='llama-server.exe'" -ErrorAction SilentlyContinue
            foreach ($c in $all) {
                if ($c.CommandLine -and ($c.CommandLine -match ("--port\s+" + $port + "(\s|$)"))) { $ids += [int]$c.ProcessId }
            }
        } catch { }
    }
    return $ids
}

function Get-ProcessIdsByModelsDir {
    # 找出命令行引用本 U 盘 models 目录的所有 llama-server 进程（路由进程 + 按需加载的子模型进程）
    $ids = @()
    try {
        $pat = [regex]::Escape($ModelsDir)
        $all = Get-CimInstance Win32_Process -Filter "Name='llama-server.exe'" -ErrorAction SilentlyContinue
        foreach ($c in $all) {
            if ($c.CommandLine -and ($c.CommandLine -match $pat)) { $ids += [int]$c.ProcessId }
        }
    } catch { }
    return $ids
}

function Stop-Server {
    $procId = Get-ServerPid
    $targets = @()
    if (Test-OurProcess $procId) { $targets += $procId }
    $targets += @(Get-OurProcessIds)
    $targets += @(Get-ProcessIdsByModelsDir)
    $targets = @($targets | Where-Object { $_ -gt 0 } | Sort-Object -Unique)
    if ($targets.Count -gt 0) {
        foreach ($id in $targets) {
            try { Stop-Process -Id $id -Force -ErrorAction Stop; Say "已停止 offline ai 服务（PID $id）。" }
            catch { Say "尝试停止服务失败：$($_.Exception.Message)" }
        }
    } else {
        Say "没有发现运行中的 offline ai 服务。"
    }
    Remove-Item -LiteralPath $PidFile -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $HubJs -Force -ErrorAction SilentlyContinue
}

function Test-PortFree($port) {
    $listener = $null
    try {
        $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, $port)
        $listener.Start()
        return $true
    } catch {
        return $false
    } finally {
        if ($listener) { $listener.Stop() }
    }
}

function Find-FreePort($start) {
    for ($p = $start; $p -lt ($start + 50); $p++) {
        if (Test-PortFree $p) { return $p }
    }
    return 0
}

function Get-Health($port) {
    try {
        $r = Invoke-WebRequest -Uri "http://127.0.0.1:$port/health" -UseBasicParsing -TimeoutSec 3
        return [string]$r.Content
    } catch {
        return ''
    }
}

function Get-FreeMemGB {
    try {
        $os = Get-CimInstance Win32_OperatingSystem
        return [math]::Round($os.FreePhysicalMemory / 1MB, 2)
    } catch { return -1 }
}

if ($Stop) { Stop-Server; exit 0 }

if ($Cli) {
    $cliExe = Join-Path $LlamaDir 'llama-cli.exe'
    if (-not (Test-Path -LiteralPath $cliExe)) {
        Say "找不到 llama\llama-cli.exe，U 盘内容可能不完整。"
        exit 1
    }
    $cfg   = Read-Config
    $model = Resolve-Model $cfg
    if (-not $model) {
        Say "models\ 目录下没有可用的 .gguf 模型文件。"
        exit 1
    }
    $oldPid = Get-ServerPid
    if ($oldPid -gt 0 -and (Test-OurProcess $oldPid)) {
        Say "提示：网页版服务正在运行，建议先双击 STOP.bat 停掉再开命令行模式，以免内存不足。"
    }
    $free = Get-FreeMemGB
    if ($free -ge 0 -and $free -lt 2.4) {
        Say ("提示：当前可用内存约 {0} GB，低于推荐值 2.4 GB，加载可能失败或较慢。" -f $free)
    }
    $cliArgs = @('-m', $model, '-c', [string]$cfg.ctx_size)
    if ($cfg.threads -gt 0) { $cliArgs += @('-t', [string]$cfg.threads) }
    if ($cfg.extra_args.Count -gt 0) { $cliArgs += $cfg.extra_args }
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    Say "offline ai 命令行对话（输入 /exit 或按 Ctrl+C 退出）"
    Say ("  当前模型：{0}" -f (Split-Path -Leaf $model))
    Say "  直接输入问题后按回车发送；/regen 重新生成，/clear 清空上下文，/read <文件> 读入文本。"
    & $cliExe @cliArgs
    exit $LASTEXITCODE
}

if (-not (Test-Path -LiteralPath $Exe)) {
    Say "找不到 llama\llama-server.exe，U 盘内容可能不完整。"
    exit 1
}

$cfg = Read-Config

if (-not (Test-Path -LiteralPath $ModelsDir)) {
    New-Item -ItemType Directory -Path $ModelsDir -Force | Out-Null
}
if (-not (Test-Path -LiteralPath $LogsDir)) { New-Item -ItemType Directory -Path $LogsDir | Out-Null }

# 已有实例在运行则直接打开界面
$oldPid = Get-ServerPid
if (Test-OurProcess $oldPid) {
    $oldPort = Get-ServerPort
    if ($oldPort -gt 0) {
        Say "offline ai 服务已在运行（PID $oldPid，端口 $oldPort），直接打开界面。"
        if (-not $NoBrowser) { Start-Process "http://127.0.0.1:$oldPort/" }
        exit 0
    }
}

# 没有界面进程在跑：清掉上一次遗留的本机服务地址文件（界面启动后会重新写入）
Remove-Item -LiteralPath $HubJs -Force -ErrorAction SilentlyContinue

$free = Get-FreeMemGB
if ($free -ge 0 -and $free -lt 1.2) {
    Say ("提示：当前可用内存约 {0} GB，模型按需加载时可能较慢。" -f $free)
}

$port = Find-FreePort $cfg.port
if ($port -le 0) {
    Say "找不到可用端口，请检查本机网络端口占用情况。"
    exit 1
}

# 日志轮转
$outLog = Join-Path $LogsDir 'server.out.log'
$errLog = Join-Path $LogsDir 'server.err.log'
foreach ($f in @($outLog, $errLog)) {
    if (Test-Path -LiteralPath $f) {
        $len = (Get-Item -LiteralPath $f).Length
        if ($len -gt 10MB) { Move-Item -LiteralPath $f -Destination "$f.old" -Force }
    }
}

$modelsMax = [int]$cfg.models_max
if ($modelsMax -le 0) { $modelsMax = 1 }

$argList = @(
    '--models-dir', ('"' + $ModelsDir + '"'),
    '--models-max', [string]$modelsMax,
    '--host', '127.0.0.1',
    '--port', [string]$port,
    '--ctx-size', [string]$cfg.ctx_size
)
if (Test-Path -LiteralPath (Join-Path $WebUiDir 'index.html')) { $argList += @('--path', ('"' + $WebUiDir + '"')) }
if ($cfg.threads -gt 0) { $argList += @('-t', [string]$cfg.threads) }
if ($cfg.extra_args.Count -gt 0) { $argList += $cfg.extra_args }

Say "正在启动 offline ai 本地服务（多模型按需加载）..."
Say ("  模型目录：{0}" -f $ModelsDir)
Say ("  端口：127.0.0.1:{0}" -f $port)

$proc = Start-Process -FilePath $Exe -ArgumentList $argList -WorkingDirectory $LlamaDir `
    -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru -WindowStyle Hidden

Set-Content -LiteralPath $PidFile -Value $proc.Id -Encoding ASCII
Set-Content -LiteralPath (Join-Path $LogsDir 'server.port') -Value $port -Encoding ASCII

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$ok = $false
while ($sw.Elapsed.TotalSeconds -lt 120) {
    if ($proc.HasExited) { break }
    $h = Get-Health $port
    if ($h -match '"ok"') { $ok = $true; break }
    Start-Sleep -Milliseconds 500
}

if (-not $ok) {
    Say "服务未能在规定时间内就绪，请查看 logs\server.err.log。"
    if (-not $proc.HasExited) { try { Stop-Process -Id $proc.Id -Force } catch { } }
    Remove-Item -LiteralPath $PidFile -Force -ErrorAction SilentlyContinue
    exit 1
}

Say ("服务已就绪，用时 {0:N1} 秒。" -f $sw.Elapsed.TotalSeconds)
$url = "http://127.0.0.1:$port/"
$summary = @(
    ("启动时间：{0}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')),
    ("模型目录：{0}" -f $ModelsDir),
    ("端口：{0}" -f $port),
    ("用例：{0}" -f $url)
) -join "`r`n"
try { Set-Content -LiteralPath (Join-Path $LogsDir 'startup.log') -Value $summary -Encoding UTF8 } catch { }
if (-not $NoBrowser) { Start-Process $url; Say "浏览器已打开：$url" }
else { Say "请在浏览器中访问：$url" }
Say "用完请双击 STOP.bat 结束服务并安全退出 U 盘。"
exit 0
