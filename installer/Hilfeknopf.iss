; Installer für GetHelp, das Programm beim Kunden (Inno Setup). Aufruf über installer\bauen.ps1.
;
; Es gibt einen Installer für alle Kunden. Server, Telefon und Betreuer sind eingebaut, der Kundencode
; kommt bei der Einrichtung dazu. Der Installer tauscht ihn beim Server gegen den dauerhaften Zugang des PCs,
; danach darf er ablaufen. Eingegeben wird er im Assistenten oder ohne Rückfragen mit
;   GetHelp-Setup.exe /VERYSILENT /NORESTART /KUNDENCODE=XXXX-XXXX-XXXX-XXXX-XXXX
; Bei einem Update bleibt der Zugang erhalten, die übrigen Vorgaben kommen aus dem neuen Installer.
; Bis 0.6 hieß das Programm Hilfe-Knopf. Ein Update bleibt in dessen Ordner und räumt Exe, Symbole und Autostart mit dem
; alten Namen weg. hilfeknopf.json und die Ordner in AppData behalten ihren Namen, sonst wären die Daten der Benutzer weg.

#ifndef AppVersion
  #error Bitte über installer\bauen.ps1 bauen.
#endif

[Setup]
; Die AppId darf sich nie ändern, sonst gilt ein Update als zweite, getrennte Installation.
AppId={{7C0B0D3E-3C0A-4B7E-9E55-5B1C7B0F6A42}
AppName=GetHelp
AppVersion={#AppVersion}
AppPublisher=Daniel Jörg Schuppelius
AppPublisherURL=https://schuppelius.org
VersionInfoVersion={#AppVersion}
; Bewusst nur für den ganzen PC: Die Telefonnummer neben der Exe darf kein normaler Benutzer ändern.
PrivilegesRequired=admin
DefaultDirName={autopf}\GetHelp
DisableDirPage=yes
DisableProgramGroupPage=yes
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\ausgabe\Installer
OutputBaseFilename=GetHelp-Setup-{#AppVersion}
SetupIconFile={#SendHelp}\src\Hilfeknopf.Oberflaeche\hilfeknopf.ico
UninstallDisplayIcon={app}\GetHelp.exe
UninstallDisplayName=GetHelp
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Laufende Clients beendet ProgrammBeenden, auch in fremden Sitzungen eines Terminalservers.
CloseApplications=no
#ifdef Signieren
; Installer und Deinstallationsprogramm. Die Client-Exe signiert bauen.ps1 vorher.
SignTool=signatur
SignedUninstaller=yes
#endif

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"

[InstallDelete]
Type: files; Name: "{app}\Hilfeknopf.exe"
Type: files; Name: "{autoprograms}\Hilfe-Knopf.lnk"
Type: files; Name: "{autodesktop}\Hilfe-Knopf.lnk"

[Files]
Source: "{#BuildDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#BuildDir}\GetHelp.exe"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: KonfigurationSchreiben
Source: "{#BuildDir}\vorlage.json"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\GetHelp"; Filename: "{app}\GetHelp.exe"
Name: "{autodesktop}\GetHelp"; Filename: "{app}\GetHelp.exe"; Tasks: desktopicon

[Registry]
; Für alle Benutzer. Wer nicht will, schaltet es für sich im Task-Manager unter „Autostart“ ab.
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "GetHelp"; ValueData: """{app}\GetHelp.exe"" /autostart"; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Hilfe-Knopf"; Flags: deletevalue

[Run]
; Mit den Rechten des Benutzers, nicht mit denen des Installers. Bei einer Verteilung als SYSTEM
; gibt es diesen Benutzer nicht, dann startet der Client bei der nächsten Anmeldung.
Filename: "{app}\GetHelp.exe"; Parameters: "/autostart"; Flags: nowait runasoriginaluser; Check: not AlsSystem

[UninstallDelete]
Type: files; Name: "{app}\hilfeknopf.json"

[Code]
const
  Datei = 'hilfeknopf.json';
  PlatzCode = '@KUNDENCODE@';
  PlatzGeraet = '@GERAET@';
  { Unter AppData jedes Benutzers, siehe Program.cs. }
  Datenordner = 'Hilfeknopf';
  ProfilListe = 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList';

var
  Seite: TInputQueryWizardPage;
  Kundencode, Geraet, AlterCode, AngemeldetMit: String;
  CodeVorgegeben: Boolean;

#include "Anmeldung.iss"

function AlsSystem: Boolean;
begin
  Result := CompareText(GetUserNameString, 'SYSTEM') = 0;
end;

{ Liefert den Code in der Form XXXX-XXXX-XXXX-XXXX-XXXX oder nichts, wenn er nicht stimmen kann. }
function Bereinigt(Eingabe: String): String;
var
  I, N: Integer;
  C: Char;
begin
  Result := '';
  N := 0;
  Eingabe := Uppercase(Eingabe);
  for I := 1 to Length(Eingabe) do begin
    C := Eingabe[I];
    { Dieselben Zeichen wie beim Erzeugen auf dem Server: ohne I, O, 0 und 1. }
    if Pos(C, 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789') > 0 then begin
      if (N > 0) and (N mod 4 = 0) then
        Result := Result + '-';
      Result := Result + C;
      N := N + 1;
    end else if (C <> '-') and (C <> ' ') then begin
      Result := '';
      Exit;
    end;
  end;
  if N <> 20 then
    Result := '';
end;

function Vorhanden(Feld: String): String;
var
  Inhalt: AnsiString;
begin
  Result := '';
  if not LoadStringFromFile(ExpandConstant('{autopf}\Hilfe-Knopf\') + Datei, Inhalt)
    and not LoadStringFromFile(ExpandConstant('{autopf}\GetHelp\') + Datei, Inhalt) then
    Exit;
  Result := JsonText(String(Inhalt), Feld);
end;

function Vorlage: String;
var
  Inhalt: AnsiString;
begin
  ExtractTemporaryFile('vorlage.json');
  if not LoadStringFromFile(ExpandConstant('{tmp}\vorlage.json'), Inhalt) then
    RaiseException('Die Vorgaben fehlen im Installer.');
  Result := String(Inhalt);
end;

{ Höchstens einmal je Code, sonst stünde der PC nach jedem Zurück und Weiter noch einmal in der Liste. }
function Anmelden: TAnmeldung;
begin
  Result := anErfolg;
  if AngemeldetMit = Kundencode then
    Exit;
  Result := PcAnmelden(JsonText(Vorlage, 'Server'), Kundencode, Geraet);
  if Result = anErfolg then
    AngemeldetMit := Kundencode;
end;

function InitializeSetup: Boolean;
var
  Vorgabe: String;
begin
  Result := True;
  Vorgabe := ExpandConstant('{param:KUNDENCODE|}');
  Geraet := GeraetGeprueft(Vorhanden('Geraet'));
  AlterCode := Bereinigt(Vorhanden('Kundencode'));
  Kundencode := AlterCode;
  if Vorgabe <> '' then
    Kundencode := Bereinigt(Vorgabe);
  CodeVorgegeben := (Vorgabe <> '') and (Kundencode <> '');
  if WizardSilent and (Kundencode = '') and ((Geraet = '') or (Vorgabe <> '')) then begin
    { Kein Fenster: Bei einer Verteilung würde es niemand sehen. Der Rückgabewert ist 1. }
    Log('Der Kundencode fehlt oder ist unvollständig. Bitte /KUNDENCODE=XXXX-XXXX-XXXX-XXXX-XXXX angeben.');
    Result := False;
  end;
end;

procedure InitializeWizard;
begin
  Seite := CreateInputQueryPage(wpWelcome, 'Kundencode', 'Zu welchem Kunden gehört dieser PC?',
    'Den Kundencode hast du von deinem IT-Betreuer bekommen. Er besteht aus fünf Gruppen mit je vier Zeichen.');
  Seite.Add('Kundencode:', False);
  Seite.Values[0] := Kundencode;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  { Bis 0.7 gab es keinen Zugang für den PC. Dann fragt auch ein Update noch einmal nach dem Code. }
  Result := (PageID = Seite.ID) and (CodeVorgegeben or ((Geraet <> '') and (AngemeldetMit = '')));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: String;
begin
  Result := True;
  if CurPageID <> Seite.ID then
    Exit;
  Code := Bereinigt(Seite.Values[0]);
  if Code = '' then begin
    MsgBox('Der Kundencode ist unvollständig oder enthält falsche Zeichen. I, O, 0 und 1 kommen darin nicht vor.', mbError, MB_OK);
    Result := False;
    Exit;
  end;
  Kundencode := Code;
  case Anmelden of
    anAbgelehnt:
      if Code = AlterCode then
        Result := MsgBox('Der bisherige Kundencode ist abgelaufen. Wer an diesem PC schon angemeldet ist, bleibt es. Neue Benutzer brauchen einen neuen Code von deinem IT-Betreuer.' + #13#10#13#10 + 'Ohne neuen Code aktualisieren?', mbConfirmation, MB_YESNO) = IDYES
      else begin
        MsgBox('Der Kundencode ist falsch oder abgelaufen. Bitte lass dir von deinem IT-Betreuer einen neuen geben.', mbError, MB_OK);
        Result := False;
      end;
    anUnerreichbar:
      Result := MsgBox('Der Server ist nicht erreichbar. Du kannst trotzdem installieren. Dann muss jeder Benutzer GetHelp öffnen, solange der Kundencode gilt.' + #13#10#13#10 + 'Trotzdem installieren?', mbConfirmation, MB_YESNO) = IDYES;
  end;
end;

procedure KonfigurationSchreiben;
var
  T: String;
begin
  T := Vorlage;
  if Geraet <> '' then
    Kundencode := '';
  StringChangeEx(T, PlatzCode, Kundencode, True);
  StringChangeEx(T, PlatzGeraet, Geraet, True);
  if not SaveStringToFile(ExpandConstant('{app}\') + Datei, AnsiString(T), False) then
    RaiseException(Datei + ' lässt sich nicht schreiben.');
end;

{ Beendet nur die installierte Exe, dafür in allen Sitzungen. Der Client schreibt seine Daten so, dass ihm das nichts ausmacht. }
function ProgrammBeenden: Boolean;
var
  Wmi, Liste, Prozess: Variant;
  Pfad: String;
  I, Versuch: Integer;
begin
  Result := False;
  Pfad := ExpandConstant('{app}\');
  StringChangeEx(Pfad, '\', '\\', True);
  try
    Wmi := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Wmi.ConnectServer('.', 'root\cimv2');
    for Versuch := 1 to 20 do begin
      Liste := Wmi.ExecQuery('SELECT * FROM Win32_Process WHERE ExecutablePath = "' + Pfad + 'GetHelp.exe" OR ExecutablePath = "' + Pfad + 'Hilfeknopf.exe"');
      if Liste.Count = 0 then begin
        Result := True;
        Exit;
      end;
      for I := 0 to Liste.Count - 1 do begin
        Prozess := Liste.ItemIndex(I);
        Prozess.Terminate;
      end;
      Sleep(250);
    end;
  except
    Log('Beenden: ' + GetExceptionMessage);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  { Im Assistenten ist das schon auf der Seite mit dem Code geschehen. }
  if (WizardSilent or CodeVorgegeben) and (Kundencode <> '') then
    case Anmelden of
      anAbgelehnt:
        { Ein Update über eine Softwareverteilung soll nicht an einem alten Code in der Befehlszeile scheitern. }
        if (Geraet = '') and (Kundencode <> AlterCode) then begin
          Result := 'Der Kundencode ist falsch oder abgelaufen.';
          Exit;
        end else
          Log('Der Kundencode wurde abgelehnt, der bisherige Zugang bleibt.');
      anUnerreichbar:
        Log('Der Server ist nicht erreichbar. Ohne Zugang des PCs melden sich die Benutzer mit dem Kundencode an, solange er gilt.');
    end;
  if DirExists(ExpandConstant('{app}')) and not ProgrammBeenden then
    Result := 'Das laufende Programm ließ sich nicht beenden. Bitte über das Symbol im Infobereich beenden und erneut versuchen.';
end;

{ Kein Verweis: Diese Ordner gehören den Benutzern, gelöscht wird aber mit Administratorrechten. Ein Verweis
  könnte das Löschen an eine fremde Stelle lenken. }
function EchterOrdner(Pfad: String): Boolean;
var
  F: TFindRec;
begin
  Result := False;
  if FindFirst(Pfad, F) then begin
    Result := (F.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (F.Attributes and $400 = 0);
    FindClose(F);
  end;
end;

{ <Id>.dat oder ein liegen gebliebenes <Id>.dat.neu }
function IstWartendeMeldung(Name: String): Boolean;
var
  Rest: String;
begin
  Rest := Lowercase(Copy(Name, 37, Length(Name)));
  Result := (Copy(Name, 9, 1) = '-') and (Copy(Name, 24, 1) = '-') and ((Rest = '.dat') or (Rest = '.dat.neu'));
end;

procedure WartendeEntfernen(Ordner: String);
var
  F: TFindRec;
  Namen: TStringList;
  I: Integer;
begin
  Namen := TStringList.Create;
  try
    if FindFirst(Ordner + '\*', F) then begin
      try
        repeat
          if (F.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0) and IstWartendeMeldung(F.Name) then
            Namen.Add(F.Name);
        until not FindNext(F);
      finally
        FindClose(F);
      end;
    end;
    for I := 0 to Namen.Count - 1 do
      if not DeleteFile(Ordner + '\' + Namen[I]) then
        Log('Bleibt liegen: ' + Ordner + '\' + Namen[I]);
  finally
    Namen.Free;
  end;
end;

{ Schlüssel, Rückrufnummer, letzte und wartende Meldungen. Nur die eigenen Dateien: Im selben Ordner liegen
  beim Betreuer die Einstellungen des Empfängers. RemoveDir entfernt nur leere Ordner. }
procedure DatenEntfernen(Profil: String);
var
  Ordner: String;
begin
  if not EchterOrdner(Profil + '\AppData') then
    Exit;
  Ordner := Profil + '\AppData\Roaming\' + Datenordner;
  if EchterOrdner(Profil + '\AppData\Roaming') and EchterOrdner(Ordner) then begin
    DeleteFile(Ordner + '\zustand.dat.neu');
    if FileExists(Ordner + '\zustand.dat') and not DeleteFile(Ordner + '\zustand.dat') then
      Log('Bleibt liegen: ' + Ordner + '\zustand.dat');
    RemoveDir(Ordner);
  end;
  Ordner := Profil + '\AppData\Local\' + Datenordner;
  if EchterOrdner(Profil + '\AppData\Local') and EchterOrdner(Ordner) then begin
    if EchterOrdner(Ordner + '\wartend') then begin
      WartendeEntfernen(Ordner + '\wartend');
      RemoveDir(Ordner + '\wartend');
    end;
    RemoveDir(Ordner);
  end;
end;

procedure DatenAllerBenutzerEntfernen;
var
  Benutzer: TArrayOfString;
  Profil: String;
  I: Integer;
begin
  if not RegGetSubkeyNames(HKLM, ProfilListe, Benutzer) then
    Exit;
  for I := 0 to GetArrayLength(Benutzer) - 1 do
    { Die Systemkonten stehen dort mit %systemroot%, sie benutzen den Client nicht. }
    if RegQueryStringValue(HKLM, ProfilListe + '\' + Benutzer[I], 'ProfileImagePath', Profil) and (Pos('%', Profil) = 0) then
      DatenEntfernen(RemoveBackslash(Profil));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    ProgrammBeenden;
    DatenAllerBenutzerEntfernen;
  end;
end;
