{ Tauscht den Kundencode beim Server gegen den dauerhaften Zugang dieses PCs. Eingebunden von GetHelp.iss. }
type
  TAnmeldung = (anErfolg, anAbgelehnt, anUnerreichbar);

{ Der Wert eines Textfelds. Genügt für unsere eigenen Dateien und Antworten, die darin keine Anführungszeichen haben. }
function JsonText(T, Name: String): String;
var
  I: Integer;
begin
  Result := '';
  I := Pos('"' + Name + '"', T);
  if I = 0 then
    Exit;
  Delete(T, 1, I + Length(Name) + 1);
  I := Pos('"', T);
  if I = 0 then
    Exit;
  Delete(T, 1, I);
  Result := Copy(T, 1, Pos('"', T) - 1);
end;

{ Nur 64 Hexzeichen, wie der Server sie erzeugt. }
function GeraetGeprueft(Wert: String): String;
var
  I: Integer;
begin
  Result := '';
  if Length(Wert) <> 64 then
    Exit;
  for I := 1 to 64 do
    if Pos(Wert[I], '0123456789abcdef') = 0 then
      Exit;
  Result := Wert;
end;

function JsonAscii(T: String): String;
var
  I: Integer;
begin
  Result := '';
  for I := 1 to Length(T) do
    if (Ord(T[I]) < 32) or (Ord(T[I]) > 126) or (T[I] = '"') or (T[I] = '\') then
      Result := Result + Format('\u%.4x', [Ord(T[I])])
    else
      Result := Result + T[I];
end;

{ Für Werte aus einer JSON-Datei: Deren Escapes bleiben, nur Umlaute und Ähnliches werden ersetzt. Endet ein Wert mit
  einem Schrägstrich, hat JsonText ihn an einem \" abgeschnitten, dann gilt er als fehlend. }
function NurAscii(T: String): String;
var
  I: Integer;
begin
  Result := '';
  if (T <> '') and (T[Length(T)] = '\') then
    Exit;
  for I := 1 to Length(T) do
    if (Ord(T[I]) < 32) or (Ord(T[I]) > 126) then
      Result := Result + Format('\u%.4x', [Ord(T[I])])
    else
      Result := Result + T[I];
end;

{ Falsch nur, wenn der Server den Zugang ausdrücklich ablehnt. Ohne Verbindung gilt er weiter. }
function ZugangGilt(Server, Geraet: String): Boolean;
var
  Http: Variant;
begin
  Result := True;
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(4000, 4000, 4000, 6000);
    Http.Open('GET', RemoveBackslash(Server) + '/api/v1/geraet', False);
    Http.SetRequestHeader('Authorization', 'Bearer ' + Geraet);
    Http.Send('');
    Log('Zugang des PCs: Status ' + IntToStr(Http.Status));
    Result := Http.Status <> 401;
  except
    Log('Zugang des PCs: ' + GetExceptionMessage);
  end;
end;

function PcAnmelden(Server, Code: String; var Geraet: String): TAnmeldung;
var
  Http: Variant;
  Versuch, Status: Integer;
  Neu: String;
begin
  Result := anUnerreichbar;
  for Versuch := 1 to 7 do begin
    try
      Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
      Http.SetTimeouts(10000, 10000, 15000, 15000);
      Http.Open('POST', RemoveBackslash(Server) + '/api/v1/geraete', False);
      Http.SetRequestHeader('Content-Type', 'application/json');
      Http.Send('{"kundencode":"' + Code + '","rechner":"' + JsonAscii(GetComputerNameString) + '"}');
      Status := Http.Status;
      if Status = 200 then begin
        Neu := GeraetGeprueft(JsonText(Http.ResponseText, 'schluessel'));
        if Neu <> '' then begin
          Geraet := Neu;
          Result := anErfolg;
        end;
      end else if (Status = 401) or (Status = 409) then
        Result := anAbgelehnt;
      Log('Anmeldung des PCs: Status ' + IntToStr(Status));
    except
      Log('Anmeldung des PCs: ' + GetExceptionMessage);
      Exit;
    end;
    { Bei einer Verteilung melden sich viele PCs zugleich, dann bittet der Server um Geduld. }
    if Status <> 429 then
      Exit;
    Sleep(10000);
  end;
end;
