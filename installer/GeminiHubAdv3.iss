; ============================================================================
; Gemini Power & Data Hubs Advanced 3 - native ASCOM driver installer
; Build: ISCC.exe GeminiHubAdv3.iss   (Inno Setup 6.3 or later)
; Produces: GeminiHubAdv3_Setup_<version>.exe in this folder.
; Needs next to this file: ASCOM.GeminiHubAdv3.dll, Settings.vbs, README.txt
; ============================================================================

#define MyAppName "Gemini Hub Advanced 3 ASCOM Driver"
#define MyAppVersion "2.9.31"
#define MyAppPublisher "GRM"
#define DriverDLL "ASCOM.GeminiHubAdv3.dll"

[Setup]
AppId={{B9ADECB8-FA9A-4AC2-828D-E3BE22D506BA}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} setup
DefaultDirName={autopf}\GeminiHubAscom\Driver
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=.
OutputBaseFilename=GeminiHubAdv3_Setup_{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#MyAppName}
CloseApplications=yes
RestartApplications=no
AppReadmeFile={app}\README.txt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#DriverDLL}"; DestDir: "{app}"; Flags: ignoreversion
Source: "Settings.vbs"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gemini Hub Driver Settings"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\Settings.vbs"""; WorkingDir: "{app}"; Comment: "Choose the hub's COM port and driver options"

[Run]
Filename: "{sys}\wscript.exe"; Parameters: """{app}\Settings.vbs"""; Description: "Open the driver settings now (choose the hub's COM port)"; Flags: postinstall nowait skipifsilent unchecked

[UninstallRun]
Filename: "{dotnet4064}\RegAsm.exe"; Parameters: "/unregister ""{app}\{#DriverDLL}"""; Flags: runhidden waituntilterminated; RunOnceId: "UnregGemini64"
Filename: "{dotnet4032}\RegAsm.exe"; Parameters: "/unregister ""{app}\{#DriverDLL}"""; Flags: runhidden waituntilterminated; RunOnceId: "UnregGemini32"

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  if not (RegKeyExists(HKLM32, 'SOFTWARE\ASCOM') or RegKeyExists(HKLM64, 'SOFTWARE\ASCOM')) then
  begin
    MsgBox('The ASCOM Platform was not found on this computer.' + #13#10#13#10 +
      'Install it first from https://ascom-standards.org (version 6.6 or later), then run this setup again.',
      mbError, MB_OK);
    Result := False;
    exit;
  end;
  if not (FileExists(ExpandConstant('{dotnet4064}\RegAsm.exe')) and FileExists(ExpandConstant('{dotnet4032}\RegAsm.exe'))) then
  begin
    MsgBox('Microsoft .NET Framework 4.x was not found (RegAsm.exe is missing). ' +
      'It is part of Windows 10 and 11; run Windows Update and try again.', mbError, MB_OK);
    Result := False;
  end;
end;

procedure RunHidden(const Exe, Params: String; var Code: Integer);
begin
  if not Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
end;

procedure RetireAlpacaPreview();
var C: Integer;
begin
  // The earlier Alpaca preview ran a background service that would hold the COM port. Stop it if present.
  RunHidden(ExpandConstant('{sys}\sc.exe'), 'stop GeminiHubAscom', C);
  RunHidden(ExpandConstant('{sys}\sc.exe'), 'config GeminiHubAscom start= disabled', C);
  RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM GeminiHubServer.exe', C);
end;

procedure UnregisterOld();
var C: Integer; Dll: String;
begin
  Dll := ExpandConstant('{app}\{#DriverDLL}');
  if FileExists(Dll) then
  begin
    // A broken or very old copy may fail to unregister; that is never fatal.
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
    MsgBox('The driver was copied but could not be registered with Windows/ASCOM (RegAsm codes: 64-bit ' +
      IntToStr(C64) + ', 32-bit ' + IntToStr(C32) + ').' + #13#10#13#10 +
      'Close NINA and any other ASCOM program, then run this setup again.', mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    RetireAlpacaPreview();
    UnregisterOld();
  end;
  if CurStep = ssPostInstall then RegisterNew();
end;
