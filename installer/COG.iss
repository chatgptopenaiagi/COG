#define MyAppVersion "3.0.0"
#ifndef Payload
  #define Payload "..\artifacts\publish-3.0.0"
#endif
[Setup]
AppId={code:ApplicationId}
AppName=COG
AppVersion={#MyAppVersion}
AppPublisher=COG contributors
AppPublisherURL=https://github.com/chatgptopenaiagi/COG
DefaultDirName={localappdata}\Programs\COG
DefaultGroupName=COG
DisableProgramGroupPage=yes
UsePreviousLanguage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\artifacts\release
OutputBaseFilename=COG-Setup-{#MyAppVersion}-win-x64
SetupIconFile=..\src\COG\cog.ico
UninstallDisplayIcon={app}\COG.exe
VersionInfoVersion={#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
RestartIfNeededByRun=no
UninstallDisplayName=COG {#MyAppVersion} — Adaptive Guardian Engineering Edition
VersionInfoProductName=COG Adaptive Guardian
VersionInfoDescription=COG independent Windows companion installer
[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\{code:ShortcutName}"; Filename: "{app}\COG.exe"
Name: "{autodesktop}\{code:ShortcutName}"; Filename: "{app}\COG.exe"
[Run]
Filename: "{app}\COG.exe"; Description: "Open COG"; Flags: nowait postinstall skipifsilent
; Intentionally no UninstallDelete: user-owned Codex homes, vault and browser profile are retained.

[Code]
const
  LegacyDebugger = 'mscordaccore_amd64_amd64_10.0.1526.53008.dll';
  LegacySHA256 = '3eb536b8bd054c0b4a19332d25ffc90787f307b0367bae4dc222417d8107d247';
var
  UpgradingLegacy: Boolean;

function ValidationId: String;
begin
  Result := ExpandConstant('{param:COGVALIDATION|}');
end;

function ApplicationId(Param: String): String;
begin
  Result := '{7753BE22-A4DA-4C3F-A471-2D6DC2B984F3}';
  if ValidationId <> '' then Result := Result + '-validation-' + ValidationId;
end;

function ShortcutName(Param: String): String;
begin
  Result := 'COG';
  if ValidationId <> '' then Result := 'COG Validation ' + ValidationId;
end;

function InitializeSetup: Boolean;
var
  Id, Target, Expected: String;
  I: Integer;
begin
  Result := True;
  Id := ValidationId;
  if Id = '' then Exit;
  Result := Length(Id) = 32;
  for I := 1 to Length(Id) do
    if Pos(Id[I], '0123456789abcdef') = 0 then Result := False;
  Expected := ExpandConstant('{localappdata}\COG-Validation\') + Id;
  Target := ExpandConstant('{param:DIR|}');
  Result := Result and (CompareText(Target, Expected) = 0);
  if not Result then MsgBox('Validation setup requires a unique ID and its separate COG-Validation directory.', mbError, MB_OK);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  CurrentFile, PreviousVersion: String;
  Existing: TFileStream;
begin
  Result := '';
  UpgradingLegacy := False;
  CurrentFile := ExpandConstant('{app}\COG.exe');
  if FileExists(CurrentFile) then begin
    UpgradingLegacy := GetVersionNumbersString(CurrentFile, PreviousVersion) and (PreviousVersion = '2.0.0.0');
    try
      Existing := TFileStream.Create(CurrentFile, fmOpenReadWrite or fmShareExclusive);
      Existing.Free;
    except
      Result := 'COG cannot replace the existing application. Close that copy of COG and check folder access. Your Codex sessions can stay open.';
      Exit;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  OldFile: String;
begin
  // Only after a successful upgrade. Preserve modified or unrecognized files.
  if (CurStep <> ssDone) or not UpgradingLegacy then Exit;
  OldFile := AddBackslash(ExpandConstant('{app}')) + LegacyDebugger;
  if not FileExists(OldFile) then Exit;
  try
    if CompareText(GetSHA256OfFile(OldFile), LegacySHA256) = 0 then begin
      if not DeleteFile(OldFile) then Log('The previous debugging library is still in use and was retained.');
    end else Log('The previous debugging library changed and was retained.');
  except
    Log('The previous debugging library could not be verified and was retained.');
  end;
end;

