; QuickPane one-click installer script for Inno Setup (https://jrsoftware.org/isinfo.php).
;
; This produces a single QuickPaneSetup-<version>-release.exe in the Output folder beside app. QuickPane is a user-mode app that only writes
; HKCU keys, and the installer runs without administrator rights (PrivilegesRequired=lowest). It installs
; the executable, creates a Start menu shortcut and an optional desktop shortcut, registers the
; "Pin to Quick Pane" folder verb, adds a startup entry, and launches the app. Uninstall preserves the
; user's groups and settings under %APPDATA%\QuickPane.
;
; To build: open this file in Inno Setup 6.3 or later, then press Compile. Build QuickPane.sln in Visual Studio
; first so QuickPane.exe exists at the path in [Files].

#define MyAppName "QuickPane"
#define MyAppVersion "3.13.1"
#define MyAppPublisher "PlexPixel"
#define MyAppExe "QuickPane.exe"

[Setup]
AppId={{A1C3E5F7-2B4D-6E8F-0A1C-3E5F7B9D1A2C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\{#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
OutputDir=..\Output
OutputBaseFilename=QuickPaneSetup-{#MyAppVersion}-release
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; Build Release|x64 first so this path exists.
Source: "QuickPane\bin\x64\Release\{#MyAppExe}"; DestDir: "{app}"; Flags: ignoreversion
; The .config carries the per-monitor DPI switch, so it ships beside the executable.
Source: "QuickPane\bin\x64\Release\{#MyAppExe}.config"; DestDir: "{app}"; Flags: ignoreversion
; The GPLv3 text ships with the program.
Source: "LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
; The MIT notice for the code ported from jprisant's fork is installed with the program.
Source: "NOTICE.md"; DestDir: "{app}"; DestName: "NOTICE.txt"; Flags: ignoreversion

[Icons]
; QuickPane spends its life in the tray, so without a launcher here the only way back in after the app
; is closed is to run the installer again. The Start menu entry goes straight into {userprograms}
; rather than a program group, which is the same path the app repairs at every start, so the installer
; and the app maintain one shortcut between them instead of two competing ones.
Name: "{userprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Comment: "QuickPane sidebar for File Explorer"
Name: "{userdesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Comment: "QuickPane sidebar for File Explorer"; Tasks: desktopicon

[Registry]
; "Pin to Quick Pane" on any folder.
Root: HKCU; Subkey: "Software\Classes\Directory\shell\QuickPanePin"; ValueType: string; ValueName: ""; ValueData: "Pin to Quick Pane"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\QuickPanePin"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExe}"
Root: HKCU; Subkey: "Software\Classes\Directory\shell\QuickPanePin\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExe}"" --pin ""%1"""

; "Pin to Quick Pane" on the folder background (empty area inside a folder).
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\QuickPanePin"; ValueType: string; ValueName: ""; ValueData: "Pin to Quick Pane"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\QuickPanePin\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExe}"" --pin ""%V"""

; Start with Windows.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "QuickPane"; ValueData: """{app}\{#MyAppExe}"""; Flags: uninsdeletevalue

[Dirs]
Name: "{userappdata}\QuickPane\Groups"

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "Launch QuickPane"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Ask the app to close rather than killing it. A force kill reads as a crash to the watchdog, which
; answers by relaunching QuickPane in the middle of the uninstall, and it also skips the teardown that
; restores every Explorer window's layout. The verb blocks until the app and its watchdog are both gone.
Filename: "{app}\{#MyAppExe}"; Parameters: "--exit"; Flags: runhidden waituntilterminated; RunOnceId: "StopQuickPane"

[Code]
const
  SizerKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\Modules\GlobalSettings\Sizer';
  SizerValue = 'PageSpaceControlSizer';
  NavPaneMarker = '{app}\navpane-hidden.txt';

{ Explorer keeps the width of its navigation pane in the first 4 bytes of this value, and whether it is shown in the
  next 4. New Explorer windows read it. The pane of QuickPane takes the navigation pane's place. A navigation pane
  that is hidden already stays as it is, and the uninstaller leaves it hidden then. }
procedure HideNavigationPane;
var
  Data: AnsiString;
begin
  if not RegQueryBinaryValue(HKCU, SizerKey, SizerValue, Data) or (Length(Data) < 8) then
    Data := #$a0#0#0#0#1#0#0#0#0#0#0#0#$ec#$03#0#0;
  if Data[5] = #0 then Exit;
  Data[5] := #0;
  if RegWriteBinaryValue(HKCU, SizerKey, SizerValue, Data) then
    SaveStringToFile(ExpandConstant(NavPaneMarker), 'The installer hid Explorer''s navigation pane.', False);
end;

{ The navigation pane comes back with QuickPane's removal, when the installer was the one that hid it. }
procedure ShowNavigationPaneAgain;
var
  Data: AnsiString;
begin
  if not FileExists(ExpandConstant(NavPaneMarker)) then Exit;
  if RegQueryBinaryValue(HKCU, SizerKey, SizerValue, Data) and (Length(Data) >= 8) then
  begin
    Data[5] := #1;
    RegWriteBinaryValue(HKCU, SizerKey, SizerValue, Data);
  end;
  DeleteFile(ExpandConstant(NavPaneMarker));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then HideNavigationPane;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then ShowNavigationPaneAgain;
end;

{ Same reasoning on the way in: an upgrade over a running copy has to stop it before the executable can
  be replaced, and Inno's own force-close would look like a crash to the watchdog. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Exe: String;
begin
  Result := '';
  Exe := ExpandConstant('{app}\{#MyAppExe}');
  if FileExists(Exe) then
    Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
