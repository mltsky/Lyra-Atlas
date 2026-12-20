# Building from source

## You need

- Windows 10/11, **.NET 8 SDK**.
- Internet for NuGet packages and for one MusicBee file (below).
- **Inno Setup 6.3 or newer** only if you want the installer.

## One command

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This will:

1. `dotnet publish` the app (self-contained, win-x64) into `artifacts\app`.
2. Download MusicBee's `MusicBeeInterface.cs` into `plugin\` if it is missing (it is MusicBee's own plugin API file, so it is not stored in this repo) and build the plugin (.NET Framework 4.8) to `artifacts\plugin\mb_HtpcBridge.dll`.
3. Compile the installer to `artifacts\HtpcPlayer-Setup-<version>.exe`.

Options: `-Version 1.0.1` (without it, the version in `app/HtpcPlayer.csproj` is used), `-SkipInstaller` (skip step 3), `-SkipPlugins`, `-SkipAndroid`. The logs are next to the script: `build-app.log`, `build-movies.log`, `build-plugins.log` (every plugin: Soulseek, media server, YouTube Music, Spotify) and `build-android.log` (Lyra Remote). Send them when something fails.

## Pieces separately

```powershell
dotnet build app\HtpcPlayer.csproj -c Release
dotnet build plugin\HtpcBridge.csproj -c Release -p:MusicBeePluginsDir="C:\Program Files (x86)\MusicBee\Plugins"   # copies the DLL for you
```

(Close MusicBee while copying; `Program Files` may need an administrator terminal.)

## Project notes

- **App** (`app/`): WPF, `net8.0-windows10.0.19041.0` (the Windows SDK projection is used for the Windows media overlay). Themes, icon packs and languages are copied beside the exe as loose files. Languages live in `Languages\{en,pt-BR,es}.json` and must keep the same set of keys.
- **Plugin** (`plugin/`): `net48`, assembly name `mb_HtpcBridge` (MusicBee only loads DLLs starting with `mb_`). The test page `test-client.html` is embedded in the DLL.
- The version is `1.0.0` in `app/HtpcPlayer.csproj`, `plugin/HtpcBridge.csproj`, `plugin/Plugin.cs` (the `about.Version*` fields and the two `plugin_version` strings), `app/MainWindow.xaml.cs` (`BuildId`) and `installer/HtpcPlayer.iss` (default). `build.ps1 -Version` overrides the file/installer versions. The app expects plugin ≥ 1.0.0 (`MinPluginVersion` in `app/MainWindow.Features.cs`).

## Security advisories on dependencies

Pictures that come from the internet (artist photos, downloaded covers) are read with Windows' own codecs through `app/Core/SafeDecoder.cs`. ImageSharp was used before 2.27.0 and removed: its fixed versions (3.2 and 4.x) need a Six Labors license key to build.

## Status of this release

The 1.0 code was written without being compiled in the authoring environment. Build it, run it, and fix anything the compiler or a first run turns up before tagging a release.

## Committing to GitHub

`tools\commit.cmd` (or `tools\commit.ps1` in PowerShell) commits everything and pushes it to
[mltsky/Lyra-Atlas](https://github.com/mltsky/Lyra-Atlas): `-Message "…"` for your own message (default: "Lyra & Atlas
<version>"), `-Tag` to tag the version too. The first push asks you to sign in to GitHub (Git Credential Manager, part of
Git for Windows).
