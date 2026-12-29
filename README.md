# GetHelp

Mit GetHelp melden Kunden Störungen mit wenigen Klicks vom Windows-PC aus an ihren IT-Betreuer: ein Satz, die Dringlichkeit und auf Wunsch
ein Bildschirmfoto. Vor dem Senden zeigt das Programm alle Diagnosedaten, und jede Gruppe lässt sich abwählen.
Danach sieht der Kunde, wann seine Meldung gelesen wurde und wann der Rückruf kommt.

Das Programm für den Betreuer liegt in [SendHelp](https://github.com/Daniel-Jorg-Schuppelius/SendHelp), Dienst und Webübersicht in
[SendHelpWeb](https://github.com/Daniel-Jorg-Schuppelius/SendHelpWeb). Dort steht auch das
[Konzept](https://github.com/Daniel-Jorg-Schuppelius/SendHelpWeb/blob/main/KONZEPT.md).

| Ordner | Inhalt |
|---|---|
| `src/GetHelp.Client` | Windows-Client im Infobereich |
| `bibliotheken` | Submodule: [netDesktopClasses](https://github.com/DSchuppelius/netDesktopClasses) (Oberfläche, Updates) und [netSendHelpClasses](https://github.com/Daniel-Jorg-Schuppelius/netSendHelpClasses) (Chat, Computerangaben, Schnittstelle) |
| `installer` | Installer mit Inno Setup |
| `tests` | Der Client wird gegen den echten Dienst aus SendHelpWeb geprüft |

## Bauen

Gebraucht werden Windows und das .NET-10-SDK. GetHelp baut für sich allein, die Bibliotheken kommen als Submodule
mit. Nur für die Tests gehört SendHelpWeb in den Ordner daneben:

```powershell
git clone https://github.com/Daniel-Jorg-Schuppelius/SendHelpWeb
git clone --recurse-submodules https://github.com/Daniel-Jorg-Schuppelius/GetHelp
cd GetHelp
dotnet test
```

Einen neuen Stand der Bibliotheken übernimmt `git submodule update --remote`, danach testen und einchecken. Bis dahin bleibt der bisherige.

## Einrichten

Ein Installer passt für alle Kunden, der Kundencode kommt beim Einrichten dazu. Server, Telefon und Betreuer nimmt der Installer aus der
ersten Quelle, die alle drei Angaben hat:

1. fest eingebaut, wenn er mit eigener `installer/vorgaben.json` gebaut wurde (Vorlage: `vorgaben.beispiel.json`)
2. aus einer `vorgaben.json` neben dem Installer
3. aus der vorhandenen Installation, bei einem Update
4. sonst fragt er danach

Der Installer vom [Release](https://github.com/Daniel-Jorg-Schuppelius/GetHelp/releases) enthält keine Vorgaben, weil ihn jeder herunterladen
kann. Einen mit eingebauten Vorgaben baut Inno Setup 6 auf dem eigenen PC:

```powershell
./installer/bauen.ps1    # ausgabe/Installer/GetHelp-Setup-<Version>.exe
```

Beim Kunden doppelklicken und den Kundencode eingeben, oder ohne Rückfragen aus einer Konsole mit Administratorrechten:

```powershell
./GetHelp-Setup-0.12.2.exe /VERYSILENT /NORESTART /KUNDENCODE=XXXX-XXXX-XXXX-XXXX-XXXX
```

- Installiert wird für den ganzen PC, mit Symbolen auf dem Desktop und im Startmenü. Der Client startet bei jeder
  Anmeldung, auf einem Terminalserver für jeden Benutzer.
- Der Installer tauscht den Kundencode beim Server gegen einen dauerhaften Zugang für diesen PC. Danach darf der Code
  ablaufen: Neue Benutzer am selben PC melden sich ohne ihn an. Ein Code gilt bis zum Ablauf für beliebig viele PCs, und je
  Kunde können mehrere nebeneinander gelten. Der Zugang steht in `gethelp.json` und kann nur Benutzer anmelden.
- Fehlen der Kundencode oder die Vorgaben bei `/VERYSILENT`, wird nichts installiert und der Rückgabewert ist 1. Auch bei einem falschen oder
  abgelaufenen Code wird nichts installiert, außer der PC hat schon einen Zugang.
- Ist der Server beim Installieren nicht erreichbar, bleibt der Code gespeichert. Dann muss jeder Benutzer GetHelp öffnen,
  solange der Code gilt. Danach hilft nur, den Installer mit einem neuen Code noch einmal laufen zu lassen.
- Update: den neuen Installer darüber laufen lassen und das Feld für den Kundencode leer lassen, der Zugang bleibt. Kennt der Server ihn nicht
  mehr, verlangt der Installer einen neuen Code. Bis 0.7 gab es noch keinen, deshalb fragt das erste
  Update einmal nach einem Kundencode. Ohne neuen Code bleiben angemeldete Benutzer angemeldet, neue kommen nicht dazu. Laufende Clients werden dabei in allen
  Sitzungen beendet, eine angefangene Meldung geht verloren. Neu gestartet wird nur der des angemeldeten Benutzers, bei
  den anderen und bei einer Verteilung als SYSTEM startet er mit der nächsten Anmeldung.
- Ab 0.12 kommen Updates von selbst. Die Aufgabe „GetHelp Update“ in der Windows-Aufgabenplanung sucht einmal am Tag zwischen 10 und
  14 Uhr auf GitHub, oder sobald der PC danach an ist. Sie läuft als SYSTEM, weil die Benutzer meist keine Administratorrechte haben, und
  nimmt nur einen Installer an, der genauso signiert ist wie das installierte Programm. Solange jemand ein Fenster von GetHelp benutzt oder
  Angefangenes darin steht, wartet sie bis zu vier Stunden und versucht es sonst am nächsten Tag. Danach startet GetHelp in allen Sitzungen
  wieder, in denen es lief. Der Verlauf steht in `C:\Program Files\GetHelp\update\update.log`.
- Dabei sieht GitHub die IP-Adresse des Anschlusses und die installierte Version, sonst nichts. Wer keine Updates von selbst will,
  deaktiviert die Aufgabe. Ein neuer Installer schaltet sie wieder ein.
- Welcher PC welche Version hat, zeigt die Webübersicht unter „Computer“.
- PC einem anderen Kunden zuordnen: den Installer mit dessen Kundencode laufen lassen. Dabei verschwinden Schlüssel, Rückrufnummer,
  E-Mail-Adresse, letzte und wartende Meldungen aller Benutzer. Der Client liest sie auch dann nicht mehr, wenn sich eine Datei nicht
  löschen lässt, denn seine Ablage hängt am Zugang des PCs (`%LOCALAPPDATA%\GetHelp\<Kennung>`).
- Kennt der Server einen Benutzer nicht mehr oder ist er gesperrt, vergisst der Client dessen Meldungen bei der nächsten Abfrage.
- Die Deinstallation löscht bei allen Benutzern des PCs Schlüssel, Rückrufnummer, E-Mail-Adresse, letzte und wartende Meldungen. Wer
  danach neu installiert, braucht einen gültigen Kundencode.
- Auf dem Server bleibt der Arbeitsplatz dabei stehen: `arbeitsplatz-loeschen` oder die Frist abwarten.
- Ein eingerichteter Client verbindet sich einmal am Tag, damit der Server ihn nicht für aufgegeben hält. Hat sich noch
  niemand angemeldet, meldet sich nur der PC.

`bauen.ps1` signiert Client, Installer und Deinstallationsprogramm mit demselben selbst ausgestellten Zertifikat wie
DataSend und DataClean. Der Schlüssel liegt im Zertifikatsspeicher des Herausgebers. Die Signatur zeigt, dass eine Datei
unverändert ist. Windows kennt den Aussteller aber nicht und warnt weiter, je nach Einstellung verhindert es den Start.
Das ändert nur ein Zertifikat einer anerkannten Stelle. Ohne den Schlüssel baut `-OhneSignatur`.

Zum Entwickeln genügt `gethelp.beispiel.json` neben der Exe als `gethelp.json`. Außer auf dem eigenen Rechner
muss der Server mit `https://` beginnen. Der Client meldet sich beim ersten Öffnen selbst an.

Der Kunde kann eine Rückrufnummer, eine E-Mail-Adresse oder beides angeben. SendHelp und die Webübersicht öffnen damit eine
E-Mail im Mailprogramm des Betreuers, der Server verschickt selbst nichts an Kunden. Das braucht den Server ab 0.7: Ein älterer
überliest die Adresse ohne Fehler.

Alles steht in einem Fenster mit den Seiten „Problem melden“, „Meine Meldung“ und „Dieser Computer“. Das Symbol im
Infobereich öffnet jede davon, Strg+Alt+H direkt „Problem melden“. Der Verlauf einer Meldung sieht aus wie im Chat von SendHelp:
Eigenes steht rechts, Antworten stehen links.

Das Logo stammt aus Edition 8 (orange). In der Seitenleiste drehen sich die Ringe wie in `animiert.svg`; in Remotesitzungen und
bei abgeschalteten Windows-Animationen steht es still.

## Release

Ein Tag wie `v0.12.2` testet und baut auf GitHub und legt einen Entwurf für das Release an. Das Tag bestimmt die Version, der Dienst für
die Tests kommt aus dem Zweig `main` von SendHelpWeb. Schlägt ein Test fehl, entsteht kein Entwurf. Danach fehlt nur noch der signierte Installer vom eigenen PC:

1. `./installer/bauen.ps1 -OhneVorgaben` ausführen.
2. Den Entwurf auf GitHub bearbeiten, `ausgabe/Release/GetHelp-Setup-<Version>.exe` dazulegen und veröffentlichen. Ab dann holen ihn die PCs.

Die Datei aus `ausgabe/Installer` enthält die eigenen Vorgaben und gehört nicht dorthin. Der Signaturschlüssel liegt absichtlich nicht bei
GitHub: Wer nur das GitHub-Konto hat, kann so nichts an die Kunden verteilen. Geht der Schlüssel verloren, muss die nächste Version überall
von Hand installiert werden. Unter Actions lässt sich der Ablauf auch von Hand starten, dann entsteht kein Release.

## Ohne Internet

Jede Meldung liegt schon vor dem ersten Versuch samt Bildschirmfoto in `%LOCALAPPDATA%\GetHelp\<Kennung>\wartend`, über DPAPI
für den Windows-Benutzer verschlüsselt. Klappt das Senden nicht, zeigt der Client Telefonnummer und Kurzdiagnose und
versucht es alle 30 Sekunden wieder, auch nach einem Neustart. Doppelt kommt nichts an, weil die Id gleich bleibt.

- Nach 24 Stunden wird die Meldung gelöscht, und „Meine Meldung“ sagt dem Kunden, dass sie nicht angekommen ist.
- Der Kunde kann eine wartende Meldung vorher löschen.
- Lehnt der Server ab, etwa bei einem gesperrten Arbeitsplatz, wird nicht nachgesendet.
- Der Empfänger zeigt bei verspäteten Meldungen „verspätet, geschrieben …“. Dringende lösen auch dann den Anruf aus.

## Lizenz

[Apache 2.0](LICENSE)
