; ============================================================================
; Gemini Hub Control（简体中文版）安装程序
; 编译：ISCC.exe GeminiHubControl_CN.iss   （Inno Setup 6.3 或更高版本）
; 同一文件夹需要：GeminiHubControlCN.exe、GeminiHubControlCN.exe.config、README.txt、app.ico、ChineseSimplified.isl
; ============================================================================

#define MyAppName "Gemini Hub Control（中文版）"
#define MyAppVersion "3.0.30"
#define MyAppPublisher "GRM"
#define MyExe "GeminiHubControlCN.exe"

[Setup]
AppId={{E3E7DC3F-45D8-4AA8-8166-B3A85632C280}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} 安装程序
DefaultDirName={autopf}\Gemini Hub Control CN
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=.
OutputBaseFilename=GeminiHubControl_CN_Setup_{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyExe}
SetupIconFile=app.ico
CloseApplications=yes
RestartApplications=no
AppReadmeFile={app}\README.txt

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "快捷方式："; Flags: unchecked

[Files]
Source: "{#MyExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gemini Hub Control（中文版）"; Filename: "{app}\{#MyExe}"
Name: "{autodesktop}\Gemini Hub Control（中文版）"; Filename: "{app}\{#MyExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyExe}"; Description: "现在启动 Gemini Hub Control"; Flags: postinstall nowait skipifsilent

[Code]
function InitializeSetup(): Boolean;
var Rel: Cardinal;
begin
  Result := True;
  // .NET Framework 4.8 对应的 Release 值为 528040 或更高。
  if not (RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Rel) and (Rel >= 528040)) then
  begin
    MsgBox('未找到 Microsoft .NET Framework 4.8。它是新版 Windows 10 和 11 的组成部分；请运行 Windows 更新后重试。',
      mbError, MB_OK);
    Result := False;
  end;
end;
