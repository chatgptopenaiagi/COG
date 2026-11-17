#define MyAppVersion "1.0.0"
[Setup]
AppId={{7753BE22-A4DA-4C3F-A471-2D6DC2B984F3}
AppName=COG
AppVersion={#MyAppVersion}
AppPublisher=COG contributors
AppPublisherURL=https://github.com/chatgptopenaiagi/COG
DefaultDirName={localappdata}\Programs\COG
DefaultGroupName=COG
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\artifacts\release
OutputBaseFilename=COG-Setup
SetupIconFile=..\src\COG\cog.ico
UninstallDisplayIcon={app}\COG.exe
VersionInfoVersion={#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\COG"; Filename: "{app}\COG.exe"
Name: "{autodesktop}\COG"; Filename: "{app}\COG.exe"
[Run]
Filename: "{app}\COG.exe"; Description: "Open COG"; Flags: nowait postinstall skipifsilent
; Intentionally no UninstallDelete: user-owned Codex homes, vault and browser profile are retained.
