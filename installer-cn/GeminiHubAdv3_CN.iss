; ============================================================================
; Gemini Power & Data Hubs Advanced 3 - 原生 ASCOM 驱动（简体中文版）安装程序
; 编译：ISCC.exe GeminiHubAdv3_CN.iss   （Inno Setup 6.3 或更高版本）
; 输出：GeminiHubAdv3_CN_Setup_<版本>.exe
; 同一文件夹需要：ASCOM.GeminiHubAdv3CN.dll、Settings.vbs、README.txt、ChineseSimplified.isl
; 本版本是独立的驱动（ProgID ASCOM.GeminiHubAdv3CN.*），与英文版互不影响。
; ============================================================================

#define MyAppName "Gemini Hub Advanced 3 ASCOM 驱动（中文版）"
#define MyAppVersion "2.8.1"
#define MyAppPublisher "GRM"
#define DriverDLL "ASCOM.GeminiHubAdv3CN.dll"

[Setup]
AppId={{7E71C3EC-1F41-4CD4-8F55-FC2042FD2296}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} 安装程序
DefaultDirName={autopf}\GeminiHubAscomCN\Driver
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=.
OutputBaseFilename=GeminiHubAdv3_CN_Setup_{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#MyAppName}
CloseApplications=yes
RestartApplications=no
AppReadmeFile={app}\README.txt

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Files]
Source: "{#DriverDLL}"; DestDir: "{app}"; Flags: ignoreversion
Source: "Settings.vbs"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gemini 集线器驱动设置"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\Settings.vbs"""; WorkingDir: "{app}"; Comment: "选择集线器的 COM 端口和驱动选项"

[Run]
Filename: "{sys}\wscript.exe"; Parameters: """{app}\Settings.vbs"""; Description: "现在打开驱动设置（选择集线器的 COM 端口）"; Flags: postinstall nowait skipifsilent unchecked

[UninstallRun]
Filename: "{dotnet4064}\RegAsm.exe"; Parameters: "/unregister ""{app}\{#DriverDLL}"""; Flags: runhidden waituntilterminated; RunOnceId: "UnregGeminiCN64"
Filename: "{dotnet4032}\RegAsm.exe"; Parameters: "/unregister ""{app}\{#DriverDLL}"""; Flags: runhidden waituntilterminated; RunOnceId: "UnregGeminiCN32"

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  if not (RegKeyExists(HKLM32, 'SOFTWARE\ASCOM') or RegKeyExists(HKLM64, 'SOFTWARE\ASCOM')) then
  begin
    MsgBox('未在此电脑上找到 ASCOM 平台。' + #13#10#13#10 +
      '请先从 https://ascom-standards.org 安装 ASCOM 平台（6.6 或更高版本），然后再运行本安装程序。',
      mbError, MB_OK);
    Result := False;
    exit;
  end;
  if not (FileExists(ExpandConstant('{dotnet4064}\RegAsm.exe')) and FileExists(ExpandConstant('{dotnet4032}\RegAsm.exe'))) then
  begin
    MsgBox('未找到 Microsoft .NET Framework 4.x（缺少 RegAsm.exe）。' +
      '它是 Windows 10 和 11 的组成部分；请运行 Windows 更新后重试。', mbError, MB_OK);
    Result := False;
  end;
end;

procedure RunHidden(const Exe, Params: String; var Code: Integer);
begin
  if not Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
end;

procedure UnregisterOld();
var C: Integer; Dll: String;
begin
  Dll := ExpandConstant('{app}\{#DriverDLL}');
  if FileExists(Dll) then
  begin
    // 旧版本损坏或太旧时可能无法注销，这不是致命错误。
    RunHidden(ExpandConstant('{dotnet4064}\RegAsm.exe'), '/unregister /silent "' + Dll + '"', C);
    RunHidden(ExpandConstant('{dotnet4032}\RegAsm.exe'), '/unregister /silent "' + Dll + '"', C);
  end;
end;

procedure RegisterNew();
var C64, C32: Integer; Dll: String;
begin
  Dll := ExpandConstant('{app}\{#DriverDLL}');
  RunHidden(ExpandConstant('{dotnet4064}\RegAsm.exe'), '/codebase "' + Dll + '"', C64);
  RunHidden(ExpandConstant('{dotnet4032}\RegAsm.exe'), '/codebase "' + Dll + '"', C32);
  if (C64 <> 0) or (C32 <> 0) then
    MsgBox('驱动文件已复制，但无法向 Windows/ASCOM 注册（RegAsm 返回码：64 位 ' +
      IntToStr(C64) + '，32 位 ' + IntToStr(C32) + '）。' + #13#10#13#10 +
      '请关闭 NINA 和其他 ASCOM 程序，然后重新运行本安装程序。', mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then UnregisterOld();
  if CurStep = ssPostInstall then RegisterNew();
end;
