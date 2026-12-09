<#
 Builds everything and (optionally) the installer.

   powershell -ExecutionPolicy Bypass -File build.ps1                 # app + Media Center + plugin + installer
   powershell -ExecutionPolicy Bypass -File build.ps1 -SkipInstaller  # app + plugin only
   powershell -ExecutionPolicy Bypass -File build.ps1 -Version 2.0.1

 Needs: .NET 8 SDK (and internet for NuGet + the MusicBee interface file), Inno Setup 6.3+ for the installer.
 Output: artifacts\app, artifacts\plugin\mb_HtpcBridge.dll, artifacts\Lyra-Atlas-Setup-<version>.exe
#>
param(
    [string]$Version = "2.36.0",
    [switch]$SkipInstaller
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$art = Join-Path $root "artifacts"
if (Test-Path $art) { Remove-Item $art -Recurse -Force }
New-Item -ItemType Directory -Path "$art\app", "$art\plugin" | Out-Null

# ---- App (self-contained: the user does not need to install .NET)
Write-Host "== Building the app" -ForegroundColor Cyan
$appLog = Join-Path $root "build-app.log"
dotnet publish "$root\app\HtpcPlayer.csproj" -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:DebugType=none -p:PublishSingleFile=false -o "$art\app" 2>&1 | Tee-Object -FilePath $appLog
if ($LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "== Build errors (full log: $appLog)" -ForegroundColor Red
    Select-String -Path $appLog -Pattern ': error ' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    throw "App build failed"
}

# ---- Atlas: the same app built with MOVIES (Atlas.exe, own icon, own settings and library). Published into the
#      same folder: it shares the .NET runtime, VLC, themes, icon packs and languages with Music Player.
Write-Host "== Building Media Center" -ForegroundColor Cyan
$moviesLog = Join-Path $root "build-movies.log"
dotnet publish "$root\app\HtpcPlayer.csproj" -c Release -r win-x64 --self-contained true -p:MoviesBuild=true `
    -p:Version=$Version -p:DebugType=none -p:PublishSingleFile=false -o "$art\app" 2>&1 | Tee-Object -FilePath $moviesLog
if ($LASTEXITCODE -ne 0) {
    Write-Host ""
    Write-Host "== Build errors (full log: $moviesLog)" -ForegroundColor Red
    Select-String -Path $moviesLog -Pattern ': error ' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    throw "Media Center build failed"
}

# ---- The control API's guide: inside the apps' folder (Docs\Control API.md, from the project) and beside the artifacts
Copy-Item "$root\docs\control-api.md" "$art\Control API.md" -Force
if (-not (Test-Path "$art\app\Docs\Control API.md")) {
    New-Item -ItemType Directory -Path "$art\app\Docs" -Force | Out-Null
    Copy-Item "$root\docs\control-api.md" "$art\app\Docs\Control API.md" -Force
}

# ---- Plugin (.NET Framework 4.8). MusicBeeInterface.cs is MusicBee's own plugin API file; it is downloaded, not stored in this repo.
Write-Host "== Building the plugin" -ForegroundColor Cyan
$mbi = Join-Path $root "plugin\MusicBeeInterface.cs"
if (-not (Test-Path $mbi)) {
    $url = "https://github.com/iSplasher/musicbee-plugin/raw/refs/heads/master/plugin/MusicBeeInterface.cs"
    Write-Host "Downloading MusicBeeInterface.cs from $url"
    Invoke-WebRequest -Uri $url -OutFile $mbi
}
dotnet build "$root\plugin\HtpcBridge.csproj" -c Release -p:Version=$Version
if ($LASTEXITCODE -ne 0) { throw "Plugin build failed" }
Copy-Item "$root\plugin\bin\mb_HtpcBridge.dll" "$art\plugin\" -Force

# ---- Installer
if (-not $SkipInstaller) {
    Write-Host "== Building the installer" -ForegroundColor Cyan
    $iscc = @(
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
    if (-not $iscc) { throw "Inno Setup 6 not found. Install it from https://jrsoftware.org/isinfo.php or run with -SkipInstaller." }
    & $iscc "/DAppVersion=$Version" "$root\installer\HtpcPlayer.iss"
    if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
    Write-Host "Installer: $art\Lyra-Atlas-Setup-$Version.exe" -ForegroundColor Green
}
else {
    Write-Host "Done. App: $art\app   Plugin: $art\plugin\mb_HtpcBridge.dll" -ForegroundColor Green
}
