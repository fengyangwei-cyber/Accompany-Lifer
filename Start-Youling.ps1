param([switch]$Build, [switch]$LocalOnly, [int]$AutoCloseSeconds = 0)
$ErrorActionPreference = 'Stop'
$privateSdk = Join-Path $env:LOCALAPPDATA 'YoulingTools\dotnet10'
if (Test-Path "$privateSdk\dotnet.exe") {
    $env:DOTNET_ROOT = $privateSdk
    $env:Path = "$privateSdk;$env:Path"
}
$desktop = "$PSScriptRoot\src\Youling.Desktop\bin\Release\net10.0-windows\Youling.Desktop.exe"
$target = 'net10.0-windows10.0.19041.0'
$sense = "$PSScriptRoot\src\Youling.Sense\bin\Release\$target\Youling.Sense.exe"
$guard = "$PSScriptRoot\src\Youling.Guard\bin\Release\$target\Youling.Guard.exe"
if ($Build -or !(Test-Path $desktop) -or (!$LocalOnly -and (!(Test-Path $sense) -or !(Test-Path $guard)))) {
    Push-Location $PSScriptRoot
    try {
        dotnet build Youling.slnx -c Release
        if ($LASTEXITCODE) { throw 'Build failed' }
    } finally { Pop-Location }
}
$worker = $null
$monitor = $null
try {
    if (!$LocalOnly -and !(Get-Process -Name Youling.Sense -ErrorAction SilentlyContinue)) {
        $worker = Start-Process -FilePath $sense -WindowStyle Hidden -PassThru
        $monitor = Start-Process -FilePath $guard -ArgumentList "--supervise-pid $($worker.Id)" -WindowStyle Hidden -PassThru
    }
    $options = @{ FilePath = $desktop; PassThru = $true }
    if ($AutoCloseSeconds -gt 0) { $options.ArgumentList = "--auto-close-seconds $AutoCloseSeconds" }
    $window = Start-Process @options
    $window.WaitForExit()
    if ($window.ExitCode) { throw "Desktop failed: $($window.ExitCode)" }
} finally {
    if ($worker -and !$worker.HasExited) {
        $worker.Kill()
        $worker.WaitForExit()
    }
    if ($monitor -and !$monitor.WaitForExit(3000)) { $monitor.Kill() }
}
