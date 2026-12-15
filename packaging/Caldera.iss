; Per-user installer for Caldera only. Basalt, Python, CUDA and models are never bundled or touched.
; Built by packaging\build.ps1, which passes AppVersion and SourceDir.

[Setup]
AppId={{6D0B7C1E-2C55-4F0B-9C39-5B8E6C6D1A47}
AppName=Caldera
AppVersion={#AppVersion}
AppPublisher=Caldera project
DefaultDirName={localappdata}\Programs\Caldera
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
LicenseFile={#SourceDir}\LICENSE
UninstallDisplayIcon={app}\Caldera.exe
OutputBaseFilename=Caldera-{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Never close a running Caldera (and with it Basalt) behind the user's back.
CloseApplications=no

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Caldera"; Filename: "{app}\Caldera.exe"; WorkingDir: "{app}"

[UninstallDelete]
; The opt-in "start with Windows" shortcut would otherwise point at a missing program.
Type: files; Name: "{userstartup}\Caldera.lnk"

[Run]
Filename: "{app}\Caldera.exe"; Description: "Open Caldera"; Flags: nowait postinstall skipifsilent unchecked

[Code]
function Running(): Boolean;
begin
  Result := CheckForMutexes('Local\Caldera-' + GetUserNameString);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if Running() then
    Result := 'Caldera is running. Choose "Stop and Exit" in its notification area menu, then try again.';
end;

function InitializeUninstall(): Boolean;
begin
  Result := not Running();
  if not Result then
    SuppressibleMsgBox('Caldera is running. Choose "Stop and Exit" in its notification area menu, then try again.', mbError, MB_OK, IDOK);
end;
