; Use scripts\build-installer.ps1 with Inno Setup 6 and both language files.
#ifndef PayloadDir
  #error Publish and validate the installer payload first.
#endif
#ifndef SetupDigest
  #error Missing setup manifest digest.
#endif

#ifndef AppVersion
  #define AppVersion GetVersionNumbersString(PayloadDir + "\UniHub.Host.exe")
#endif

#ifndef ChineseIslFile
  #define ChineseIslFile "compiler:Languages\ChineseSimplified.isl"
#endif

[Setup]
AppId=UniHub
AppName=Axis
AppVersion={#AppVersion}
DefaultDirName={autopf}\UniHub
DisableDirPage=yes
UsePreviousAppDir=no
UsePreviousTasks=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
WizardStyle=modern
SetupIconFile=..\assets\brand\axis.ico
UninstallDisplayIcon={app}\UniHub.Host.exe
OutputBaseFilename=Axis-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
DiskSpanning=no
CloseApplications=no
RestartApplications=no
ShowLanguageDialog=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "{#ChineseIslFile}"

[CustomMessages]
english.Service=Install the Axis service for advanced hardware controls (LocalSystem)
chinesesimp.Service=安装执一热控服务（高级硬件控制，LocalSystem）
english.RemoveService=Remove the existing Axis service (leave unchecked to keep it)
chinesesimp.RemoveService=移除已有的执一热控服务（默认保留）
english.Demo=Axis (Demo Mode)
chinesesimp.Demo=执一（体验模式）
english.Launch=Open Axis to control my PC
chinesesimp.Launch=打开执一，控制我的电脑
english.Agent=Start SessionAgent at sign-in for all users
chinesesimp.Agent=所有用户登录时启动 SessionAgent
english.Desktop=Create a desktop shortcut
chinesesimp.Desktop=创建桌面快捷方式
english.Unsafe=Only the protected UniHub directory under Program Files is supported.
chinesesimp.Unsafe=只能安装到系统 Program Files 下的 UniHub 目录。
english.StopFailed=Could not safely stop Axis. Close it in all sessions and check service ownership and permissions. No files were replaced.
chinesesimp.StopFailed=无法安全停止执一。请在所有会话中关闭程序，检查服务归属与权限。尚未覆盖文件。
english.ServiceFailed=Service configuration failed. Check the service path, permissions and system policy before retrying.
chinesesimp.ServiceFailed=服务配置失败。请检查服务路径、目录权限和系统策略后重试。
english.Retain=Your settings, custom protocol packs and images under %LocalAppData%\UniHub will be kept.
chinesesimp.Retain=将保留 %LocalAppData%\UniHub 下的设置、自建协议包与自定义设备图。

[Tasks]
Name: "service"; Description: "{cm:Service}"; Flags: unchecked checkedonce; Check: not DaemonInstalled
Name: "removeservice"; Description: "{cm:RemoveService}"; Flags: unchecked dontinheritcheck; Check: CanRemoveDaemon
Name: "agent"; Description: "{cm:Agent}"; Flags: unchecked
Name: "desktop"; Description: "{cm:Desktop}"

[Files]
Source: "..\scripts\install-daemon.ps1"; Flags: dontcopy
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs uninsrestartdelete

[InstallDelete]
; Replace legacy shortcuts on upgrade, including the old sign-in entry.
Type: files; Name: "{commonstartup}\UniHub SessionAgent.lnk"
Type: files; Name: "{commondesktop}\UniHub.lnk"
Type: files; Name: "{commonprograms}\UniHub.lnk"
Type: files; Name: "{commonprograms}\Axis (Demo Mode).lnk"; Languages: chinesesimp
Type: files; Name: "{commonprograms}\执一（体验模式）.lnk"; Languages: english
Type: files; Name: "{commonstartup}\Axis SessionAgent.lnk"; Tasks: not agent
Type: files; Name: "{commondesktop}\Axis.lnk"; Tasks: not desktop

[Icons]
Name: "{commonprograms}\Axis"; Filename: "{app}\UniHub.Host.exe"; WorkingDir: "{app}"
Name: "{commonprograms}\{cm:Demo}"; Filename: "{app}\UniHub.Host.exe"; Parameters: "--mode=mock"; WorkingDir: "{app}"
Name: "{commondesktop}\Axis"; Filename: "{app}\UniHub.Host.exe"; WorkingDir: "{app}"; Tasks: desktop
Name: "{commonstartup}\Axis SessionAgent"; Filename: "{app}\UniHub.SessionAgent.exe"; WorkingDir: "{app}"; Tasks: agent

[Run]
; Use the pre-UAC user when available. "Run as administrator" can leave even
; runasoriginaluser elevated, so the Host must still check its own token.
Filename: "{app}\UniHub.Host.exe"; WorkingDir: "{app}"; Description: "{cm:Launch}"; Flags: postinstall nowait skipifsilent runasoriginaluser unchecked

[UninstallDelete]
Type: files; Name: "{commonstartup}\Axis SessionAgent.lnk"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
var
  DaemonWasRunning: Boolean;

function DaemonInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\UniHubDaemon');
end;

function CanRemoveDaemon: Boolean;
begin
  Result := DaemonInstalled and not WizardSilent;
end;

function RememberDaemonState: Boolean;
var
  ExitCode: Integer;
begin
  Result := True;
  { PrepareToInstall can run again after a failed attempt has stopped the service. }
  if DaemonWasRunning or not DaemonInstalled then exit;
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoLogo -NoProfile -NonInteractive -Command "if ((Get-Service -Name UniHubDaemon -ErrorAction Stop).Status -in ''Running'', ''StartPending'') { exit 10 } else { exit 0 }"',
    ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, ExitCode)
    and ((ExitCode = 0) or (ExitCode = 10));
  DaemonWasRunning := Result and (ExitCode = 10);
