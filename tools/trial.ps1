# Starts a trial copy on the invisible test desktop: trial.ps1 <data folder> [exe]. Prints its process id. End it with: ui.py <data folder> quit
param([Parameter(Mandatory)][string]$Data, [string]$Exe)
if (-not $Exe) { $Exe = "$PSScriptRoot\..\artifacts\app\bin\WriteLark.App\release\WriteLark.exe" }
if (-not $env:DOTNET_ROOT -and (Test-Path 'D:\Tools\dotnet')) { $env:DOTNET_ROOT = 'D:\Tools\dotnet' }
& "$env:USERPROFILE\.claude\standards\tools\bg.ps1" (Resolve-Path $Exe).Path --trial (Resolve-Path $Data).Path
