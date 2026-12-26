param([switch]$Build, [switch]$Verify, [switch]$VerifySpeech, [switch]$LocalOnly, [switch]$NoModel, [string]$Models = $env:YOULING_MODELS, [int]$AutoCloseSeconds = 0)
$ErrorActionPreference = 'Stop'
if ($VerifySpeech) { $Verify = $true }
$privateSdk = Join-Path $env:LOCALAPPDATA 'YoulingTools\dotnet10'
if (Test-Path "$privateSdk\dotnet.exe") {
    $env:DOTNET_ROOT = $privateSdk
    $env:Path = "$privateSdk;$env:Path"
}
$desktop = "$PSScriptRoot\src\Youling.Desktop\bin\Release\net10.0-windows10.0.19041.0\Youling.Desktop.exe"
if ($Verify) {
    $desktop = "$PSScriptRoot\tests\Youling.Desktop.Smoke\bin\Release\net10.0-windows10.0.19041.0\Youling.Desktop.Smoke.exe"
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
    foreach ($key in @('YOULING_DEVICE_SECRET', 'YOULING_LOCAL_GATEWAY', 'YOULING_VOICE_SESSION', 'DEEPSEEK_API_KEY')) {
        $start.EnvironmentVariables.Remove($key)
    }
    foreach ($pair in $Settings.GetEnumerator()) { $start.EnvironmentVariables[$pair.Key] = $pair.Value }
    return [System.Diagnostics.Process]::Start($start)
}

$children = [System.Collections.Generic.Stack[System.Diagnostics.Process]]::new()
$desktopSettings = @{ YOULING_MODELS = $Models }
try {
    if (!$LocalOnly -and !(Get-Process -Name Youling.Sense -ErrorAction SilentlyContinue)) {
        $session = [guid]::NewGuid().ToString('N')
        $desktopSettings.YOULING_VOICE_SESSION = $session
        $worker = Start-YoulingProcess $sense '' @{YOULING_VOICE_SESSION=$session}
        $children.Push($worker)
        $children.Push((Start-YoulingProcess $guard "--supervise-pid $($worker.Id)" @{}))
    }

    if (!$NoModel -and !$LocalOnly) {
        $gatewayPort = Get-LoopbackPort
        $deviceKey = New-SessionKey
        $url = "http://127.0.0.1:$gatewayPort"
        $settings = @{
            ASPNETCORE_URLS=$url
            Gateway__Runtime__MaximumAttempts='1'
            Gateway__Runtime__RequestTimeoutMilliseconds='75000'
            Gateway__Security__TokenSigningKey=(New-SessionKey)
            Gateway__Security__Devices__desktop__Secret=$deviceKey
            Gateway__Security__Devices__desktop__Scopes__0='tasks.execute'
        }
        $routes = @('companion', 'reason', 'vision')
        for ($i=0; $i -lt 3; $i++) {
            $prefix = "Gateway__Runtime__Routes__" + $i + "__"
            $settings[$prefix+'Route'] = $routes[$i]
            $settings[$prefix+'AdapterId'] = 'deepseek'
            $settings[$prefix+'ModelId'] = 'deepseek-flash'
            $settings[$prefix+'ModelVersion'] = 'v4.1'
            $settings[$prefix+'PromptId'] = 'companion'
            $settings[$prefix+'PromptVersion'] = '2'
            $settings[$prefix+'Tasks__0'] = if ($i -eq 2) { 'Multimodal' } else { 'Dialogue' }
        }
        $children.Push((Start-YoulingProcess $gateway '' $settings))
        $desktopSettings.YOULING_LOCAL_GATEWAY=$url
        $desktopSettings.YOULING_DEVICE_SECRET=$deviceKey
    }

    if ($Verify -and (!$desktopSettings.YOULING_LOCAL_GATEWAY -or !$desktopSettings.YOULING_VOICE_SESSION)) {
        throw 'Verification needs the cloud gateway and a fresh Sense instance. Close the running app first.'
    }
    $arguments = ''
    if ($AutoCloseSeconds -gt 0) { $arguments = "--auto-close-seconds $AutoCloseSeconds" }
    if ($Verify) {
        $desktopSettings.YOULING_VERIFY='1'
        $process = [System.Diagnostics.ProcessStartInfo]::new()
        $process.FileName = $desktop
        if ($VerifySpeech) { $process.Arguments = '--speech-roundtrip' }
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
