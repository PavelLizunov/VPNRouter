; Inno Setup 6 script for the VPNRouter Windows installer (owner-approved proposal: plans/phase-installer-proposal-2026-09-30.md).
; Built by tools\build-installer.ps1 from the same tree that goes into VPNRouter-vX-win.zip (Start VPN.cmd, README.txt, app\).
; Command line for IT: VPNRouter-Setup-vX.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART [/DIR="..."] [/TASKS="service,defender"]
;   Exit 20 means the files were installed but the requested service did not reach Running.
;   Extra switches (Setup and uninstaller): /NOCLEANUP (skip the system cleanup on uninstall), /DELETEDATA (also delete
;   %ProgramData%\VPNRouter on uninstall), /NOSYSTEMCHANGES (scratch or staging installs: no ACL change on the data folder,
;   no change to the old script-installer's registry entry or the Start Menu shortcut, no service/Defender changes, no data deletion),
;   /CLEANUPARGS=--dry-run and /CLEANUPLOG=<file> (used by the tests of the uninstaller).

#ifndef AppVersion
  #error Pass /DAppVersion=<x.y.z or x.y.z-rN> (tools\build-installer.ps1 does).
#endif
#ifndef VersionNumeric
  #define VersionNumeric "0.0.0.0"
#endif
#ifndef PayloadDir
  #error Pass /DPayloadDir=<folder that holds Start VPN.cmd, README.txt and app\>.
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

[Setup]
AppId={{BAAAEA6C-F1D8-4D34-B00D-91EC746D8527}
AppName=VPNRouter
AppVersion={#AppVersion}
AppVerName=VPNRouter {#AppVersion}
AppPublisher=NiniTux
AppPublisherURL=https://github.com/PavelLizunov/VPNRouter
AppSupportURL=https://github.com/PavelLizunov/VPNRouter/issues
AppUpdatesURL=https://github.com/PavelLizunov/VPNRouter/releases
VersionInfoVersion={#VersionNumeric}
VersionInfoTextVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoProductName=VPNRouter
VersionInfoDescription=VPNRouter setup
DefaultDirName={autopf}\VPNRouter
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#OutputDir}
OutputBaseFilename=VPNRouter-Setup-v{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=VPNRouter
UninstallDisplayIcon={app}\app\VPNRouter.App.exe
CloseApplications=no
RestartApplications=no
UsePreviousAppDir=yes
UsePreviousTasks=yes
; Autostart writes HKCU\...\Run, i.e. for the account that runs Setup elevated (the signed-in user on a normal PC; another admin
; account's hive if a standard user types that account's password at the UAC prompt). Known limit, documented in the I2 brief.
UsedUserAreasWarning=no
#ifdef IconFile
SetupIconFile={#IconFile}
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
english.TaskGroupStartup=Startup:
english.TaskAutostart=Start VPNRouter when I sign in
english.TaskService=Install the VPNRouter Windows service (starts with Windows)
english.ServiceStartFailed=VPNRouter was installed, but its Windows service failed to start. Check the service in Windows Services and retry.
english.TaskGroupSecurity=Antivirus:
english.TaskDefender=Add Microsoft Defender exclusions for VPNRouter (recommended until the program is code-signed)
english.CleanupWarning=VPNRouter could not remove everything it added to Windows (see the log). You can run "VPNRouter.CLI.exe cleanup" later.
english.AskDeleteData=Also delete VPNRouter settings, profiles and logs (%ProgramData%\VPNRouter)?
english.QuitForZapret=Quit VPNRouter Desktop from the tray to stop its Zapret helper, then retry.
russian.TaskGroupStartup=Запуск:
russian.TaskAutostart=Запускать VPNRouter при входе в систему
russian.TaskService=Установить службу Windows VPNRouter (запускается вместе с Windows)
russian.ServiceStartFailed=VPNRouter установлен, но запустить его службу не удалось. Проверьте её в разделе «Службы» Windows и повторите попытку.
russian.TaskGroupSecurity=Антивирус:
russian.TaskDefender=Добавить исключения Microsoft Defender для VPNRouter (рекомендуется, пока программа не подписана)
russian.CleanupWarning=VPNRouter не смог убрать из Windows всё, что добавил (см. журнал). Позже можно выполнить "VPNRouter.CLI.exe cleanup".
russian.AskDeleteData=Удалить также настройки, профили и журналы VPNRouter (%ProgramData%\VPNRouter)?
russian.QuitForZapret=Завершите работу VPNRouter через значок в области уведомлений, чтобы остановить Zapret, и повторите попытку.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:TaskGroupStartup}"; Flags: unchecked
Name: "service"; Description: "{cm:TaskService}"; GroupDescription: "{cm:TaskGroupStartup}"; Flags: unchecked
Name: "defender"; Description: "{cm:TaskDefender}"; GroupDescription: "{cm:TaskGroupSecurity}"; Flags: unchecked

[Files]
Source: "installer\zapret-maintenance.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion restartreplace
Source: "installer\stop-vpnrouter.ps1"; DestDir: "{app}\installer"; Flags: ignoreversion
Source: "installer\stop-vpnrouter.ps1"; DestDir: "{tmp}"; Flags: dontcopy

[Icons]
Name: "{commonprograms}\VPNRouter"; Filename: "{app}\app\VPNRouter.GUI.exe"; WorkingDir: "{app}\app"; IconFilename: "{app}\app\VPNRouter.App.exe"; Comment: "Virtual Penguin Network - split-tunnel VPN router"; Check: SystemChangesAllowed
Name: "{autodesktop}\VPNRouter"; Filename: "{app}\app\VPNRouter.GUI.exe"; WorkingDir: "{app}\app"; IconFilename: "{app}\app\VPNRouter.App.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "VPNRouter"; ValueData: """{app}\app\VPNRouter.App.exe"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart
Root: HKLM; Subkey: "Software\VPNRouter\Installer"; ValueType: dword; ValueName: "DefenderExclusions"; ValueData: 1; Flags: uninsdeletekey; Tasks: defender; Check: SystemChangesAllowed

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Add-MpPreference -ExclusionPath '{app}','{commonappdata}\VPNRouter'"""; Flags: runhidden; Tasks: defender; Check: SystemChangesAllowed
Filename: "{app}\app\VPNRouter.GUI.exe"; Description: "{cm:LaunchProgram,VPNRouter}"; WorkingDir: "{app}\app"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallDelete]
Type: filesandordirs; Name: "{app}\app"
Type: filesandordirs; Name: "{app}\app.bak"
Type: filesandordirs; Name: "{app}\app.bak.tmp"
Type: files; Name: "{app}\app.bak.id"
Type: files; Name: "{app}\.update-backup.lock"
Type: files; Name: "{app}\.update-failed"
Type: filesandordirs; Name: "{app}\installer"

[Code]
const
  OldUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\VPNRouter';
  PowerShellExe = '{sys}\WindowsPowerShell\v1.0\powershell.exe';

var
  ServiceWasRunning: Boolean;
  ServiceStartFailed: Boolean;

#include "installer\purge-zapret-runtime.iss"

function SwitchPresent(const Name: string): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/' + Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

function ParamValue(const Name, Default: string): string;
var
  I: Integer;
  Prefix: string;
begin
  Result := Default;
  Prefix := '/' + Name + '=';
  for I := 1 to ParamCount do
    if CompareText(Copy(ParamStr(I), 1, Length(Prefix)), Prefix) = 0 then
    begin
      Result := Copy(ParamStr(I), Length(Prefix) + 1, Length(ParamStr(I)));
      Exit;
    end;
end;

function SystemChangesAllowed: Boolean;
begin
  Result := not SwitchPresent('NOSYSTEMCHANGES');
end;

function DataDirectory: string;
begin
  Result := ExpandConstant('{commonappdata}\VPNRouter');
end;

{ Stops VPNRouter, but only what runs from the install folder (and the data folder on a normal install). }
function StopVpnrouter(const ScriptPath, InstallDir: string; RemoveService, DesktopOnly: Boolean): Integer;
var
  Params: string;
  Code: Integer;
begin
  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath + '" -InstallDir "' + RemoveBackslash(InstallDir) + '"';
  if SystemChangesAllowed then
    Params := Params + ' -DataDir "' + DataDirectory + '"';
  if RemoveService then
    Params := Params + ' -RemoveService';
  if DesktopOnly then
    Params := Params + ' -DesktopOnly';
  if Exec(ExpandConstant(PowerShellExe), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Result := Code
  else
    Result := -1;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  ExtractTemporaryFile('stop-vpnrouter.ps1');
  Code := StopVpnrouter(ExpandConstant('{tmp}\stop-vpnrouter.ps1'), WizardDirValue, False, True);
  if Code <> 0 then begin
    if Code = 11 then Result := CustomMessage('QuitForZapret')
    else Result := 'Could not stop VPNRouter Desktop safely.';
    Exit;
  end;
  if SystemChangesAllowed then
    if not PrepareZapretUpgrade('VPNRouter') then begin
      Result := 'Could not secure the legacy Zapret service before upgrade.';
      Exit;
    end;
  Code := StopVpnrouter(ExpandConstant('{tmp}\stop-vpnrouter.ps1'), WizardDirValue, False, False);
  ServiceWasRunning := (Code = 10);
  if (Code = 0) or ServiceWasRunning then Result := ''
  else if Code = 11 then Result := CustomMessage('QuitForZapret')
  else Result := 'Could not stop the installed VPNRouter processes safely.';
end;

{ The script installer wrote HKLM\...\Uninstall\VPNRouter; this installer has its own entry, so the old one would show twice. }
procedure MigrateOldScriptInstall;
var
  Location: string;
begin
  if RegQueryStringValue(HKLM, OldUninstallKey, 'InstallLocation', Location) then
    if CompareText(RemoveBackslash(Location), RemoveBackslash(WizardDirValue)) = 0 then
      RegDeleteKeyIncludingSubkeys(HKLM, OldUninstallKey);
end;

function GetFileAttributesW(const FileName: string): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

procedure RestrictDataDirectoryAcl;
var
  Code: Integer;
  Attributes: LongWord;
  AclTool, SystemDir, PathArg: string;
begin
  if not ForceDirectories(DataDirectory) then
    RaiseException('Could not create the VPNRouter data directory.');

  Attributes := GetFileAttributesW(DataDirectory);
  if (Attributes = $FFFFFFFF) or ((Attributes and $400) <> 0) then
    RaiseException('VPNRouter requires a local data directory without redirection.');

  SystemDir := ExpandConstant('{sys}');
  AclTool := SystemDir + '\icacls.exe';
  PathArg := '"' + DataDirectory + '"';
  if not Exec(AclTool, PathArg + ' /reset /L', SystemDir, SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    RaiseException('Could not reset the VPNRouter data directory ACL.');
  if not Exec(AclTool,
    PathArg + ' /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F /L',
    SystemDir, SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    RaiseException('Could not restrict the VPNRouter data directory to SYSTEM and Administrators.');
end;

procedure StartVpnrouterService;
var
  Code: Integer;
  Mode: string;
begin
  if WizardIsTaskSelected('service') then
    Mode := ' -InstallService'
  else if ServiceWasRunning then
    Mode := ' -RestartService'
  else
    Exit;

  if (not Exec(ExpandConstant(PowerShellExe),
      '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\installer\stop-vpnrouter.ps1') + '" -InstallDir "' +
      ExpandConstant('{app}') + '"' + Mode, '', SW_HIDE, ewWaitUntilTerminated, Code)) or (Code <> 0) then
  begin
    ServiceStartFailed := True;
    Log('VPNRouter service start failed, result code ' + IntToStr(Code) + '.');
    if not WizardSilent then
      SuppressibleMsgBox(CustomMessage('ServiceStartFailed'), mbError, MB_OK, IDOK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if ServiceStartFailed then Result := 20
  else Result := 0;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and SystemChangesAllowed then
  begin
    MigrateOldScriptInstall;
    RestrictDataDirectoryAcl;
    FinishZapretUpgrade;
    StartVpnrouterService;
  end;
end;

function InitializeUninstall: Boolean;
var Code: Integer;
begin
  Code := StopVpnrouter(ExpandConstant('{app}\installer\stop-vpnrouter.ps1'), ExpandConstant('{app}'), SystemChangesAllowed, False);
  if Code = 11 then
    SuppressibleMsgBox(CustomMessage('QuitForZapret'), mbInformation, MB_OK, IDOK);
  Result := (Code = 0) or (Code = 10);
end;

procedure RunSystemCleanup;
var
  Cli, LogFile, Args: string;
  Code: Integer;
begin
  Cli := ExpandConstant('{app}\app\VPNRouter.CLI.exe');
  if not FileExists(Cli) then
    Exit;
  LogFile := ParamValue('CLEANUPLOG', ExpandConstant('{tmp}\vpnrouter-cleanup.log'));
  Args := Trim('cleanup ' + ParamValue('CLEANUPARGS', ''));
  if (not Exec(ExpandConstant('{cmd}'), '/C ""' + Cli + '" ' + Args + ' > "' + LogFile + '" 2>&1"', '', SW_HIDE, ewWaitUntilTerminated, Code))
     or (Code <> 0) then
    SuppressibleMsgBox(CustomMessage('CleanupWarning'), mbInformation, MB_OK, IDOK);
end;

procedure RemoveDefenderExclusions;
var
  Flag: Cardinal;
  Code: Integer;
begin
  if RegQueryDWordValue(HKLM, 'Software\VPNRouter\Installer', 'DefenderExclusions', Flag) and (Flag = 1) then
    Exec(ExpandConstant(PowerShellExe),
      '-NoProfile -ExecutionPolicy Bypass -Command "Remove-MpPreference -ExclusionPath ''' + ExpandConstant('{app}') + ''',''' + DataDirectory + '''"',
      '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if (not SwitchPresent('NOCLEANUP')) and (SystemChangesAllowed or
       (CompareText(Trim(ParamValue('CLEANUPARGS', '')), '--dry-run') = 0)) then
      RunSystemCleanup;
    if SystemChangesAllowed then
      RemoveDefenderExclusions;
    if SystemChangesAllowed and (SwitchPresent('DELETEDATA') or (DirExists(DataDirectory) and (not UninstallSilent) and
       (SuppressibleMsgBox(CustomMessage('AskDeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES))) then begin
      PurgeZapretData('VPNRouter', 'PurgeData');
      PurgeZapretData('VPNRouter', 'PurgeRuntime');
    end;
  end;
end;
