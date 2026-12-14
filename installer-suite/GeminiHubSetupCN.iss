; ============================================================================
; Gemini Hub Control + ASCOM driver - ONE setup (Chinese Simplified)
; Build: ISCC.exe GeminiHubSetup.iss      Needs next to it: GeminiHubControl.exe (+ .config), README.txt, LICENSE.txt, app.ico
; GeminiHubControl.exe is both the dashboard and the ASCOM local server (Switch + ObservingConditions).
; ============================================================================
#define MyAppName "Gemini Hub Control（中文版）"
#define MyAppVersion "3.0.30"
#define MyAppPublisher "GRM"
#define MyExe "GeminiHubControlCN.exe"
#define OldDriverId "{7E71C3EC-1F41-4CD4-8F55-FC2042FD2296}"
#define OldAppId "{E3E7DC3F-45D8-4AA8-8166-B3A85632C280}"
#define AscomUrl "https://github.com/ASCOMInitiative/ASCOMPlatform/releases/download/v7.1.3/ASCOMPlatform713.4851.exe"

[Setup]
AppId={{2B9D4F71-6A3E-4C58-B1D0-8E7F5A3C9D26}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} 安装程序（程序 + ASCOM 驱动）
DefaultDirName={autopf}\GeminiHubControl
DefaultGroupName=Gemini Hub Control
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=.
OutputBaseFilename=GeminiHubSetup-Chinese-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=app.ico
UninstallDisplayIcon={app}\{#MyExe}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
CloseApplications=force
RestartApplications=no
AppReadmeFile={app}\README-CN.txt

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Files]
Source: "{#MyExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "README-CN.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "GeminiHub-Help-CN.html"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gemini Hub Control 中文版\Gemini Hub Control 中文版"; Filename: "{app}\{#MyExe}"; WorkingDir: "{app}"
Name: "{autoprograms}\Gemini Hub Control 中文版\自述文件"; Filename: "{app}\README-CN.txt"
Name: "{autoprograms}\Gemini Hub Control 中文版\卸载"; Filename: "{uninstallexe}"
Name: "{commondesktop}\Gemini Hub Control 中文版"; Filename: "{app}\{#MyExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#MyExe}"; Description: "立即启动 Gemini Hub Control（选择集线器的 COM 端口）"; Flags: postinstall nowait skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#MyExe}"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "{app}\{#MyExe}"; Parameters: "/unregserver /q"; Flags: runhidden waituntilterminated; RunOnceId: "UnregServer"

[Code]
var
  DownloadPage: TDownloadWizardPage;

function AscomInstalled(): Boolean;
begin
  Result := RegKeyExists(HKLM64, 'SOFTWARE\ASCOM') or RegKeyExists(HKLM32, 'SOFTWARE\ASCOM');
end;

procedure RunHidden(const Exe, Params: String; var Code: Integer);
begin
  if not Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
end;

function InitializeSetup(): Boolean;
var Rel: Cardinal;
begin
  Result := True;
  if not (RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Rel) and (Rel >= 528040)) then
  begin
    MsgBox('未找到 Microsoft .NET Framework 4.8。它是 Windows 10（1903 或更高版本）和 Windows 11 的一部分；请运行 Windows 更新后重试。', mbError, MB_OK);
    Result := False;
  end;
end;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage('正在下载 ASCOM 平台', 'NINA 和驱动需要 ASCOM 平台。', nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var C: Integer; Tmp: String;
begin
  Result := True;
  if (CurPageID = wpReady) and not AscomInstalled() then
  begin
    if MsgBox('这台电脑上没有安装 ASCOM 平台，驱动需要它。' + #13#10#13#10 +
              '现在从 github.com/ASCOMInitiative 下载并安装 ASCOM 平台 7.1.3 吗？', mbConfirmation, MB_YESNO) = IDNO then
    begin
      Result := False; exit;
    end;
    DownloadPage.Clear;
    DownloadPage.Add('{#AscomUrl}', 'ASCOMPlatform713.exe', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
      except
        MsgBox('无法下载 ASCOM 平台：' + GetExceptionMessage + #13#10#13#10 +
               '请从 https://ascom-standards.org 安装后再次运行本安装程序。', mbError, MB_OK);
        Result := False; exit;
      end;
    finally
      DownloadPage.Hide;
    end;
    Tmp := ExpandConstant('{tmp}\ASCOMPlatform713.exe');
    WizardForm.Hide;   // the ASCOM setup has its own window
    try
      if not Exec(Tmp, '/VERYSILENT /NORESTART', '', SW_SHOW, ewWaitUntilTerminated, C) or not AscomInstalled() then
      begin
        MsgBox('ASCOM 平台安装未完成。请从 https://ascom-standards.org 手动安装，然后再次运行本安装程序。', mbError, MB_OK);
        Result := False;
      end;
    finally
      WizardForm.Show;
    end;
  end;
end;

procedure UninstallOld(const Id, Name: String);
var S: String; C: Integer;
begin
  // The earlier separate driver / app installs would register the same COM classes in-process and hold the COM port.
  if RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + Id + '_is1', 'UninstallString', S) or
     RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + Id + '_is1', 'UninstallString', S) then
  begin
    S := RemoveQuotes(S);
    if FileExists(S) then RunHidden(S, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', C);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var C: Integer;
begin
  if CurStep = ssInstall then
  begin
    RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyExe}', C);
    UninstallOld('{#OldDriverId}', 'driver');
    UninstallOld('{#OldAppId}', 'app');
  end;
  if CurStep = ssPostInstall then
  begin
    RunHidden(ExpandConstant('{app}\{#MyExe}'), '/regserver /q', C);
    if (C <> 0) or not RegKeyExists(HKLM64, 'SOFTWARE\Classes\CLSID\{5A1C8E32-9B47-4D6F-A0E3-7C2D91B4F650}\LocalServer32') then
      MsgBox('无法注册 ASCOM 驱动（代码 ' + IntToStr(C) + '）。' + #13#10#13#10 +
             '请关闭 NINA 和其他 ASCOM 程序后再次运行本安装程序。Gemini Hub Control 程序本身已安装并可使用。', mbError, MB_OK);
  end;
end;
