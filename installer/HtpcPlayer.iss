; HTPC Player - installer (Inno Setup 6.3 or newer)
; Build with:  powershell -ExecutionPolicy Bypass -File build.ps1      (does everything)
; or just this script after build.ps1 -SkipInstaller:  ISCC installer\HtpcPlayer.iss

#define AppName "HTPC Player"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppExe "HtpcPlayer.exe"
#define PluginDll "mb_HtpcBridge.dll"

[Setup]
AppId={{ACD2B927-2815-468F-B6EC-03574515EDBC}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=HTPC Player
DefaultDirName={autopf}\HtpcPlayer
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\artifacts
OutputBaseFilename=HtpcPlayer-Setup-{#AppVersion}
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

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Start {#AppName} when I sign in to Windows"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Components: app; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\plugin\{#PluginDll}"; DestDir: "{code:PluginsDir}"; Components: plugin; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Components: app
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "HtpcPlayer"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart; Flags: uninsdeletevalue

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
