param(
    [string]$GameDirectory = (Join-Path $PSScriptRoot 'game'),
    [int]$GamePort = 5173,
    [int]$DebugPort = 9333,
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
$gameRoot = (Resolve-Path -LiteralPath $GameDirectory).Path
if (!(Test-Path -LiteralPath (Join-Path $gameRoot 'package.json'))) {
    throw "GameDirectory 下没有 package.json，请指向《万物告白事务所》的游戏仓库根目录。"
}
if ($GamePort -lt 1024 -or $GamePort -gt 65535 -or $DebugPort -lt 1024 -or $DebugPort -gt 65535) {
    throw "端口必须在 1024 到 65535 之间。"
}

$gameUrl = "http://127.0.0.1:$GamePort"
$debugUrl = "http://127.0.0.1:$DebugPort"
$vite = $null
$startedVite = $false

function Test-Http([string]$Url) {
    try {
        $response = Invoke-WebRequest -Uri $Url -TimeoutSec 2 -UseBasicParsing
        return $response.StatusCode -ge 200 -and $response.StatusCode -lt 500
    } catch {
        return $false
    }
}

try {
    if (!(Test-Http $gameUrl)) {
        $npm = (Get-Command npm.cmd -ErrorAction Stop).Source
        if (!(Test-Path -LiteralPath (Join-Path $gameRoot 'node_modules/.bin/vite.cmd'))) {
            & $npm --prefix $gameRoot ci --no-audit --no-fund
            if ($LASTEXITCODE -ne 0) { throw "游戏依赖安装失败，请检查 npm 网络后重试。" }
        }
        Write-Host "正在准备故事页面 $gameUrl …"
        $vite = Start-Process -FilePath $npm -WorkingDirectory $gameRoot -WindowStyle Hidden -PassThru `
            -ArgumentList @('run', 'dev', '--', '--host', '127.0.0.1', '--port', "$GamePort", '--strictPort')
        $startedVite = $true
        $ready = $false
        for ($try = 0; $try -lt 45; $try++) {
            Start-Sleep -Seconds 1
            if (Test-Http $gameUrl) { $ready = $true; break }
            if ($vite.HasExited) { break }
        }
        if (!$ready) { throw "游戏开发服务未能在 $gameUrl 启动。请先在游戏仓库执行 npm install。" }
    }

    if (!$PSBoundParameters.ContainsKey('GameDirectory')) {
        $index = Invoke-WebRequest -Uri $gameUrl -UseBasicParsing -TimeoutSec 5
        if ($index.Content -notmatch 'jingjing-present') {
            throw "端口 $GamePort 正在运行其他页面。请关闭旧版游戏服务，或使用 -GamePort 5174。"
        }
    }
    if (!(Test-Http "$debugUrl/json/version")) {
        $edgeCandidates = @(
            (Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'),
            (Join-Path $env:ProgramFiles 'Microsoft\Edge\Application\msedge.exe'),
            (Join-Path $env:LOCALAPPDATA 'Microsoft\Edge\Application\msedge.exe'),
            (Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'),
            (Join-Path ${env:ProgramFiles(x86)} 'Google\Chrome\Application\chrome.exe')
        )
        $browser = $edgeCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
        if (!$browser) { throw "没有找到 Edge 或 Chrome。共同故事需要一个支持本机调试协议的 Chromium 浏览器。" }
        $profile = Join-Path $env:LOCALAPPDATA 'Youling\CommonGameBrowser'
        New-Item -ItemType Directory -Force -Path $profile | Out-Null
        Write-Host "正在打开独立的共同故事浏览器窗口（不读取日常浏览器资料）…"
        Start-Process -FilePath $browser -ArgumentList @(
            "--remote-debugging-port=$DebugPort",
            "--user-data-dir=$profile",
            '--no-first-run',
            '--no-default-browser-check',
            $gameUrl
        ) | Out-Null
        $debugReady = $false
        for ($try = 0; $try -lt 20; $try++) {
            Start-Sleep -Milliseconds 500
            if (Test-Http "$debugUrl/json/version") { $debugReady = $true; break }
        }
        if (!$debugReady) { throw "游戏浏览器已启动，但本机调试入口 $debugUrl 没有响应。请换一个 -DebugPort 后重试。" }
    } else {
        Write-Host "检测到已在运行的共同故事浏览器，将沿用它。"
    }

    $env:YOULING_COMMON_GAME_CDP = $debugUrl
    $env:YOULING_COMMON_GAME_URL = $gameUrl
    Write-Host "共同故事入口已配置。进入《鲸鲸在场》后，右键桌宠选择“共同故事”，或说“和我一起玩正在打开的故事”。"
    & (Join-Path $PSScriptRoot 'Start-Youling.ps1') -Build:$Build
} finally {
    if ($startedVite -and $vite -and !$vite.HasExited) {
        try { $vite.Kill($true); $null = $vite.WaitForExit(3000) } catch { }
    }
    if ($vite) { $vite.Dispose() }
}
