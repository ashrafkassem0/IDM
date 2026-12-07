; Single-file installer for Internet Download Manager.
; Build it with scripts\build-installer.ps1. The payload directory is produced
; by that script and is not part of the source tree.

#define AppName "Internet Download Manager"
#ifndef AppVersion
#define AppVersion "1.0.0"
#endif
#define Payload "..\artifacts\installer\payload"

[Setup]
AppId={{A7E3C1B4-6F2D-4A91-9C5E-1D8B0E4F6A27}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion=1.0.0.0
VersionInfoProductName={#AppName}
VersionInfoDescription=Internet Download Manager Setup
DefaultDirName={code:GetDefaultDir}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=InternetDownloadManager-Setup
SetupIconFile=..\src\Idm.App\Assets\app.ico
UninstallDisplayIcon={app}\Idm.App.exe
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
MinVersion=10.0
AppMutex=Local\Idm.SingleInstance
SetupMutex=InternetDownloadManager-Setup
CloseApplications=yes
CloseApplicationsFilter=Idm.App.exe,Idm.Host.exe,Idm.Cli.exe
RestartApplications=no

[Languages]
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.db,*.sqlite,secret"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\Idm.App.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\Idm.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; HKA is HKCU for a per-user install and HKLM when the user chooses all users.
Root: HKA; Subkey: "Software\Google\Chrome\NativeMessagingHosts\com.idm.manager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\com.idm.host.json"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Edge\NativeMessagingHosts\com.idm.manager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\com.idm.host.json"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Opera Software\Opera Stable\NativeMessagingHosts\com.idm.manager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\com.idm.host.json"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Mozilla\NativeMessagingHosts\com.idm.manager.host"; ValueType: string; ValueName: ""; ValueData: "{app}\com.idm.host.json"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\Idm.App.exe"; ValueType: string; ValueName: ""; ValueData: "{app}\Idm.App.exe"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\Idm.App.exe"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\Idm.App.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
function GetDefaultDir(Param: string): string;
begin
  if IsAdminInstallMode then
    Result := ExpandConstant('{autopf}\Internet Download Manager')
  else
    Result := ExpandConstant('{localappdata}\Programs\Internet Download Manager');
end;

function JsonEscape(const Value: string): string;
var
  I: Integer;
begin
  Result := '';
  for I := 1 to Length(Value) do
  begin
    if Value[I] = '\' then
      Result := Result + '\\'
    else if Value[I] = '"' then
      Result := Result + '\"'
    else
      Result := Result + Value[I];
  end;
end;

procedure WriteNativeHostManifest;
var
  HostExe, Manifest: string;
  Lines: TArrayOfString;
begin
  HostExe := ExpandConstant('{app}\Idm.Host.exe');
  Manifest := ExpandConstant('{app}\com.idm.host.json');
  SetArrayLength(Lines, 12);
  Lines[0] := '{';
  Lines[1] := '    "name": "com.idm.manager.host",';
  Lines[2] := '    "description": "Internet Download Manager native messaging host",';
  Lines[3] := '    "path": "' + JsonEscape(HostExe) + '",';
  Lines[4] := '    "type": "stdio",';
  Lines[5] := '    "allowed_origins": [';
  Lines[6] := '        "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"';
  Lines[7] := '    ],';
  Lines[8] := '    "allowed_extensions": [';
  Lines[9] := '        "idm@idm.local"';
  Lines[10] := '    ]';
  Lines[11] := '}';
  if not SaveStringsToUTF8FileWithoutBOM(Manifest, Lines, False) then
    RaiseException('Could not write the native messaging host manifest.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if not FileExists(ExpandConstant('{app}\Idm.App.exe')) then
      RaiseException('Idm.App.exe was not installed.');
    WriteNativeHostManifest;
  end;
end;
