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

Get-VerifiedPackage 'https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/qwen2.5-0.5b-instruct-q4_k_m.gguf' 'qwen.gguf' '74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db'
Get-VerifiedPackage 'https://github.com/ggml-org/llama.cpp/releases/download/b13712/llama-b13712-bin-win-cpu-x64.zip' 'llama.zip' '6581956c33d377e206cb29090cbc36266412b47c2e9a20f710739e7f1ab3957a'
$runtime = Join-Path $Models 'llama'
if (!(Test-Path -LiteralPath $runtime)) {
    Expand-Archive -LiteralPath (Join-Path $Models 'llama.zip') -DestinationPath $runtime
}
if (!(Test-Path -LiteralPath (Join-Path $runtime 'llama-server.exe'))) { throw 'Runtime installation incomplete.' }
Write-Output "Local model ready in $Models"
