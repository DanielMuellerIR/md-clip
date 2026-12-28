#ifndef PublishDir
  #error PublishDir fehlt. Bitte build.ps1 aufrufen.
#endif
#ifndef ProductVersion
  #error ProductVersion fehlt. Bitte build.ps1 aufrufen.
#endif
#ifndef TargetArchitecture
  #error TargetArchitecture fehlt. Bitte build.ps1 aufrufen.
#endif
#ifndef InstallerName
  #error InstallerName fehlt. Bitte build.ps1 aufrufen.
#endif
#ifndef RetiredPerlDocs
  #error RetiredPerlDocs fehlt. Bitte build.ps1 aufrufen.
#endif

[Setup]
AppId={{61A4C02F-0949-4BAD-98D1-1D1100C77963}
AppName=md-clip
AppVersion={#ProductVersion}
AppPublisher=Daniel Müller
AppPublisherURL=https://github.com/DanielMuellerIR/md-clip
DefaultDirName={localappdata}\Programs\md-clip
DisableDirPage=yes
DefaultGroupName=md-clip
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\md-clip-app.exe
PrivilegesRequired=lowest
MinVersion=10.0.22000
#if TargetArchitecture == "arm64"
ArchitecturesAllowed=arm64 and x64compatible
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
#endif
VersionInfoVersion={#ProductVersion}
SetupIconFile=..\App\md-clip.ico
OutputBaseFilename={#InstallerName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
LanguageDetectionMethod=uilanguage
UsePreviousLanguage=no
ShowLanguageDialog=no
ChangesEnvironment=yes
SetupLogging=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.AddToPath=Add md-clip to the user PATH
english.PathError=The user PATH could not be updated. Check the setup log for details.
english.Convert=Convert
english.Preview=Preview
english.Undo=Undo
english.Settings=Settings
english.ClosePreviews=Close all md-clip previews. If a portable copy has an active backup, wait for it to expire and try again.

german.AddToPath=md-clip zum Benutzer-PATH hinzufügen
german.PathError=Der Benutzer-PATH konnte nicht aktualisiert werden. Details stehen im Installationsprotokoll.
german.Convert=Konvertieren
german.Preview=Vorschau
german.Undo=Rückgängig
german.Settings=Einstellungen
german.ClosePreviews=Alle md-clip-Vorschauen schließen. Bei einer portablen Kopie das Ende der Sicherungsfrist abwarten und erneut versuchen.

[Tasks]
Name: "addtopath"; Description: "{cm:AddToPath}"; Flags: unchecked

[InstallDelete]
; Nur die bekannten Namen der jeweils anderen Sprache entfernen.
Type: files; Name: "{group}\md-clip – Konvertieren.lnk"; Languages: english
Type: files; Name: "{group}\md-clip – Vorschau.lnk"; Languages: english
Type: files; Name: "{group}\md-clip – Rückgängig.lnk"; Languages: english
Type: files; Name: "{group}\md-clip – Einstellungen.lnk"; Languages: english
Type: files; Name: "{group}\md-clip – Convert.lnk"; Languages: german
Type: files; Name: "{group}\md-clip – Preview.lnk"; Languages: german
Type: files; Name: "{group}\md-clip – Undo.lnk"; Languages: german
Type: files; Name: "{group}\md-clip – Settings.lnk"; Languages: german
; Symboldateien aus älteren Paketen beim Update entfernen.
Type: files; Name: "{app}\md-clip-app.pdb"
Type: files; Name: "{app}\md-clip.pdb"
Type: files; Name: "{app}\MdClip.Core.pdb"
Type: files; Name: "{app}\update-public.pem"
Type: files; Name: "{app}\update-url.txt"

[Files]
Source: "{#RetiredPerlDocs}"; Flags: dontcopy
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\md-clip – {cm:Convert}"; Filename: "{app}\md-clip-app.exe"; WorkingDir: "{app}"
Name: "{group}\md-clip – {cm:Preview}"; Filename: "{app}\md-clip-app.exe"; Parameters: "--preview"; WorkingDir: "{app}"
Name: "{group}\md-clip – {cm:Undo}"; Filename: "{app}\md-clip-app.exe"; Parameters: "--undo"; WorkingDir: "{app}"
Name: "{group}\md-clip – {cm:Settings}"; Filename: "{app}\md-clip-app.exe"; Parameters: "--settings"; WorkingDir: "{app}"

[Code]
const
  EnvironmentKey = 'Environment';
  PathOwnerKey = 'Software\md-clip\Installer';
  PathOwnerValue = 'PathEntry';
  PathCreatedValue = 'PathCreated';
  RegString = 1;
  RegExpandString = 2;
  PathTypeFlags = $10000006; { Beide Stringtypen zulassen, ohne Variablen zu expandieren. }

function RegGetValue(RootKey: Cardinal; SubKey, ValueName: string;
  Flags: Cardinal; var ValueType: Cardinal; Data: Cardinal; var DataSize: Cardinal): LongInt;
  external 'RegGetValueW@advapi32.dll stdcall';

function ReadUserPath(var Value: string; var ValueType: Cardinal): Boolean;
var
  Size: Cardinal;
begin
  Value := '';
  ValueType := 0;
  if not RegValueExists(HKCU, EnvironmentKey, 'Path') then begin
    Result := True;
    Exit;
  end;
  Size := 0;
  Result := (RegGetValue(HKEY_CURRENT_USER, EnvironmentKey, 'Path', PathTypeFlags,
    ValueType, 0, Size) = 0) and
    RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Value);
end;

function WriteUserPath(Value: string; ValueType: Cardinal): Boolean;
begin
  if ValueType = RegString then
    Result := RegWriteStringValue(HKCU, EnvironmentKey, 'Path', Value)
  else
    Result := RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Value);
end;

function ComparablePath(Entry: string): string;
begin
  Entry := Trim(Entry);
  if (Length(Entry) >= 2) and (Entry[1] = '"') and (Entry[Length(Entry)] = '"') then
    Entry := Copy(Entry, 2, Length(Entry) - 2);
  Result := RemoveBackslashUnlessRoot(Entry);
end;

{ Sucht ein vollständiges Segment. Beim Entfernen zählen nur eigene Einträge. }
function FindPathEntry(Value, Directory: string; Exact: Boolean; var First, Last: Integer): Boolean;
var
  StartAt, EndAt: Integer;
  Entry: string;
begin
  Result := False;
  StartAt := 1;
  for EndAt := 1 to Length(Value) + 1 do begin
    if EndAt <= Length(Value) then
      if Value[EndAt] <> ';' then Continue;
    Entry := Copy(Value, StartAt, EndAt - StartAt);
    if (Exact and (Entry = Directory)) or
      ((not Exact) and (CompareText(ComparablePath(Entry), ComparablePath(Directory)) = 0)) then begin
      First := StartAt;
      Last := EndAt - 1;
      Result := True;
    end;
    StartAt := EndAt + 1;
  end;
end;

procedure ClearPathOwner;
begin
  RegDeleteValue(HKCU, PathOwnerKey, PathOwnerValue);
  RegDeleteValue(HKCU, PathOwnerKey, PathCreatedValue);
  RegDeleteKeyIfEmpty(HKCU, PathOwnerKey);
  RegDeleteKeyIfEmpty(HKCU, 'Software\md-clip');
end;

function RemoveOwnedPathEntry: Boolean;
var
  Directory, Value: string;
  ValueType, Created: Cardinal;
  First, Last: Integer;
begin
  Result := True;
  if not RegQueryStringValue(HKCU, PathOwnerKey, PathOwnerValue, Directory) then Exit;
  if Directory = '' then Exit;
  if not ReadUserPath(Value, ValueType) then begin
    Result := False;
    Exit;
  end;
  if FindPathEntry(Value, Directory, True, First, Last) then begin
    if First > 1 then
      First := First - 1
    else if Last < Length(Value) then
      Last := Last + 1;
    Delete(Value, First, Last - First + 1);
    Created := 0;
    RegQueryDWordValue(HKCU, PathOwnerKey, PathCreatedValue, Created);
    if (Value = '') and (Created = 1) and (ValueType = RegExpandString) then
      Result := RegDeleteValue(HKCU, EnvironmentKey, 'Path')
    else
      Result := WriteUserPath(Value, ValueType);
  end;
  if Result then ClearPathOwner;
end;

function AddPathEntry(Directory: string): Boolean;
var
  Value, OwnedDirectory: string;
  ValueType, Created: Cardinal;
  First, Last: Integer;
begin
  Result := False;
  if (Pos(';', Directory) > 0) or (Pos('%', Directory) > 0) then Exit;
  if RegQueryStringValue(HKCU, PathOwnerKey, PathOwnerValue, OwnedDirectory) and
    (OwnedDirectory <> Directory) and (not RemoveOwnedPathEntry) then Exit;
  if not ReadUserPath(Value, ValueType) then Exit;
  if FindPathEntry(Value, Directory, False, First, Last) then begin
    Result := True;
    Exit;
  end;
  if Value <> '' then Value := Value + ';';
  Value := Value + Directory;
  if Length(Value) > 32766 then Exit;

  Created := 0;
  if ValueType = 0 then Created := 1;
  { Erst den Besitzer vermerken, damit auch eine spätere Deinstallation den Eintrag kennt. }
  if not RegWriteDWordValue(HKCU, PathOwnerKey, PathCreatedValue, Created) then Exit;
  if not RegWriteStringValue(HKCU, PathOwnerKey, PathOwnerValue, Directory) then begin
    ClearPathOwner;
    Exit;
  end;
  Result := WriteUserPath(Value, ValueType);
  if not Result then ClearPathOwner;
end;

procedure ReportPathError;
begin
  Log('User PATH could not be updated.');
  SuppressibleMsgBox(CustomMessage('PathError'), mbError, MB_OK, IDOK);
end;

function GetCurrentProcessId: Cardinal;
  external 'GetCurrentProcessId@kernel32.dll stdcall';
function ProcessIdToSessionId(ProcessId: Cardinal; var SessionId: Cardinal): Boolean;
  external 'ProcessIdToSessionId@kernel32.dll stdcall';

function ExistingInstallation: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\md-clip.exe')) or
            FileExists(ExpandConstant('{app}\md-clip-app.exe'));
end;

{ Auch ältere CLIs sprechen die sitzungsweite Pipe an. Vor ihrem Aufruf
  einen fremden Dienst mitsamt Vorschau und Sicherung unangetastet lassen. }
function CheckClipboardHelper(Cli: string; var Active: Boolean): Boolean;
var
  Locator, Services, Helpers: Variant;
  SessionId: Cardinal;
begin
  Result := False;
  try
    if not ProcessIdToSessionId(GetCurrentProcessId, SessionId) then Exit;
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\cimv2');
    Helpers := Services.ExecQuery(
      'SELECT ExecutablePath FROM Win32_Process WHERE SessionId = ' + IntToStr(SessionId) +
      ' AND Name = "md-clip.exe" AND CommandLine LIKE "%--internal-clipboard-server%"');
    Active := Helpers.Count <> 0;
    if not Active then Result := True
    else if Helpers.Count = 1 then
      Result := CompareText(Helpers.ItemIndex(0).ExecutablePath, Cli) = 0;
  except
    Log('Clipboard service query failed: ' + GetExceptionMessage);
  end;
end;

function StopClipboardHelper: Boolean;
var
  Cli: string;
  Code: Integer;
  Active: Boolean;
begin
  Cli := ExpandConstant('{app}\md-clip.exe');
  { Eine Erstinstallation ersetzt keine laufende Installation. }
  Result := True;
  if not ExistingInstallation then Exit;
  Result := CheckClipboardHelper(Cli, Active);
  if not Result or not Active then Exit;
  Result := False;
  if FileExists(Cli) and FileExists(ExpandConstant('{app}\MdClip.Core.dll')) then begin
    if Exec(Cli, '--internal-stop-for-setup', '', SW_HIDE, ewWaitUntilTerminated, Code) then begin
      { Exit 1 meldet insbesondere eine offene Vorschau. Nie übergehen. }
      if (Code = 0) or (Code = 1) then begin
        Result := Code = 0;
        Exit;
      end;
    end;
  end;

end;

var
  HasPriorInstallation: Boolean;

function FileAttributes(FileName: string): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function OwnedPerlDoc(RelativePath: string): string;
var
  AppDir, Candidate, Probe: string;
  Attributes: Cardinal;
begin
  Result := '';
  AppDir := ExpandConstant('{app}');
  Candidate := AppDir + '\tools\perl\' + RelativePath;
  Probe := Candidate;
  while Length(Probe) >= Length(AppDir) do begin
    Attributes := FileAttributes(Probe);
    { Junctions und Symlinks können aus der Installation hinausführen. }
    if (Attributes = $FFFFFFFF) or ((Attributes and $400) <> 0) then Exit;
    Probe := ExtractFileDir(Probe);
    if Probe = AppDir then begin
      if (FileAttributes(AppDir) and $400) <> 0 then Exit;
      Break;
    end;
  end;
  Result := Candidate;
end;

procedure RemoveRetiredPerlDocs;
var
  Lines: TArrayOfString;
  Line, Path: string;
  Index: Integer;
begin
  try
    ExtractTemporaryFile('RetiredPerlDocs.txt');
    if not LoadStringsFromFile(ExpandConstant('{tmp}\RetiredPerlDocs.txt'), Lines) then Exit;
    for Index := 0 to GetArrayLength(Lines) - 1 do begin
      Line := Lines[Index];
      Path := OwnedPerlDoc(Copy(Line, 66, Length(Line)));
      if (Path <> '') and FileExists(Path) then begin
        if CompareText(GetSHA256OfFile(Path), Copy(Line, 1, 64)) = 0 then begin
          if not DeleteFile(Path) then Log('Alte Perl-Handbuchseite blieb erhalten: ' + Path);
        end;
      end;
    end;
  except
    Log('Alte Perl-Handbuchseiten konnten nicht vollständig bereinigt werden: ' + GetExceptionMessage);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
begin
  Result := '';
  HasPriorInstallation := ExistingInstallation;
  if not StopClipboardHelper then
    Result := CustomMessage('ClosePreviews');
end;

function InitializeUninstall: Boolean;
begin
  Result := StopClipboardHelper;
  if not Result then
    SuppressibleMsgBox(CustomMessage('ClosePreviews'), mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  if HasPriorInstallation then RemoveRetiredPerlDocs;
  if WizardIsTaskSelected('addtopath') then begin
    if not AddPathEntry(ExpandConstant('{app}')) then ReportPathError;
  end else if not RemoveOwnedPathEntry then ReportPathError;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    if not RemoveOwnedPathEntry then ReportPathError;
end;
