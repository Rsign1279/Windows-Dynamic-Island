; Per-user installer. Built by build/package.ps1, which passes Version, Platform, Source and License.
; Contract with the app: a running instance holds the mutex Local\IslandApp, "Island.exe --quit" asks it to exit,
; "Island.exe --uninstall-integrations" removes ISLAND's hooks from other tools and exits 0 on success,
; "Island.exe --delete-data" deletes the data folder and the saved keys and exits 0 on success, and the
; HKCU Run value "ISLAND" is what the app's "launch at startup" setting toggles.

#define Exe "Island.exe"
#define AppGuid "4E6B0DD9-3F52-4129-A873-7B280552046E"

[Setup]
AppId={{{#AppGuid}}
AppName=ISLAND
AppVersion={#Version}
AppVerName=ISLAND {#Version}
AppPublisher=ISLAND contributors
AppPublisherURL=https://github.com/Rsign1279/Windows-Dynamic-Island
AppSupportURL=https://github.com/Rsign1279/Windows-Dynamic-Island/issues
VersionInfoVersion={#Copy(Version, 1, Pos("-", Version + "-") - 1)}
DefaultDirName={autopf}\ISLAND
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0.22000
#if Platform == "ARM64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
#endif
LicenseFile={#License}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\island.ico
UninstallDisplayIcon={app}\{#Exe}
; PrepareToInstall asks the app to quit first; this only ends what is still holding our files, such as a hook relay.
CloseApplications=force
RestartApplications=no
UsePreviousTasks=no
#ifdef Sign
SignTool=island
#endif

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\ISLAND"; Filename: "{app}\{#Exe}"

[Tasks]
; Only offered on a first install: afterwards the setting inside the app decides, and an upgrade must not override it.
Name: startup; Description: "Start ISLAND when I sign in"; Flags: unchecked; Check: IsFirstInstall

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ISLAND"; ValueData: """{app}\{#Exe}"""; Tasks: startup

[Run]
Filename: "{app}\{#Exe}"; Description: "Launch ISLAND"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#Exe}"; Flags: nowait; Check: ReopenAfterSilentUpgrade

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppGuid}}_is1';

var
  WasRunning: Boolean;

function IsFirstInstall: Boolean;
begin
  Result := not RegKeyExists(HKCU, UninstallKey);
end;

function ReopenAfterSilentUpgrade: Boolean;
begin
  Result := WasRunning and WizardSilent;
end;

function IsExeInUse(Exe: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if FileExists(Exe) then
    try
      Stream := TFileStream.Create(Exe, fmOpenReadWrite);
      Stream.Free;
    except
      Result := True;
    end;
end;

{ Asks this copy of ISLAND to exit and waits up to 15 seconds. True when it is no longer running. }
function QuitApp: Boolean;
var
  Exe: String;
  Code, I: Integer;
begin
  Exe := ExpandConstant('{app}\{#Exe}');
  Result := not IsExeInUse(Exe);
  if Result then
    Exit;
  Exec(Exe, '--quit', '', SW_HIDE, ewNoWait, Code);
  for I := 1 to 75 do
  begin
    Sleep(200);
    Result := not IsExeInUse(Exe);
    if Result then
      Break;
  end;
  Log(Format('Asked the running ISLAND to quit; it has exited: %d', [Ord(Result)]));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  WasRunning := IsExeInUse(ExpandConstant('{app}\{#Exe}'));
  { If it does not react, CloseApplications ends it next. }
  QuitApp;
end;

procedure RemoveIntegrations;
var
  Code: Integer;
begin
  if not Exec(ExpandConstant('{app}\{#Exe}'), '--uninstall-integrations', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log(Format('Removing agent integrations: exit code %d', [Code]));
  if Code <> 0 then
    SuppressibleMsgBox('ISLAND could not remove its hooks from every coding agent. '
      + 'Delete the entries that mention "island-hook" from your agents'' settings, or they will report a missing program.', mbInformation, MB_OK, IDOK);
end;

procedure RemoveRunValue;
var
  Command: String;
begin
  { A portable copy may own the value, so only delete one that points into this folder. }
  if RegQueryStringValue(HKCU, RunKey, 'ISLAND', Command) and
     (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Command)) > 0) then
    RegDeleteValue(HKCU, RunKey, 'ISLAND');
end;

{ The app does it, before its files are removed: saved keys are in Credential Manager, not in the folder. }
procedure OfferToDeleteData;
var
  Data: String;
  Code: Integer;
begin
  if UninstallSilent then
    Exit;
  Data := ExpandConstant('{localappdata}\Island');
  if MsgBox('Also delete your ISLAND settings, clipboard history, logs and saved keys?' + #13#10 + Data, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then
    Exit;
  if not Exec(ExpandConstant('{app}\{#Exe}'), '--delete-data', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Log(Format('Deleting user data: exit code %d', [Code]));
  if Code <> 0 then
    MsgBox('Some data could not be deleted. Delete the folder yourself, and in Windows Credential Manager the entries that start with "ISLAND/":'
      + #13#10 + Data, mbInformation, MB_OK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then
  begin
    if not QuitApp then
    begin
      SuppressibleMsgBox('ISLAND is still running. Quit it and uninstall again.', mbError, MB_OK, IDOK);
      Abort;
    end;
    RemoveIntegrations;
    RemoveRunValue;
    OfferToDeleteData;
  end;
end;
