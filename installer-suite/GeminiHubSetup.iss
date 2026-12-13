; ============================================================================
; Gemini Hub Control + ASCOM driver - ONE setup (English)
; Build: ISCC.exe GeminiHubSetup.iss      Needs next to it: GeminiHubControl.exe (+ .config), README.txt, LICENSE.txt, app.ico
; GeminiHubControl.exe is both the dashboard and the ASCOM local server (Switch + ObservingConditions).
; ============================================================================
#define MyAppName "Gemini Hub Control"
#define MyAppVersion "3.0.30"
#define MyAppPublisher "GRM"
#define MyExe "GeminiHubControl.exe"
#define OldDriverId "{B9ADECB8-FA9A-4AC2-828D-E3BE22D506BA}"
#define OldAppId "{D95013DF-073D-43F9-80E0-88559E99E19D}"
#define AscomUrl "https://github.com/ASCOMInitiative/ASCOMPlatform/releases/download/v7.1.3/ASCOMPlatform713.4851.exe"

[Setup]
AppId={{6E0B4B6C-2F55-4E0B-9C0D-5F8E2D7A91C3}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoDescription={#MyAppName} setup (app + ASCOM driver)
DefaultDirName={autopf}\GeminiHubControl
DefaultGroupName=Gemini Hub Control
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir=.
OutputBaseFilename=GeminiHubSetup-English-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=app.ico
UninstallDisplayIcon={app}\{#MyExe}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
CloseApplications=force
RestartApplications=no
AppReadmeFile={app}\README.txt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#MyExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "GeminiHub-Help.html"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gemini Hub Control\Gemini Hub Control"; Filename: "{app}\{#MyExe}"; WorkingDir: "{app}"
Name: "{autoprograms}\Gemini Hub Control\Read me"; Filename: "{app}\README.txt"
Name: "{autoprograms}\Gemini Hub Control\Uninstall"; Filename: "{uninstallexe}"
Name: "{commondesktop}\Gemini Hub Control"; Filename: "{app}\{#MyExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#MyExe}"; Description: "Start Gemini Hub Control now (choose the hub's COM port)"; Flags: postinstall nowait skipifsilent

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
    MsgBox('Microsoft .NET Framework 4.8 was not found. It is part of Windows 10 (1903 or later) and Windows 11; run Windows Update and try again.', mbError, MB_OK);
    Result := False;
  end;
end;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage('Downloading the ASCOM Platform', 'The ASCOM Platform is required by NINA and the driver.', nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var C: Integer; Tmp: String;
begin
  Result := True;
  if (CurPageID = wpReady) and not AscomInstalled() then
  begin
    if MsgBox('The ASCOM Platform is not installed on this computer. It is needed for the driver.' + #13#10#13#10 +
              'Download ASCOM Platform 7.1.3 from github.com/ASCOMInitiative and install it now?', mbConfirmation, MB_YESNO) = IDNO then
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
        MsgBox('The ASCOM Platform could not be downloaded: ' + GetExceptionMessage + #13#10#13#10 +
               'Install it from https://ascom-standards.org, then run this setup again.', mbError, MB_OK);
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
        MsgBox('The ASCOM Platform setup did not finish. Install it manually from https://ascom-standards.org and run this setup again.', mbError, MB_OK);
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
    RunHidden(ExpandConstant('{sys}\sc.exe'), 'stop GeminiHubAscom', C);
    RunHidden(ExpandConstant('{sys}\sc.exe'), 'config GeminiHubAscom start= disabled', C);
    RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM GeminiHubServer.exe', C);
    RunHidden(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyExe}', C);
    UninstallOld('{#OldDriverId}', 'driver');
    UninstallOld('{#OldAppId}', 'app');
  end;
  if CurStep = ssPostInstall then
  begin
    RunHidden(ExpandConstant('{app}\{#MyExe}'), '/regserver /q', C);
    if (C <> 0) or not RegKeyExists(HKLM64, 'SOFTWARE\Classes\CLSID\{8F6B2B0E-5C1D-4C9E-9A57-3E1B7A0D4C21}\LocalServer32') then
      MsgBox('The ASCOM driver could not be registered (code ' + IntToStr(C) + ').' + #13#10#13#10 +
             'Close NINA and other ASCOM programs and run this setup again. The Gemini Hub Control app itself is installed and works.', mbError, MB_OK);
  end;
end;
