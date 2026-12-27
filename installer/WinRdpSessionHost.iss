#define MyAppName "Win RDP Session Host"
#define MyAppPublisher "li-zhixin"
#define MyAppURL "https://github.com/li-zhixin/win-rdp-session-host"
#define MyAppExeName "WinRdpSessionHost.Cli.exe"

#ifndef MyAppVersion
  #define MyAppVersion "0.0.1"
#endif

#ifndef StageDir
  #define StageDir "..\artifacts\staging\WinRdpSessionHost"
#endif

#ifndef OutputDir
  #define OutputDir "..\artifacts\release"
#endif

[Setup]
AppId={{E6B450D3-6C42-4D0B-A0FB-9249DD6E8DF2}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\WinRdpSessionHost
DisableDirPage=yes
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=WinRdpSessionHost-{#MyAppVersion}-x64-setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=no
RestartApplications=no
SetupLogging=yes
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={uninstallexe}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autorepair"; Description: "Automatically check and repair after Windows updates (recommended)"; GroupDescription: "Additional tasks:"; Flags: checkedonce

[Files]
; Core files are extracted to {tmp} and staged before Setup starts copying.
Source: "{#StageDir}\WinRdpSessionHost.Cli.exe"; Flags: dontcopy noencryption
Source: "{#StageDir}\RDPWrap.dll"; Flags: dontcopy noencryption
Source: "{#StageDir}\RDPWrapOffsetFinder.exe"; Flags: dontcopy noencryption
Source: "{#StageDir}\rdpwrap.base.ini"; Flags: dontcopy noencryption
; Core files already exist after staged install. Other files are copied normally.
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion onlyifdoesntexist recursesubdirs createallsubdirs

[Icons]
Name: "{group}\使用说明"; Filename: "{app}\README.zh-CN.md"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
Type: filesandordirs; Name: "{commonappdata}\WinRdpSessionHost"

[Code]
const
  LogPath = '{commonappdata}\WinRdpSessionHost\install.log';
  StatePath = '{commonappdata}\WinRdpSessionHost\install-state.json';

var
  HadExistingInstallation: Boolean;

function ReadLogTail: String;
var
  Lines: TArrayOfString;
  Index: Integer;
  Collected: Integer;
  Line: String;
  Detail: String;
begin
  Detail := '';
  Collected := 0;
  if LoadStringsFromFile(ExpandConstant(LogPath), Lines) then
  begin
    for Index := GetArrayLength(Lines) - 1 downto 0 do
    begin
      if Collected >= 8 then
        Break;

      Line := Trim(Lines[Index]);
      if (Line = '') or
         (Pos('[EXCEPTION]', Lines[Index]) > 0) or
         (Copy(Line, 1, 3) = 'at ') or
         (Copy(Line, 1, 4) = '--->') or
         (Copy(Line, 1, 1) = '(') or
         (Pos('WinRdpSessionHost.', Line) > 0) or
         (Pos('System.', Line) > 0) or
         (Pos('End of inner exception', Line) > 0) then
        Continue;

      if Detail <> '' then
        Detail := Line + #13#10 + Detail
      else
        Detail := Line;
      Collected := Collected + 1;
    end;
  end;

  if Detail = '' then
    Detail := 'No install.log details were available.';
  Result := Detail;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  CliPath: String;
  ResultCode: Integer;
  Detail: String;
begin
  Result := '';
  CliPath := ExpandConstant('{app}\{#MyAppExeName}');
  HadExistingInstallation := FileExists(CliPath) and FileExists(ExpandConstant(StatePath));

  // An upgrade must unload RDPWrap.dll before Setup replaces the file.
  if HadExistingInstallation then
  begin
    if (not Exec(
          CliPath,
          'uninstall --silent',
          ExpandConstant('{app}'),
          SW_HIDE,
          ewWaitUntilTerminated,
          ResultCode)) or (ResultCode <> 0) then
    begin
      Result := 'Could not prepare the existing installation for upgrade.' + #13#10#13#10 +
        ReadLogTail + #13#10#13#10 +
        'Run "{app}\{#MyAppExeName}" status and retry.';
      Exit;
    end;
  end;

  ForceDirectories(ExpandConstant('{app}'));
  ExtractTemporaryFile('WinRdpSessionHost.Cli.exe');
  ExtractTemporaryFile('RDPWrap.dll');
  ExtractTemporaryFile('RDPWrapOffsetFinder.exe');
  ExtractTemporaryFile('rdpwrap.base.ini');

  if (not CopyFile(
        ExpandConstant('{tmp}\WinRdpSessionHost.Cli.exe'),
        CliPath,
        False)) or
     (not CopyFile(
        ExpandConstant('{tmp}\RDPWrap.dll'),
        ExpandConstant('{app}\RDPWrap.dll'),
        False)) or
     (not CopyFile(
        ExpandConstant('{tmp}\RDPWrapOffsetFinder.exe'),
        ExpandConstant('{app}\RDPWrapOffsetFinder.exe'),
        False)) or
     (not CopyFile(
        ExpandConstant('{tmp}\rdpwrap.base.ini'),
        ExpandConstant('{app}\rdpwrap.base.ini'),
        False)) then
  begin
    Result := 'Could not stage the core files in {app}.';
    Exit;
  end;

  if (not Exec(
        CliPath,
        'install --silent',
        ExpandConstant('{app}'),
        SW_HIDE,
        ewWaitUntilTerminated,
        ResultCode)) or (ResultCode <> 0) then
  begin
    Detail := ReadLogTail;
    Exec(
      CliPath,
      'uninstall --silent',
      ExpandConstant('{app}'),
      SW_HIDE,
      ewWaitUntilTerminated,
      ResultCode);
    if not HadExistingInstallation then
      DelTree(ExpandConstant('{app}'), True, True, True);

    Result :=
      'RDP session host configuration failed and was rolled back.' + #13#10#13#10 + Detail;
    if HadExistingInstallation then
      Result := Result + #13#10#13#10 +
        'Existing files were kept so they can still be removed from Apps & features.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  CliPath: String;
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;

  CliPath := ExpandConstant('{app}\{#MyAppExeName}');

  if WizardIsTaskSelected('autorepair') then
  begin
    if (not Exec(
          CliPath,
          'task install --silent',
          ExpandConstant('{app}'),
          SW_HIDE,
          ewWaitUntilTerminated,
          ResultCode)) or (ResultCode <> 0) then
      MsgBox(
        'The product was installed, but the optional auto-repair task could not be created.',
        mbError,
        MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  CliPath: String;
  ResultCode: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;

  CliPath := ExpandConstant('{app}\{#MyAppExeName}');
  if not FileExists(CliPath) then
    Exit;

  if (not Exec(
        CliPath,
        'uninstall --silent',
        ExpandConstant('{app}'),
        SW_HIDE,
        ewWaitUntilTerminated,
        ResultCode)) or (ResultCode <> 0) then
  begin
    MsgBox(
      'Uninstall was cancelled before any program files were removed because service ' +
      'restoration failed.' + #13#10#13#10 + ReadLogTail,
      mbCriticalError,
      MB_OK);
    Abort;
  end;
end;
