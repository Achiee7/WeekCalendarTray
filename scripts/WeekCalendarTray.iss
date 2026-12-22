#ifndef AppSource
  #error AppSource must point to the published WeekCalendarTray.exe
#endif
#define AppVersion GetVersionNumbersString(AppSource)
#ifdef TestBuild
  #define AppKey "WeekCalendarTray.SetupTest"
  #define DisplayName "Week Calendar Tray Setup Test"
#else
  #define AppKey "WeekCalendarTray"
  #define DisplayName "Week Calendar Tray"
#endif

[Setup]
AppId=Achiee7.{#AppKey}
AppName={#DisplayName}
AppVersion={#AppVersion}
AppPublisher=Achiee7
AppPublisherURL=https://github.com/Achiee7/WeekCalendarTray
AppUpdatesURL=https://github.com/Achiee7/WeekCalendarTray/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\{#AppKey}\App
UsePreviousAppDir=yes
DisableDirPage=no
AppendDefaultDirName=no
AllowUNCPath=no
AllowNetworkDrive=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0
WizardStyle=modern
DisableProgramGroupPage=yes
AppMutex=Local\{#AppKey}
SetupMutex=Local\{#AppKey}.Setup
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\WeekCalendarTray.exe
OutputBaseFilename={#AppKey}-Setup-win-x64
; The .NET single-file payload is already compressed.
Compression=none
#ifdef SigningDir
SignedUninstaller=yes
SignedUninstallerDir={#SigningDir}
#endif

[Files]
Source: "{#AppSource}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#DisplayName}"; Filename: "{app}\WeekCalendarTray.exe"; WorkingDir: "{app}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppKey}"; ValueData: """{app}\WeekCalendarTray.exe"""; Check: ShouldEnableStartup
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppKey}"; Flags: deletevalue; Check: ShouldDisableStartup

[Run]
Filename: "{app}\WeekCalendarTray.exe"; Description: "Open {#DisplayName}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunName = '{#AppKey}';

var
  StartupPage: TInputOptionWizardPage;

function CanUpdateStartup: Boolean;
var
  Command, Path: String;
begin
  Result := not RegValueExists(HKCU, RunKey, RunName);
  if Result then exit;
  if not RegQueryStringValue(HKCU, RunKey, RunName, Command) then exit;
  if (Length(Command) < 3) or (Command[1] <> '"') or (Command[Length(Command)] <> '"') then exit;
  Path := Copy(Command, 2, Length(Command) - 2);
  Result := (Pos('"', Path) = 0) and
    ((Copy(Path, 1, 2) = '\\') or (Copy(Path, 2, 2) = ':\')) and
    (CompareText(ExtractFileName(Path), 'WeekCalendarTray.exe') = 0);
end;

procedure InitializeWizard;
begin
  { Read the current Windows preference, including changes made in the app. }
  StartupPage := CreateInputOptionPage(wpSelectDir, 'Windows startup',
    'When should the calendar start?', 'You can change this later in Settings.', False, False);
  StartupPage.Add('Start {#DisplayName} when I sign in to Windows');
  StartupPage.Values[0] := RegValueExists(HKCU, RunKey, RunName) or
    ((GetPreviousData('Installed', '') <> 'yes') and
     not FileExists(ExpandConstant('{localappdata}\{#AppKey}\App\WeekCalendarTray.exe')) and
     not FileExists(ExpandConstant('{userappdata}\{#AppKey}\sync-settings.json')));
end;

function ShouldEnableStartup: Boolean;
begin
  Result := StartupPage.Values[0] and CanUpdateStartup;
end;

function ShouldDisableStartup: Boolean;
begin
  Result := (not StartupPage.Values[0]) and CanUpdateStartup;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  PreviousDir: String;
begin
  Result := '';
  PreviousDir := GetPreviousData('InstallDir', '');
  if (PreviousDir <> '') and (CompareText(PreviousDir, ExpandConstant('{app}')) <> 0) and
    FileExists(AddBackslash(PreviousDir) + 'WeekCalendarTray.exe') then
    Result := 'To change folders, uninstall {#DisplayName} in Windows Settings first. Your calendars and settings will be kept.'
  else if StartupPage.Values[0] and (not CanUpdateStartup) then
    Result := 'The Windows startup entry for {#DisplayName} is already in use. Go back and uncheck startup to continue without changing it.'
  else if StartupPage.Values[0] and (Length(ExpandConstant('"{app}\WeekCalendarTray.exe"')) > 260) then
    Result := 'Choose a shorter folder path for Windows startup.';
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'Installed', 'yes');
  SetPreviousData(PreviousDataKey, 'InstallDir', ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if (CurUninstallStep = usPostUninstall) and RegQueryStringValue(HKCU, RunKey, RunName, Command)
    and (CompareText(Command, '"' + AddBackslash(ExpandConstant('{app}')) + 'WeekCalendarTray.exe"') = 0) then
    RegDeleteValue(HKCU, RunKey, RunName);
end;
