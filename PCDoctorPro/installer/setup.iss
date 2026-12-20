; PC Doctor Pro — Inno Setup installer script.
; Requires Inno Setup 6.x (https://jrsoftware.org/isinfo.php).
; Build the portable publish first: scripts\publish.ps1 (output in artifacts\publish\win-x64\app).

#define MyAppName "PC Doctor Pro"
#define MyAppExe "PCDoctorPro.exe"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "PC Doctor Pro"
#define PublishDir "..\artifacts\publish\win-x64\app"

[Setup]
AppId={{8F3A2C41-7B1E-4D9A-9E2F-PCD0CT0RPR0}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\PCDoctorPro
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=PCDoctorPro-Setup-{#MyAppVersion}
SetupIconFile=..\src\PCDoctorPro.App\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#MyAppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "keepdata"; Description: "Keep diagnostic history and settings on uninstall"; GroupDescription: "Data"; Flags: checkedonce

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; User data in %AppData%\PCDoctorPro is removed only if the user opted out of keeping it.
Type: filesandordirs; Name: "{userappdata}\PCDoctorPro"; Check: not KeepDataChecked

[Code]
function KeepDataChecked(): Boolean;
begin
  Result := WizardIsTaskSelected('keepdata');
end;
