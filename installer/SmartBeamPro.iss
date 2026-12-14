; Inno Setup 6 script — AutoDCL SmartBeam Pro
; Build: scripts\build-release.ps1  (publishes the exe, then runs ISCC with this script)
#define AppName "AutoDCL SmartBeam Pro"
#define AppVersion "0.1.3"
#define AppExe "AutoDCL-SmartBeam-Pro.exe"
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

[Setup]
AppId={{6C1F2E4B-8A7D-4C55-9E2A-5B0D3F1A9C11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion} (preliminary engineering prototype)
AppPublisher=AutoDCL
DefaultDirName={autopf}\AutoDCL\SmartBeam Pro
DefaultGroupName=AutoDCL
DisableProgramGroupPage=yes
OutputDir=..\artifacts
OutputBaseFilename=AutoDCL-SmartBeam-Pro-Setup-{#AppVersion}
SetupIconFile=..\assets\brand\smartbeam.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern
LicenseFile=..\LICENSE
InfoBeforeFile=..\installer\README-install.txt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\docs\third-party-licences.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\feasibility-study.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\CALIBRATION.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\VALIDATION.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\user-guide.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\assets\calibration-target\*"; DestDir: "{app}\calibration-target"; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{#AppName} (simulated demo)"; Filename: "{app}\{#AppExe}"; Parameters: "--demo"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

; User data (%LOCALAPPDATA%\AutoDCL\SmartBeamPro) is intentionally NOT removed on uninstall.
