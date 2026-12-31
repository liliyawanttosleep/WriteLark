# Builds the portable program: tools\publish.ps1 [-Output <folder>] [-Zip]
#   default folder: publish\WriteLark. "data" in the folder (settings, model) is never touched.
param([string]$Output, [switch]$Zip)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Output) { $Output = "$root\publish\WriteLark" }
$dotnet = 'D:\Tools\dotnet\dotnet.exe'; if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'
if (-not (Test-Path "$root\data\downloads\x-harper\harper-ls.exe") -or -not (Test-Path "$root\data\downloads\x-llama\llama-server.exe")) { & "$PSScriptRoot\fetch_engines.ps1" }

# A running copy keeps its files locked. It is for its user to close.
$running = Get-Process WriteLark, WriteLarkHost -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith("$Output\", 'OrdinalIgnoreCase') }
if ($running) { throw "Close the running program first: $($running.Id -join ', ')" }

$artifacts = "$root\artifacts\publish"; $stage = "$artifacts\stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
foreach ($project in 'WriteLark.App', 'WriteLark.NativeHost') {          # one after the other: both fill the same folder and share the runtime in it
    & $dotnet publish "$root\src\$project" -c Release -r win-x64 --self-contained true --artifacts-path $artifacts -o $stage -p:PublishReadyToRun=true -p:DebugType=none -nodeReuse:false -v q
    if ($LASTEXITCODE -ne 0) { throw "publish failed: $project" }
}
foreach ($f in 'WriteLark.exe', 'WriteLarkHost.exe', 'engine\harper-ls.exe', 'engine\llama\llama-server.exe', 'engine\dict.db', 'extension\manifest.json') { if (-not (Test-Path "$stage\$f")) { throw "$f is missing" } }
Copy-Item "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.md", "$root\README.md", "$root\README.zh-CN.md" $stage
Copy-Item "$root\third_party\licenses" "$stage\licenses" -Recurse

$marker = "$Output\.writelark-build"
if ((Test-Path $Output) -and (Get-ChildItem $Output -Force | Select-Object -First 1) -and -not (Test-Path $marker)) { throw "$Output exists and was not created by this script" }
Set-Content "$stage\.writelark-build" 'Created by tools\publish.ps1. Everything here except "data" is replaced by the next build.' -Encoding ascii
robocopy $stage $Output /MIR /XD "$Output\data" /NJH /NJS /NP /NFL /NDL | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'copying the program failed' }
'{0}  {1:N0} MB' -f $Output, ((Get-ChildItem $stage -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
if ($Zip) {
    $version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version; $file = "$root\publish\WriteLark-$version-win-x64.zip"
    if (Test-Path $file) { Remove-Item $file }
    Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory($stage, $file, 'Optimal', $false)
    '{0}  {1:N0} MB  {2}' -f $file, ((Get-Item $file).Length / 1MB), (Get-FileHash $file -Algorithm SHA256).Hash.ToLower()
}
exit 0
