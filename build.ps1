<#
 Builds everything and (optionally) the installer.

   powershell -ExecutionPolicy Bypass -File build.ps1                 # app + Media Center + plugin + installer
   powershell -ExecutionPolicy Bypass -File build.ps1 -SkipInstaller  # app + plugin only
   powershell -ExecutionPolicy Bypass -File build.ps1 -Version 2.0.1

 Needs: .NET 8 SDK (and internet for NuGet + the MusicBee interface file), Inno Setup 6.3+ for the installer.
 Output: artifacts\app, artifacts\plugin\mb_HtpcBridge.dll, artifacts\Lyra-Atlas-Setup-<version>.exe,
         artifacts\Soulseek-<version>.lyraplugin, artifacts\MediaServer-<version>.lyraplugin (released on their own;
         -SkipPlugins leaves them out), artifacts\YouTube-Music-Videos-<version>.lyraplugin
#>
param(
    [string]$Version = "2.38.0",
    [switch]$SkipInstaller,
    [switch]$SkipPlugins,
    [switch]$SkipAndroid,
    # Code signing (optional): the certificate's thumbprint in Windows' certificate store (a Certum SimplySign or other
    # Authenticode certificate). Also read from $env:LYRA_SIGN_THUMBPRINT. Nothing is signed without one.
    [string]$SignThumbprint = $env:LYRA_SIGN_THUMBPRINT,
    [string]$TimestampUrl = "http://time.certum.pl"
)
$ErrorActionPreference = "Stop"

# Signs files with the certificate given (signtool from the Windows SDK); does nothing without a certificate.
function Sign-Files([string[]]$files) {
    if (-not $SignThumbprint) { return }
    $files = $files | Where-Object { $_ -and (Test-Path $_) }
    if (-not $files) { return }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (-not $signtool) { throw "signtool.exe not found: install the Windows SDK, or build without -SignThumbprint" }
    Write-Host "== Signing $($files.Count) file(s)" -ForegroundColor Cyan
    & $signtool sign /sha1 $SignThumbprint /fd sha256 /tr $TimestampUrl /td sha256 /d "Lyra" $files
    if ($LASTEXITCODE -ne 0) { throw "Signing failed" }
}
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

# ---- The YouTube music videos plugin: it comes with Lyra (app\Plugins\youtube), and as a file of its own to keep
$yt = Get-Content "$root\app\Plugins\youtube\plugin.json" -Raw | ConvertFrom-Json
$ytPackage = Join-Path $art "YouTube-Music-Videos-$($yt.version).lyraplugin"
Remove-Item $ytPackage -Force -ErrorAction SilentlyContinue
Compress-Archive -Path "$root\app\Plugins\youtube" -DestinationPath "$art\youtube.zip" -Force
Move-Item "$art\youtube.zip" $ytPackage -Force

# ---- Lyra's own plugins, released on their own (.lyraplugin packages): Soulseek, the media server
if (-not $SkipPlugins) {
    & "$root\plugins\soulseek\pack.ps1" -Out $art -SignThumbprint $SignThumbprint -TimestampUrl $TimestampUrl
    & "$root\plugins\server\pack.ps1" -Out $art -SignThumbprint $SignThumbprint -TimestampUrl $TimestampUrl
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

# ---- Lyra Remote (the Android app), bundled: the installer puts it in the app's Remote folder, and the phone remote
#      offers it at http://<this PC>:8977/remote.apk. Needs Java 17 and the Android SDK (ANDROID_HOME); skipped without.
if (-not $SkipAndroid) {
    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } elseif ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT } else { $null }
    $hasLocal = Test-Path "$root\android\local.properties"
    $hasJava = $env:JAVA_HOME -or (Get-Command java -ErrorAction SilentlyContinue)
    if (($sdk -or $hasLocal) -and $hasJava) {
        Write-Host "== Building Lyra Remote (Android)" -ForegroundColor Cyan
        Push-Location "$root\android"
        try {
            & .\gradlew.bat assembleRelease --no-daemon
            if ($LASTEXITCODE -ne 0) { throw "Lyra Remote build failed" }
        }
        finally { Pop-Location }
        $apk = Get-ChildItem "$root\android\app\build\outputs\apk\release\*.apk" | Select-Object -First 1
        if ($apk) {
            New-Item -ItemType Directory -Path "$art\app\Remote" -Force | Out-Null
            Copy-Item $apk.FullName "$art\app\Remote\Lyra-Remote.apk" -Force
            Copy-Item $apk.FullName "$art\Lyra-Remote.apk" -Force
            Write-Host "Lyra Remote: $art\Lyra-Remote.apk" -ForegroundColor Green
        }
    }
    else {
        Write-Host "== Lyra Remote skipped (needs Java 17 and the Android SDK; -SkipAndroid hides this)" -ForegroundColor Yellow
    }
}

Sign-Files @("$art\app\Lyra.exe", "$art\app\Lyra.dll", "$art\app\Atlas.exe", "$art\app\Atlas.dll", "$art\plugin\mb_HtpcBridge.dll")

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
    Sign-Files @("$art\Lyra-Atlas-Setup-$Version.exe")
    Write-Host "Installer: $art\Lyra-Atlas-Setup-$Version.exe" -ForegroundColor Green
}
else {
    Write-Host "Done. App: $art\app   Plugin: $art\plugin\mb_HtpcBridge.dll" -ForegroundColor Green
}
