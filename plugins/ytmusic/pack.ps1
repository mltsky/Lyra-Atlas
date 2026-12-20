<#
 Packs the YouTube Music plugin as a .lyraplugin (a zip Lyra installs with a double-click). Nothing to build: a manifest and a script.

   powershell -ExecutionPolicy Bypass -File plugins\ytmusic\pack.ps1
   powershell -ExecutionPolicy Bypass -File plugins\ytmusic\pack.ps1 -Out C:\somewhere

 Output: <repo>\artifacts\YouTubeMusic-<version>.lyraplugin
#>
param([string]$Out = "")
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repo = Split-Path (Split-Path $here -Parent) -Parent
if (-not $Out) { $Out = Join-Path $repo "artifacts" }
New-Item -ItemType Directory -Path $Out -Force | Out-Null
$version = (Get-Content (Join-Path $here "plugin.json") -Raw | ConvertFrom-Json).version
$zip = Join-Path $Out "YouTubeMusic-$version.zip"
$package = Join-Path $Out "YouTubeMusic-$version.lyraplugin"
Remove-Item $zip, $package -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $here "plugin.json"), (Join-Path $here "bridge.js"), (Join-Path $here "icon.png"), (Join-Path $here "README.md") -DestinationPath $zip -CompressionLevel Optimal
Move-Item $zip $package
Write-Host "== $package" -ForegroundColor Green
