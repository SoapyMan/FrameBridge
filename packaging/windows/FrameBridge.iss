; FrameBridge for Windows: a per-user install (no administrator rights) of the
; self-contained helper, with the Frame package next to it for "Set up the
; Frame…". Built by build.ps1, which passes Version, PublishDir and AppImage.

#ifndef Version
  #error Run packaging\windows\build.ps1
#endif

[Setup]
AppId={{6F0C7B4E-2E7B-4C61-9D52-5E3A1F0B7C21}
AppName=FrameBridge
AppVersion={#Version}
AppPublisher=FrameBridge
DefaultDirName={localappdata}\Programs\FrameBridge
DefaultGroupName=FrameBridge
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=FrameBridge-{#Version}-setup
SetupIconFile=..\framebridge.ico
UninstallDisplayIcon={app}\FrameBridge.exe
LicenseFile=..\..\LICENSE
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
en.Autostart=Start FrameBridge when I sign in to Windows
ru.Autostart=Запускать FrameBridge при входе в Windows
en.NoSsh=FrameBridge connects to the Frame with Windows' OpenSSH client, which isn't installed.%n%nInstall it now? Windows asks for administrator rights. You can also do it later in "Set up the Frame…".
ru.NoSsh=FrameBridge подключается к Frame через клиент OpenSSH из Windows, а он не установлен.%n%nУстановить его сейчас? Windows спросит права администратора. Это можно сделать и позже в «Настроить Frame…».
en.NoSshStill=The OpenSSH client is still missing. Add it in Settings → Apps → Optional features, or later in "Set up the Frame…".
ru.NoSshStill=Клиент OpenSSH всё ещё не установлен. Добавьте его в Параметры → Приложения → Дополнительные компоненты или позже в «Настроить Frame…».
en.RemoveSettings=Also delete FrameBridge's settings and log?%n%n%1%n%2%n%nThe SSH key %3 is kept: it is still in the Frame's authorized_keys.
ru.RemoveSettings=Удалить и настройки и журнал FrameBridge?%n%n%1%n%2%n%nSSH-ключ %3 остаётся: он всё ещё записан в authorized_keys на Frame.

[Tasks]
Name: "autostart"; Description: "{cm:Autostart}"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "{#AppImage}"; DestDir: "{app}\frame"; Flags: ignoreversion

[InstallDelete]
; An older Frame package would be picked up next to the new one.
Type: files; Name: "{app}\frame\FrameBridge-*-aarch64.AppImage"

[Icons]
Name: "{group}\FrameBridge"; Filename: "{app}\FrameBridge.exe"
Name: "{group}\{cm:UninstallProgram,FrameBridge}"; Filename: "{uninstallexe}"

[Registry]
; The same value the helper's "Start with Windows" item sets.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FrameBridge"; \
  ValueData: """{app}\FrameBridge.exe"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\FrameBridge.exe"; Description: "{cm:LaunchProgram,FrameBridge}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /im FrameBridge.exe /f"; Flags: runhidden; RunOnceId: "StopFrameBridge"

[Code]
// Windows' own OpenSSH client (an optional feature, there by default since
// 1809). Checked without file system redirection: the installer is 32-bit.
function SshInstalled: Boolean;
var
  Redirected: Boolean;
begin
  Redirected := EnableFsRedirection(False);
  try
    Result := FileExists(ExpandConstant('{win}\System32\OpenSSH\ssh.exe'));
  finally
    EnableFsRedirection(Redirected);
  end;
end;

// After the files are in: offer to add the OpenSSH client when it's missing.
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if (CurStep <> ssPostInstall) or WizardSilent or SshInstalled then
    Exit;
  if MsgBox(CustomMessage('NoSsh'), mbConfirmation, MB_YESNO) <> IDYES then
    Exit;
  ShellExec('runas', 'powershell.exe',
    '-NoProfile -Command "Add-WindowsCapability -Online -Name OpenSSH.Client~~~~0.0.1.0"',
    '', SW_SHOW, ewWaitUntilTerminated, Code);
  if not SshInstalled then
    MsgBox(CustomMessage('NoSshStill'), mbInformation, MB_OK);
end;

// After the files are gone: offer to delete the settings (%APPDATA%) and the
// log (%LOCALAPPDATA%) too. A silent uninstall keeps them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Settings, Logs, Key: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;
  Settings := ExpandConstant('{userappdata}\FrameBridge');
  Logs := ExpandConstant('{localappdata}\FrameBridge');
  Key := ExpandConstant('{%USERPROFILE}\.ssh\framebridge_rsa');
  if UninstallSilent or not (DirExists(Settings) or DirExists(Logs)) then
    Exit;
  if MsgBox(FmtMessage(CustomMessage('RemoveSettings'), [Settings, Logs, Key]), mbConfirmation, MB_YESNO) = IDYES then
  begin
    DelTree(Settings, True, True, True);
    DelTree(Logs, True, True, True);
  end;
end;
