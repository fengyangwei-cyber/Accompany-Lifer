param([switch]$Build, [switch]$Verify, [switch]$LocalOnly, [switch]$NoModel, [string]$Models = $env:YOULING_MODELS, [int]$AutoCloseSeconds = 0)
$ErrorActionPreference = 'Stop'
$privateSdk = Join-Path $env:LOCALAPPDATA 'YoulingTools\dotnet10'
if (Test-Path "$privateSdk\dotnet.exe") {
    $env:DOTNET_ROOT = $privateSdk
    $env:Path = "$privateSdk;$env:Path"
}
$desktop = "$PSScriptRoot\src\Youling.Desktop\bin\Release\net10.0-windows\Youling.Desktop.exe"
if ($Verify) {
    $desktop = "$PSScriptRoot\tests\Youling.Desktop.Smoke\bin\Release\net10.0-windows\Youling.Desktop.Smoke.exe"
}
$gateway = "$PSScriptRoot\src\Youling.Gateway\bin\Release\net10.0\Youling.Gateway.exe"
if (!$Models) { $Models = Join-Path (Split-Path $PSScriptRoot -Parent) 'YoulingModels' }
$target = 'net10.0-windows10.0.19041.0'
$sense = "$PSScriptRoot\src\Youling.Sense\bin\Release\$target\Youling.Sense.exe"
$guard = "$PSScriptRoot\src\Youling.Guard\bin\Release\$target\Youling.Guard.exe"
if ($Build -or !(Test-Path $gateway) -or !(Test-Path $desktop) -or (!$LocalOnly -and (!(Test-Path $sense) -or !(Test-Path $guard)))) {
    Push-Location $PSScriptRoot
    try {
        dotnet build Youling.slnx -c Release
        if ($LASTEXITCODE) { throw 'Build failed' }
    } finally { Pop-Location }
}
function New-SessionKey {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes)
}

function Get-LoopbackPort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        return $listener.LocalEndpoint.Port
    } finally { $listener.Stop() }
}

function Start-YoulingProcess([string]$Path, [string]$Arguments, [hashtable]$Settings, [switch]$Visible) {
    $start = [System.Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $Path
    $start.WorkingDirectory = Split-Path $Path -Parent
    $start.UseShellExecute = $false
    $start.CreateNoWindow = !$Visible
    if (!$Visible) { $start.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden }
    $start.Arguments = $Arguments
    foreach ($key in @('YOULING_DEVICE_SECRET', 'YOULING_LOCAL_GATEWAY', 'YOULING_VOICE_SESSION', 'LLAMA_API_KEY')) {
        $start.EnvironmentVariables.Remove($key)
    }
    foreach ($pair in $Settings.GetEnumerator()) { $start.EnvironmentVariables[$pair.Key] = $pair.Value }
    return [System.Diagnostics.Process]::Start($start)
}

$children = [System.Collections.Generic.Stack[System.Diagnostics.Process]]::new()
$desktopSettings = @{}
try {
    if (!$LocalOnly -and !(Get-Process -Name Youling.Sense -ErrorAction SilentlyContinue)) {
        $session = [guid]::NewGuid().ToString('N')
        $desktopSettings.YOULING_VOICE_SESSION = $session
        $worker = Start-YoulingProcess $sense '' @{YOULING_VOICE_SESSION=$session}
        $children.Push($worker)
        $children.Push((Start-YoulingProcess $guard "--supervise-pid $($worker.Id)" @{}))
    }

    $model = Join-Path $Models 'qwen.gguf'
    $server = Join-Path $Models 'llama\llama-server.exe'
    if (!$NoModel -and (Test-Path -LiteralPath $server) -and (Test-Path -LiteralPath $model)) {
        $modelPort = Get-LoopbackPort
        do { $gatewayPort = Get-LoopbackPort } while ($gatewayPort -eq $modelPort)
        $modelKey = New-SessionKey
        $deviceKey = New-SessionKey
        $url = "http://127.0.0.1:$gatewayPort"
        $arguments = "-m `"$model`" --host 127.0.0.1 --port $modelPort -c 8192 -t 4 -np 1 --no-webui --no-slots --log-disable"
        $children.Push((Start-YoulingProcess $server $arguments @{LLAMA_API_KEY=$modelKey}))
        $settings = @{
            ASPNETCORE_URLS=$url
            LocalDialogue__Endpoint="http://127.0.0.1:$modelPort"
            LocalDialogue__Key=$modelKey
            Gateway__Security__TokenSigningKey=(New-SessionKey)
            Gateway__Security__Devices__desktop__Secret=$deviceKey
            Gateway__Security__Devices__desktop__Scopes__0='tasks.execute'
            Gateway__Runtime__Routes__0__Route='companion'
            Gateway__Runtime__Routes__0__AdapterId='local-chat'
            Gateway__Runtime__Routes__0__ModelId='qwen2.5'
            Gateway__Runtime__Routes__0__ModelVersion='0.5b-q4'
            Gateway__Runtime__Routes__0__PromptId='companion'
            Gateway__Runtime__Routes__0__PromptVersion='1'
            Gateway__Runtime__Routes__0__Tasks__0='Dialogue'
        }
        $children.Push((Start-YoulingProcess $gateway '' $settings))
        $desktopSettings.YOULING_LOCAL_GATEWAY=$url
        $desktopSettings.YOULING_DEVICE_SECRET=$deviceKey
    }

    if ($Verify -and (!$desktopSettings.YOULING_LOCAL_GATEWAY -or !$desktopSettings.YOULING_VOICE_SESSION)) {
        throw 'Verification needs an installed model and a fresh Sense instance. Close the running app first.'
    }
    $arguments = ''
    if ($AutoCloseSeconds -gt 0) { $arguments = "--auto-close-seconds $AutoCloseSeconds" }
    if ($Verify) {
        $process = [System.Diagnostics.ProcessStartInfo]::new()
        $process.FileName = $desktop
        $process.UseShellExecute = $false
        $process.RedirectStandardOutput = $true
        $process.RedirectStandardError = $true
        $process.StandardOutputEncoding = [Text.Encoding]::UTF8
        foreach ($pair in $desktopSettings.GetEnumerator()) { $process.EnvironmentVariables[$pair.Key] = $pair.Value }
        $window = [System.Diagnostics.Process]::Start($process)
        $stdout = $window.StandardOutput.ReadToEndAsync()
        $stderr = $window.StandardError.ReadToEndAsync()
        if (!$window.WaitForExit(95000)) { $window.Kill(); throw "Verification timed out" }
        Write-Output $stdout.Result
        if ($stderr.Result) { Write-Warning $stderr.Result }
    } else {
        $window = Start-YoulingProcess $desktop $arguments $desktopSettings -Visible
    }
    $window.WaitForExit()
    if ($window.ExitCode) { throw "Desktop failed: $($window.ExitCode)" }
} finally {
    while ($children.Count) {
        $child = $children.Pop()
        try {
            if (!$child.HasExited) { $child.Kill(); $null = $child.WaitForExit(3000) }
        } catch [System.InvalidOperationException] {
            # Child has already exited.
        } finally { $child.Dispose() }
    }
}
