; Lyra & Atlas - installer (Inno Setup 6.3 or newer)
; Build with:  powershell -ExecutionPolicy Bypass -File build.ps1      (does everything)
; or just this script after build.ps1 -SkipInstaller:  ISCC installer\HtpcPlayer.iss

#define AppName "Lyra"
#define MoviesName "Atlas"
#define MoviesExe "Atlas.exe"
#ifndef AppVersion
  #define AppVersion "2.70.0"
#endif
#define AppExe "Lyra.exe"
#define PluginDll "mb_HtpcBridge.dll"

[Setup]
; (Explorer told the file types changed, for "Open with Lyra")
ChangesAssociations=yes
AppId={{ACD2B927-2815-468F-B6EC-03574515EDBC}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Lyra
DefaultDirName={autopf}\HtpcPlayer
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\artifacts
OutputBaseFilename=Lyra-Atlas-Setup-{#AppVersion}
SetupIconFile=..\app\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per-user by default (no admin needed); the user can pick "all users" in the first dialog.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Components]
Name: "app"; Description: "{#AppName}"; Types: full compact custom; Flags: fixed
Name: "plugin"; Description: "HTPC Bridge (MusicBee plugin)"; Types: full custom
Name: "movies"; Description: "{#MoviesName} (movies, TV shows, anime and DVDs)"; Types: full custom

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Start {#AppName} when I sign in to Windows (hidden in the tray)"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostartmovies"; Description: "Start {#MoviesName} when I sign in to Windows (hidden in the tray)"; GroupDescription: "{cm:AdditionalIcons}"; Components: movies; Flags: unchecked

[InstallDelete]
; HTPC Player and HTPC Movies were renamed Music Player (MusicPlayer.exe) and Media Center (MediaCenter.exe): the old
; programs and shortcuts go. The settings and libraries stay where they were (%AppData%\HtpcPlayer, %AppData%\HtpcMovies).
Type: files; Name: "{app}\HtpcPlayer.exe"
Type: files; Name: "{app}\HtpcPlayer.dll"
Type: files; Name: "{app}\HtpcPlayer.deps.json"
Type: files; Name: "{app}\HtpcPlayer.runtimeconfig.json"
Type: files; Name: "{app}\HtpcMovies.exe"
Type: files; Name: "{app}\HtpcMovies.dll"
Type: files; Name: "{app}\HtpcMovies.deps.json"
Type: files; Name: "{app}\HtpcMovies.runtimeconfig.json"
Type: files; Name: "{autoprograms}\HTPC Player.lnk"
Type: files; Name: "{autoprograms}\HTPC Movies.lnk"
Type: files; Name: "{autodesktop}\HTPC Player.lnk"
; Music Player and Media Center were renamed Lyra (Lyra.exe) and Atlas (Atlas.exe): the same clean-up
Type: files; Name: "{app}\MusicPlayer.exe"
Type: files; Name: "{app}\MusicPlayer.dll"
Type: files; Name: "{app}\MusicPlayer.deps.json"
Type: files; Name: "{app}\MusicPlayer.runtimeconfig.json"
Type: files; Name: "{app}\MediaCenter.exe"
Type: files; Name: "{app}\MediaCenter.dll"
Type: files; Name: "{app}\MediaCenter.deps.json"
Type: files; Name: "{app}\MediaCenter.runtimeconfig.json"
Type: files; Name: "{autoprograms}\Music Player.lnk"
Type: files; Name: "{autoprograms}\Media Center.lnk"
Type: files; Name: "{autodesktop}\Music Player.lnk"

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Components: app; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\plugin\{#PluginDll}"; DestDir: "{code:PluginsDir}"; Components: plugin; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Components: app
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{autoprograms}\{#MoviesName}"; Filename: "{app}\{#MoviesExe}"; Components: movies

[Registry]
; the old name's start-up entry (it pointed to HtpcPlayer.exe)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "HtpcPlayer"; Flags: deletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "MusicPlayer"; Flags: deletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "MediaCenter"; Flags: deletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Lyra"; ValueData: """{app}\{#AppExe}"" --tray"; Tasks: autostart; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Atlas"; ValueData: """{app}\{#MoviesExe}"" --tray"; Tasks: autostartmovies; Flags: uninsdeletevalue
; "Open with Lyra": Explorer lists Lyra for songs (and playlists, folders); "Play with Lyra" / "Add to Lyra's queue" in their menu
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio"; ValueType: string; ValueName: ""; ValueData: "{#AppName} audio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\shell"; ValueType: string; ValueName: ""; ValueData: "open"
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\shell\open"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\shell\enqueue"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Add to {#AppName}'s queue"
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\shell\enqueue"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"
Root: HKCU; Subkey: "Software\Classes\Lyra.Audio\shell\enqueue\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" --enqueue ""%1"""
; Lyra's add-on packages (.lyraplugin, .lyraaddon): a double-click installs them
Root: HKCU; Subkey: "Software\Classes\.lyraplugin"; ValueType: string; ValueName: ""; ValueData: "Lyra.Addon"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.lyraaddon"; ValueType: string; ValueName: ""; ValueData: "Lyra.Addon"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Lyra.Addon"; ValueType: string; ValueName: ""; ValueData: "{#AppName} add-on"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Lyra.Addon\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\Lyra.Addon\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.play"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Play with {#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.play"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.play"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.play\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.enqueue"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Add to {#AppName}'s queue"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.enqueue"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.enqueue"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\audio\shell\Lyra.enqueue\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" --enqueue ""%1"""
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Lyra.play"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Play with {#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Lyra.play"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Lyra.play\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".mp3"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.mp3\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".flac"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.flac\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".m4a"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.m4a\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".aac"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.aac\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".ogg"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.ogg\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".oga"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.oga\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".opus"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.opus\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".wma"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.wma\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".wav"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.wav\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".aif"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.aif\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".aiff"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.aiff\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".ape"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.ape\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".wv"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.wv\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".mpc"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.mpc\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".dsf"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.dsf\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".m3u"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.m3u\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".m3u8"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.m3u8\OpenWithProgids"; ValueType: string; ValueName: "Lyra.Audio"; ValueData: ""; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  MusicBeePage: TInputDirWizardPage;

// Looks for MusicBee in the usual places (installed or portable-in-Program-Files).
function FindMusicBee(): String;
var
  Candidates: array of String;
  I: Integer;
begin
  Result := '';
  SetArrayLength(Candidates, 6);
  Candidates[0] := ExpandConstant('{autopf}\MusicBee');
  Candidates[1] := ExpandConstant('{autopf32}\MusicBee');
  Candidates[2] := ExpandConstant('{pf}\MusicBee');
  Candidates[3] := ExpandConstant('{localappdata}\Programs\MusicBee');
  Candidates[4] := ExpandConstant('{userdocs}\MusicBee');
  Candidates[5] := 'C:\MusicBee';
  for I := 0 to GetArrayLength(Candidates) - 1 do
    if FileExists(Candidates[I] + '\MusicBee.exe') then
    begin
      Result := Candidates[I];
      Exit;
    end;
end;

procedure InitializeWizard();
var
  Found: String;
begin
  MusicBeePage := CreateInputDirPage(wpSelectComponents,
    'MusicBee location',
    'Where is MusicBee installed?',
    'Select the folder that contains MusicBee.exe. The HTPC Bridge plugin is copied to its "Plugins" folder.' + #13#10 +
    'Close MusicBee before continuing.',
    False, '');
  MusicBeePage.Add('');
  Found := FindMusicBee();
  if Found = '' then Found := ExpandConstant('{autopf32}\MusicBee');
  MusicBeePage.Values[0] := Found;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if PageID = MusicBeePage.ID then
    Result := not WizardIsComponentSelected('plugin');
end;

function PluginsDir(Param: String): String;
begin
  Result := MusicBeePage.Values[0] + '\Plugins';
end;

function CanWriteTo(Dir: String): Boolean;
var
  Probe: String;
begin
  Result := False;
  if not ForceDirectories(Dir) then Exit;
  Probe := Dir + '\.htpc_write_test';
  Result := SaveStringToFile(Probe, 'x', False);
  if Result then DeleteFile(Probe);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = MusicBeePage.ID) and WizardIsComponentSelected('plugin') then
  begin
    if not FileExists(MusicBeePage.Values[0] + '\MusicBee.exe') then
    begin
      if MsgBox('MusicBee.exe was not found in this folder. Install the plugin here anyway?', mbConfirmation, MB_YESNO) = IDNO then
        Result := False;
    end;
    if Result and not CanWriteTo(MusicBeePage.Values[0] + '\Plugins') then
    begin
      MsgBox('Setup cannot write to ' + MusicBeePage.Values[0] + '\Plugins.' + #13#10 +
             'Run the installer again and choose "Install for all users" (administrator), or pick another folder.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Data := ExpandConstant('{userappdata}\HtpcPlayer');
    if DirExists(Data) then
      if MsgBox('Also delete your settings, covers and artist images?' + #13#10 + Data, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(Data, True, True, True);
  end;
end;
