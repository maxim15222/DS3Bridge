#define MyAppName "DS3Bridge"
#define MyAppVersion "0.3.0"
#define MyAppExeName "DS3Bridge.exe"
#define MyAppPublisher "DS3Bridge"
#define BthMsiName "BthPS3-3.2.1.msi"
#define ViGEmName "ViGEmBus-1.22.0.exe"
#define DriverInfName "DS3BridgeWinUSB.inf"

[Setup]
AppId={{B4E7C3D9-2A1F-4C6B-9F5A-7D8E1B2C3A4F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\DS3Bridge
DefaultGroupName=DS3Bridge
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableDirPage=yes
DisableReadyPage=yes
DisableFinishedPage=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=DS3Bridge-Setup-{#MyAppVersion}
SetupIconFile=..\src\DS3Bridge.App\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
VersionInfoVersion=0.3.0.0
VersionInfoDescription=DS3Bridge Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "..\publish\app\DS3Bridge.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\installers\BthPS3-3.2.1.msi"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "..\installers\ViGEmBus-1.22.0.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "..\driver\package\DS3BridgeWinUSB.inf"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "..\driver\package\ds3bridge.cat"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "..\driver\ds3bridge.cer"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "..\driver\ds3bridge.cer"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "configure-bthps3.ps1"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "uninstall-driver.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{group}\DS3Bridge"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--show"; WorkingDir: "{app}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DS3Bridge"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\DS3Bridge"; ValueType: none; ValueName: "FirstRunDone"; Flags: deletevalue
Root: HKCU; Subkey: "Software\DS3Bridge"; ValueType: none; ValueName: ""; Flags: uninsdeletekey

[Run]
Filename: "{win}\System32\shutdown.exe"; Parameters: "/r /t 5"; Description: "Перезагрузить компьютер"; Flags: nowait postinstall skipifsilent shellexec
Filename: "{app}\{#MyAppExeName}"; Parameters: "--show"; Description: "Запустить DS3Bridge сейчас"; Flags: nowait postinstall skipifsilent unchecked

[UninstallRun]
Filename: "{win}\System32\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\uninstall-driver.ps1"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveDS3BridgeDriver"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\DS3Bridge"
Type: filesandordirs; Name: "{app}\tools"

[Messages]
russian.FinishedLabel=DS3Bridge установлен.%n%nПерезагрузите компьютер, чтобы активировать драйвер Bluetooth. После перезагрузки программа запустится автоматически и покажет, как подключить геймпад.
russian.FinishedLabelNoIcons=DS3Bridge установлен.%n%nПерезагрузите компьютер, чтобы активировать драйвер Bluetooth. После перезагрузки программа запустится автоматически и покажет, как подключить геймпад.

[Code]
function RunWait(const FileName, Params: String): Integer;
var
  ExitCode: Integer;
begin
  if not Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    Result := -1
  else
    Result := ExitCode;
end;

procedure Fail(const Message: String);
begin
  RaiseException(Message);
end;

procedure SetStatus(const Text: String);
begin
  if not WizardSilent then
  begin
    WizardForm.StatusLabel.Caption := Text;
    WizardForm.Refresh;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Exec(ExpandConstant('{win}\System32\taskkill.exe'), '/im DS3Bridge.exe /f', '',
       SW_HIDE, ewWaitUntilTerminated, ExitCode);
  Sleep(300);
  Result := '';
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result :=
    'Будут установлены:' + NewLine +
    Space + '- BthPS3 3.2.1 (Bluetooth-драйвер)' + NewLine +
    Space + '- ViGEmBus 1.22.0 (виртуальный Xbox 360)' + NewLine +
    Space + '- WinUSB-драйвер геймпада' + NewLine + NewLine +
    'После установки потребуется перезагрузить компьютер.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
  LogDir: String;
  MsiLog: String;
begin
  if CurStep <> ssPostInstall then
    exit;

  LogDir := ExpandConstant('{localappdata}\DS3Bridge\logs');
  ForceDirectories(LogDir);
  MsiLog := LogDir + '\bthps3-msi.log';

  SetStatus('Установка доверенного сертификата...');

  ExitCode := RunWait(ExpandConstant('{win}\System32\certutil.exe'),
    '-addstore -f Root "' + ExpandConstant('{tmp}\ds3bridge.cer') + '"');
  if ExitCode <> 0 then
    Fail('Не удалось установить сертификат в хранилище Root (код ' + IntToStr(ExitCode) + ').');

  ExitCode := RunWait(ExpandConstant('{win}\System32\certutil.exe'),
    '-addstore -f TrustedPublisher "' + ExpandConstant('{tmp}\ds3bridge.cer') + '"');
  if ExitCode <> 0 then
    Fail('Не удалось установить сертификат в хранилище TrustedPublisher (код ' + IntToStr(ExitCode) + ').');

  SetStatus('Установка драйвера BthPS3 (может занять до минуты)...');

  ExitCode := RunWait(ExpandConstant('{win}\System32\msiexec.exe'),
    '/i "' + ExpandConstant('{tmp}\{#BthMsiName}') + '" /qn /norestart USE_MODERN=true /l*v "' + MsiLog + '"');
  if (ExitCode <> 0) and (ExitCode <> 3010) then
    Fail('Не удалось установить BthPS3 (код ' + IntToStr(ExitCode) + '). Лог: ' + MsiLog);

  SetStatus('Настройка BthPS3...');

  ExitCode := RunWait(ExpandConstant('{win}\System32\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\configure-bthps3.ps1') +
    '" -LogPath "' + LogDir + '\bthps3-config.log"');
  if ExitCode <> 0 then
    Fail('Не удалось настроить BthPS3 (код ' + IntToStr(ExitCode) + '). Лог: ' + LogDir + '\bthps3-config.log');

  SetStatus('Установка ViGEmBus...');

  ExitCode := RunWait(ExpandConstant('{tmp}\{#ViGEmName}'), '/exenoui /qn /norestart');
  if (ExitCode <> 0) and (ExitCode <> 3010) then
    Fail('Не удалось установить ViGEmBus (код ' + IntToStr(ExitCode) + ').');

  SetStatus('Установка USB-драйвера WinUSB...');

  ExitCode := RunWait(ExpandConstant('{win}\System32\pnputil.exe'),
    '/add-driver "' + ExpandConstant('{tmp}\{#DriverInfName}') + '" /install');
  if ExitCode <> 0 then
  begin
    // With no controller attached, /install may report no matching devices.
    // The package still needs to be in the Driver Store for the next plug-in.
    ExitCode := RunWait(ExpandConstant('{win}\System32\pnputil.exe'),
      '/add-driver "' + ExpandConstant('{tmp}\{#DriverInfName}') + '"');
    if ExitCode <> 0 then
      Fail('Не удалось установить USB-драйвер (код ' + IntToStr(ExitCode) + ').');
    Exec(ExpandConstant('{win}\System32\pnputil.exe'), '/scan-devices', '',
         SW_HIDE, ewWaitUntilTerminated, ExitCode);
  end;

  // BthPS3 ships an auto-updater; keep the installer's tested driver version pinned.
  if FileExists(ExpandConstant('{commonpf}\Nefarius Software Solutions\BthPS3\nefarius_BthPS3_Updater.exe')) then
    RunWait(ExpandConstant('{commonpf}\Nefarius Software Solutions\BthPS3\nefarius_BthPS3_Updater.exe'),
      '--uninstall --silent');
end;
