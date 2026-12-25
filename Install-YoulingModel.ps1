param([string]$Models = $env:YOULING_MODELS)
$ErrorActionPreference = 'Stop'
if (!$Models) { $Models = Join-Path (Split-Path $PSScriptRoot -Parent) 'YoulingModels' }
New-Item -ItemType Directory -Path $Models -Force | Out-Null

function Get-VerifiedPackage([string]$Url, [string]$FileName, [string]$ExpectedHash) {
    $path = Join-Path $Models $FileName
    if (Test-Path -LiteralPath $path) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $ExpectedHash) { return }
        throw "Unexpected existing file: $path"
    }
    $part = "$path.part"
    curl.exe --fail --location --continue-at - --retry 4 --output $part $Url
    if ($LASTEXITCODE) { throw "Download failed. Rerun to resume $FileName." }
    if ((Get-FileHash -LiteralPath $part -Algorithm SHA256).Hash -ne $ExpectedHash) {
        throw "Checksum mismatch: $part"
    }
    Move-Item -LiteralPath $part -Destination $path
}

Get-VerifiedPackage 'https://github.com/danielgatis/rembg/releases/download/v0.0.0/u2netp.onnx' 'u2netp.onnx' '309C8469258DDA742793DCE0EBEA8E6DD393174F89934733ECC8B14C76F4DDD8'
Write-Output "Photo background removal ready in $Models"