end;

function RunScript(const ScriptPath, Args: String): Boolean;
var
  ExitCode: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "' +
    ScriptPath + '" ' + Args, ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, ExitCode)
    and (ExitCode = 0);
  Log(ScriptPath + ' exit code ' + IntToStr(ExitCode));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{autopf}\UniHub')) <> 0 then
  begin
    Result := CustomMessage('Unsafe');
    exit;
  end;
  ExtractTemporaryFile('install-daemon.ps1');
  if not RememberDaemonState then
  begin
    Result := CustomMessage('StopFailed');
    exit;
  end;
  if not RunScript(ExpandConstant('{tmp}\install-daemon.ps1'), '-PrepareUpgrade') then
    Result := CustomMessage('StopFailed');
end;

procedure RemoveDaemon;
begin
  if not RunScript(ExpandConstant('{app}\uninstall-daemon.ps1'), '') then
    RaiseException(CustomMessage('ServiceFailed'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Args: String;
begin
  if CurStep <> ssPostInstall then exit;
  { Verify the protected tree even when the service was not requested. }
  if not RunScript(ExpandConstant('{tmp}\install-daemon.ps1'), '-VerifySetup {#SetupDigest}') then
    RaiseException(CustomMessage('Unsafe'));
  if CanRemoveDaemon and WizardIsTaskSelected('removeservice') then
  begin
    RemoveDaemon;
    exit;
  end;
  if not DaemonInstalled and not WizardIsTaskSelected('service') then exit;
  { Validate retained registrations and the new payload even when staying stopped. }
  Args := '';
  if DaemonWasRunning or WizardIsTaskSelected('service') then Args := '-StartAfterInstall';
  if not RunScript(ExpandConstant('{app}\install-daemon.ps1'), Args) then
    RaiseException(CustomMessage('ServiceFailed'));
end;

function InitializeUninstall(): Boolean;
begin
  if not UninstallSilent then MsgBox(CustomMessage('Retain'), mbInformation, MB_OK);
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if not RunScript(ExpandConstant('{app}\install-daemon.ps1'), '-PrepareUpgrade') then
      RaiseException(CustomMessage('StopFailed'));
    RemoveDaemon;
    if RegValueExists(HKCU, RunKey, 'UniHubSessionAgent') then
      if not RegDeleteValue(HKCU, RunKey, 'UniHubSessionAgent') then
        RaiseException(SysErrorMessage(DLLGetLastError));
  end;
end;
