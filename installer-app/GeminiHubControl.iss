; ============================================================================
; Gemini Hub Control - installer for the standalone Windows app
; Build: ISCC.exe GeminiHubControl.iss   (Inno Setup 6.3 or later)
; Needs next to this file: GeminiHubControl.exe, GeminiHubControl.exe.config, README.txt
; ============================================================================

#define MyAppName "Gemini Hub Control"
#define MyAppVersion "1.5.33"
#define MyAppPublisher "GRM"
#define MyExe "GeminiHubControl.exe"

[Setup]
AppId={{D95013DF-073D-43F9-80E0-88559E99E19D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} setup
DefaultDirName={autopf}\Gemini Hub Control
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=.
OutputBaseFilename=GeminiHubControl_Setup_{#MyAppVersion}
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
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#MyExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gemini Hub Control"; Filename: "{app}\{#MyExe}"
Name: "{autodesktop}\Gemini Hub Control"; Filename: "{app}\{#MyExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyExe}"; Description: "Start Gemini Hub Control now"; Flags: postinstall nowait skipifsilent

[Code]
function InitializeSetup(): Boolean;
var Rel: Cardinal;
begin
  Result := True;
  // .NET Framework 4.8 is release 528040 or higher.
  if not (RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Rel) and (Rel >= 528040)) then
  begin
    MsgBox('Microsoft .NET Framework 4.8 was not found. It is part of current Windows 10 and 11; run Windows Update and try again.',
      mbError, MB_OK);
    Result := False;
  end;
end;
