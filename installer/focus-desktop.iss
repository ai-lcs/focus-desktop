; Focus Desk x64. Keep the 2.1.5 installation identity and data path.
#define AppName "Focus Desk"
#define AppNameZh "专注学习环境"
#define AppExeName "focus-desktop.exe"
#ifndef Version
#define Version "3.0.3"
#endif
#ifndef PayloadDir
#define PayloadDir "payload"
#endif
#define Publisher "Kevin Li (ai-lcs)"

[Setup]
AppId={{50D19490-82AC-42D3-95B2-F8EBEA860817}
AppName={#AppName}
AppVersion={#Version}
AppVerName={#AppName} {#Version}
AppPublisher={#Publisher}
AppPublisherURL=https://github.com/ai-lcs/focus-desktop
AppSupportURL=https://github.com/ai-lcs/focus-desktop/issues
DefaultDirName={autopf}\FocusDesk
DefaultGroupName={#AppName}
UsePreviousGroup=no
DisableProgramGroupPage=yes
OutputDir=..\release\
OutputBaseFilename=FocusDesk-Setup-{#Version}
SetupIconFile=..\assets\focus.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
; 允许命令行覆盖权限级别（T10 静默自动化：/CURRENTUSER 装到用户目录免 UAC；
; 交互安装默认 admin 装 Program Files）
PrivilegesRequiredOverridesAllowed=commandline
; 未签名：SmartScreen 会提示（README FAQ 已说明）
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=focus-desktop-single-instance
CloseApplications=no
UninstallDisplayIcon={app}\{#AppExeName}
; 中文安装向导（单语种应用，不弹语言选择框）
ShowLanguageDialog=no

[languages]
; 简中语言文件（MIT，kira-96 翻译）随仓库携带（installer/ChineseSimplified.isl）——
; Inno 官方安装包不带中文，CI/他机构建不再依赖下载
Name: "chinese"; MessagesFile: "ChineseSimplified.isl"

[Files]
; publish 产物由 build-release.ps1 先输出到 installer\payload\
Source: "{#PayloadDir}\focus-desktop.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "dock-install.identity"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "{#AppNameZh}"
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "{#AppNameZh}"
Name: "{app}\Tools\Configuration\{#AppName} 设置"; Filename: "{app}\{#AppExeName}"; Parameters: "--configure"; WorkingDir: "{app}"
Name: "{group}\{#AppName} 恢复"; Filename: "{app}\{#AppExeName}"; Parameters: "--restore"; WorkingDir: "{app}"; Comment: "任务栏丢失/异常退出后双击恢复"

[InstallDelete]
Type: files; Name: "{autoprograms}\{#AppName}\{#AppName} 设置.lnk"
Type: files; Name: "{autodesktop}\Focus Desk Dock.lnk"
Type: files; Name: "{autoprograms}\Focus Desk Dock\Focus Desk Dock.lnk"
Type: files; Name: "{autoprograms}\Focus Desk Dock\Focus Desk Dock 恢复.lnk"
Type: dirifempty; Name: "{autoprograms}\Focus Desk Dock"

[Run]
; 让实际运行账户的程序判断是否首次配置，不能用提权 Setup 账户的 LocalAppData 代替。
; 不使用 postinstall：它只是完成页上的可选复选框，用户取消后不会启动首次配置。
Filename: "{app}\{#AppExeName}"; Parameters: "--first-run-if-needed"; Flags: nowait runasoriginaluser

[UninstallDelete]
; 这里只清理安装目录中的程序文件；用户数据由持锁 helper 处理。
Type: files; Name: "{app}\{#AppExeName}"
Type: files; Name: "{app}\focus-desktop-watchdog.exe"

[Code]

function WebView2Installed(): Boolean;
var
  V: String;
  Key: String;
begin
  Key := 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  Result := (RegQueryStringValue(HKLM32, Key, 'pv', V) and (V <> '') and (V <> '0.0.0.0'))
         or (RegQueryStringValue(HKCU32, Key, 'pv', V) and (V <> '') and (V <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not WebView2Installed() then
    Result := '请先安装 Microsoft Edge WebView2 Runtime，再重试。https://developer.microsoft.com/microsoft-edge/webview2/'
  else if FileExists(ExpandConstant('{app}\portable.flag')) or
     (FileExists(ExpandConstant('{app}\{#AppExeName}')) and
      (not FileExists(ExpandConstant('{app}\dock-install.identity')))) then
    Result := '此目录包含旧版或便携版 Focus Desk。新版不会覆盖它，请选择独立的新目录。';
end;

function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
  Executed: Boolean;
  ErrorMessage: String;
  PrepareArguments: String;
begin
  // 不使用 [UninstallRun]：它会等待进程，但不能在 Pascal 事件中据其退出码中止卸载。
  // 用户数据若获准清除，必须由 helper 持有桌面锁和数据目录锁完成；Inno 不在 helper 退出后清目录。
  PrepareArguments := '--prepare-uninstall';
  Executed := Exec(
      ExpandConstant('{app}\{#AppExeName}'),
    PrepareArguments,
    ExpandConstant('{app}'),
    SW_HIDE,
    ewWaitUntilTerminated,
    ResultCode);
  if (not Executed) or (ResultCode <> 0) then
  begin
    if Executed then
      ErrorMessage := '程序仍在使用或桌面状态尚未确认，请先退出程序并确认桌面已恢复。'
    else
      ErrorMessage := '无法运行 Focus Desk 卸载准备程序：' + SysErrorMessage(ResultCode);
    Log(ErrorMessage + ' 未继续删除安装文件。');
    if not UninstallSilent then
      MsgBox(ErrorMessage + #13#10 + '未继续删除安装文件。请先核对桌面和数据状态后重试。', mbError, MB_OK);
    Result := False;
    exit;
  end;

  Result := True;
end;

// Ask only after the user has confirmed the uninstall. Silent removal keeps data.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if (CurUninstallStep = usUninstall) and (not UninstallSilent) then
  begin
    if MsgBox('是否同时永久清除当前账户的设置、网页登录状态和日志？' + #13#10 +
      '默认保留数据。清除前请确认已备份数据目录内的文件。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      if not Exec(ExpandConstant('{app}\{#AppExeName}'), '--prepare-uninstall --remove-user-data',
          ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
        MsgBox('程序将继续卸载，但数据清理未完成。请检查备份和用户数据目录。', mbError, MB_OK);
    end;
  end;
end;
