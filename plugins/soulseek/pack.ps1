<#
 Builds the Soulseek plugin and packs it as a .lyraplugin (a zip Lyra installs with a double-click).

   powershell -ExecutionPolicy Bypass -File plugins\soulseek\pack.ps1
   powershell -ExecutionPolicy Bypass -File plugins\soulseek\pack.ps1 -Out C:\somewhere

 Needs: .NET 8 SDK, internet (NuGet; the GPL's text the first time).
 Output: <repo>\artifacts\Soulseek-<version>.lyraplugin
#>
param(
    [string]$Out = "",
    [string]$SignThumbprint = $env:LYRA_SIGN_THUMBPRINT,   # optional: signs LyraSoulseek.exe (see build.ps1)
    [string]$TimestampUrl = "http://time.certum.pl"
)
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repo = Split-Path (Split-Path $here -Parent) -Parent
if (-not $Out) { $Out = Join-Path $repo "artifacts" }
New-Item -ItemType Directory -Path $Out -Force | Out-Null

# the version: plugin.json's (the program's own follows it)
$manifest = Get-Content (Join-Path $here "plugin.json") -Raw | ConvertFrom-Json
$version = $manifest.version
Write-Host "== Soulseek plugin $version" -ForegroundColor Cyan

$stage = Join-Path ([IO.Path]::GetTempPath()) ("lyra-soulseek-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path "$stage\bin" -Force | Out-Null
try {
    $log = Join-Path $repo "build-soulseek.log"
    dotnet publish (Join-Path $here "LyraSoulseek.csproj") -c Release -p:Version=$version -o "$stage\bin" 2>&1 | Tee-Object -FilePath $log
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "== Build errors (full log: $log)" -ForegroundColor Red
        Select-String -Path $log -Pattern ': error ' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        throw "Soulseek plugin build failed"
    }
    # (one file is all it needs: anything else the publish left is dropped)
    Get-ChildItem "$stage\bin" -File | Where-Object { $_.Name -ne "LyraSoulseek.exe" } | Remove-Item -Force
    if ($SignThumbprint) {
        $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
        if (-not $signtool) { throw "signtool.exe not found (Windows SDK)" }
        & $signtool sign /sha1 $SignThumbprint /fd sha256 /tr $TimestampUrl /td sha256 /d "Lyra Soulseek plugin" "$stage\bin\LyraSoulseek.exe"
        if ($LASTEXITCODE -ne 0) { throw "Signing failed" }
    }

    Copy-Item (Join-Path $here "plugin.json") $stage
    Copy-Item (Join-Path $here "README.md") $stage

    # the GPL-3.0's text (Soulseek.NET's license, and so the plugin's): kept beside this script after the first download
    $gpl = Join-Path $here "LICENSE.txt"
    if (-not (Test-Path $gpl)) {
        Write-Host "Downloading the GPL-3.0's text"
        Invoke-WebRequest -Uri "https://www.gnu.org/licenses/gpl-3.0.txt" -OutFile $gpl
    }
    Copy-Item $gpl $stage

    $zip = Join-Path $Out "Soulseek-$version.zip"
    $package = Join-Path $Out "Soulseek-$version.lyraplugin"
    Remove-Item $zip, $package -Force -ErrorAction SilentlyContinue
    Compress-Archive -Path "$stage\*" -DestinationPath $zip -CompressionLevel Optimal
    Move-Item $zip $package
    $size = [Math]::Round((Get-Item $package).Length / 1MB, 1)
    Write-Host "== $package ($size MB)" -ForegroundColor Green
}
finally {
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
}
