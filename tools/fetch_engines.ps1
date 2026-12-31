# Downloads the parts that are not in the repository, checks them and unpacks them into data\downloads:
#   Harper 3.5.0 (checker), llama.cpp b13868 (runs the local model). The model itself is downloaded by the program.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'data\downloads'
$parts = @(
    @{ Name = 'harper'; Url = 'https://github.com/Automattic/harper/releases/download/v3.5.0/harper-ls-x86_64-pc-windows-msvc.zip'; Sha = 'c651a8fc2c3d855ac6272212ea4d5c16c4b2a8dbf3cf9c76a74bfc2d1e7de306' },
    @{ Name = 'llama'; Url = 'https://github.com/ggml-org/llama.cpp/releases/download/b13868/llama-b13868-bin-win-vulkan-x64.zip'; Sha = 'e937a738b7dcfac47d88114c6001d5a2a3094fede88cb1d5a4b3da45b09ec1d4' }
)
foreach ($p in $parts) {
    $out = Join-Path $target "x-$($p.Name)"
    if ((Test-Path $out) -and (Get-ChildItem $out -Filter *.exe)) { "$($p.Name): already there"; continue }
    New-Item -ItemType Directory -Force $out | Out-Null
    $zip = Join-Path $target "$($p.Name).zip"
    Invoke-WebRequest $p.Url -OutFile $zip -UseBasicParsing
    if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $p.Sha) { Remove-Item $zip; throw "$($p.Name): the download is not the expected file" }
    Expand-Archive $zip $out; "$($p.Name): ready"
}
