; KlarBlock Installer (Inno Setup 6)
; Wird von GitHub Actions gebaut: iscc /DAppVersion=2.0.0 installer\KlarBlock.iss

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif
#define AppName "KlarBlock"
#define ServiceName "KlarBlock"

[Setup]
AppId={{7B3E2C1A-6F4D-4B8E-9C2A-5D1E8F0A9B47}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=KlarBlock
AppPublisherURL=https://github.com/m64hub/klarblock
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\output
OutputBaseFilename=KlarBlock-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\KlarBlock.exe
UninstallDisplayName={#AppName}
LicenseFile=..\LICENSE
CloseApplications=no
SetupLogging=yes
VersionInfoVersion={#AppVersion}
VersionInfoDescription=KlarBlock Setup

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\lists\*"; DestDir: "{app}\lists"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\KlarBlock"; Filename: "{app}\KlarBlock.exe"; Parameters: "--status"

[Registry]
; Tray-App startet bei jeder Anmeldung (für alle Benutzer)
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KlarBlock"; ValueData: """{app}\KlarBlock.exe"""; Flags: uninsdeletevalue

[Run]
Filename: "{sys}\sc.exe"; Parameters: "create {#ServiceName} binPath= ""\""{app}\KlarBlock.exe\"" --service"" start= auto DisplayName= ""KlarBlock"""; Flags: runhidden waituntilterminated; StatusMsg: "Dienst wird eingerichtet ..."
Filename: "{sys}\sc.exe"; Parameters: "config {#ServiceName} binPath= ""\""{app}\KlarBlock.exe\"" --service"" start= auto"; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "description {#ServiceName} ""Sperrt Pornoseiten und Umgehungs-Tools (KlarBlock)."""; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "failure {#ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/5000"; Flags: runhidden waituntilterminated
Filename: "{sys}\sc.exe"; Parameters: "start {#ServiceName}"; Flags: runhidden waituntilterminated; StatusMsg: "Dienst wird gestartet ..."
Filename: "{app}\KlarBlock.exe"; Description: "KlarBlock jetzt einrichten"; Flags: postinstall nowait runasoriginaluser

[UninstallRun]
Filename: "{app}\KlarBlock.exe"; Parameters: "--cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "Cleanup"
Filename: "{sys}\sc.exe"; Parameters: "stop {#ServiceName}"; Flags: runhidden waituntilterminated; RunOnceId: "StopService"
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im KlarBlock.exe"; Flags: runhidden waituntilterminated; RunOnceId: "KillApp"
Filename: "{sys}\sc.exe"; Parameters: "delete {#ServiceName}"; Flags: runhidden waituntilterminated; RunOnceId: "DeleteService"

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\KlarBlock"
Type: filesandordirs; Name: "{app}"

[Code]
function StateFile(): String;
begin
  Result := ExpandConstant('{commonappdata}\KlarBlock\state.json');
end;

// Deinstallieren ist nur erlaubt, nachdem die Deinstallation in KlarBlock angefordert,
// die Wartezeit abgewartet und bestätigt wurde. Dann steht "uninstallConfirmed": true im Zustand.
// Ohne Einrichtung (state.json fehlt oder setupDone fehlt) ist Deinstallieren frei möglich.
function UninstallAllowed(): Boolean;
var
  Json: AnsiString;
begin
  Result := True;
  if not LoadStringFromFile(StateFile(), Json) then exit;
  if Pos('"setupDone": true', Json) = 0 then exit;
  Result := Pos('"uninstallConfirmed": true', Json) > 0;
end;

function InitializeUninstall(): Boolean;
var
  Code: Integer;
begin
  Result := UninstallAllowed();
  if not Result then
  begin
    SuppressibleMsgBox(
      'KlarBlock kann nur über die App deinstalliert werden.' + #13#10 + #13#10 +
      'Öffne KlarBlock (Schild-Symbol unten rechts), fordere die Deinstallation an, ' +
      'beantworte die Fragen und warte die Wartezeit ab. Danach startet die Deinstallation automatisch.',
      mbInformation, MB_OK, IDOK);
    ExecAsOriginalUser(ExpandConstant('{app}\KlarBlock.exe'), '--status', '', SW_SHOWNORMAL, ewNoWait, Code);
  end;
end;

// Bei Updates: Dienst und App vor dem Kopieren anhalten
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im KlarBlock.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(1500);
  Result := '';
end;
