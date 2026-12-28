# md-clip für Windows 11

Das Setup richtet die App unter `%LOCALAPPDATA%\Programs\md-clip` für das
eigene Benutzerkonto ein. Der Startmenüordner **md-clip** enthält vier Aktionen.
**Konvertieren** ersetzt die Zwischenablage direkt und beendet die App.
**Vorschau** zeigt das Ergebnis, **Rückgängig** stellt die letzte gesicherte
Zwischenablage wieder her. Über **Einstellungen** lässt sich das Verhalten
bei unvollständiger Sicherung festlegen. Für Tastenkürzel die Eigenschaften
der jeweiligen Windows-Verknüpfung öffnen und dort eine Tastenkombination wählen.

**Standardmäßig ersetzt md-clip auch ohne vollständige Sicherung.** Wenn ein
Programm die ursprünglichen Formate nicht zuverlässig bereitstellen kann, ist
dann keine Rücknahme möglich. Wer vorab gefragt werden möchte, wählt
„Vor dem Ersetzen fragen“. „Ersetzen abbrechen“ verlangt eine vollständige
Sicherung. Die [Undo-Regeln](CLIPBOARD-UNDO.md) gelten auch für die CLI.

## Kommandozeile

Die optionale PATH-Aufgabe des Installers macht den Befehl für neu gestartete
Terminals verfügbar. Ohne PATH-Eintrag lässt sich die installierte CLI direkt
aufrufen. Im folgenden Beispiel bleibt die Windows-PowerShell-Zeichenkodierung
ohne Einfluss auf den Dateiinhalt.

```powershell
$cli = "$env:LOCALAPPDATA\Programs\md-clip\md-clip.exe"
& $cli --doctor --json
& $cli --input .\artikel.html --to gfm
& $cli --replace --preview-window
& $cli --undo
& $cli --set-undo-mode ask
```

`md-clip.exe` ist ein Konsolenprogramm. `md-clip-app.exe` öffnet keine Konsole.
Dessen Aktionen sind `--convert` (Standard), `--preview`, `--undo`, `--settings`,
`--help` und `--check-updates`. Die CLI kennt die getrennte Terminalvorschau
`--preview` und das Vorschaufenster `--preview-window`. Beide benötigen
`--replace`. Strg+Enter bzw. Enter übernimmt, Escape oder Schließen bricht ab,
Strg+Z nimmt die vorherige Ersetzung zurück. Kopieren aus dem Fenster kann
die Vorbereitung wie jede andere neue Kopie ungültig machen.

Läuft noch ein älterer Zwischenablagedienst, kann die Rücknahme im Fenster
gesperrt sein. Zeigt die Vorschau den entsprechenden Hinweis, das Fenster
schließen und `md-clip --undo` aufrufen. Installierte und portable Kopien
nutzen innerhalb einer Benutzersitzung denselben Dienst.

Datei und stdin benötigen ohne `--replace` keinen Desktop. Für bytegenaue Pipes
binäre Streams verwenden. Ältere PowerShell-Versionen können Ein-/Ausgaben
nativer Programme als Text umkodieren. Das Windows-Textformat der
Zwischenablage benötigt Unicode ohne eingebettete Nullzeichen. HTML wird
anhand der UTF-8-Bytepositionen des Windows-Formats `HTML Format` gelesen.
Für RTF verwendet Windows wie Linux den Pandoc-Reader. Eingebettete
Office-Objekte und verzögert bereitgestellte Daten können Undo verhindern.
Eine Word-Kopie kann neben lesbarem HTML und RTF auch aktive Verweise auf
das Dokument enthalten. Eine reine Bytekopie würde diese Verweise verlieren.
In diesem Fall lässt der sichere Modus das Original in der Zwischenablage,
der Standardmodus gibt Markdown ohne Rücknahme aus.

## Bauen und installieren

Voraussetzungen sind Windows 11, .NET 10 SDK und Inno Setup 6.3 oder neuer
aus der 6er-Reihe. Der Build benötigt beim ersten Lauf Internetzugriff für
die .NET-Runtime-Pakete und die in `windows/Packaging/dependencies.json`
festgelegten Archive. Die ZIP-Dateien liegen nach der SHA-256-Prüfung in
`build/windows/cache`. App und Konsole teilen sich die Windows-Desktop-Runtime.
Beide laufen ohne separates .NET, systemweites Perl, Pandoc, WSL oder Bash.

```powershell
.\build.ps1 -Architecture all
.\install.ps1 -InstallerPath .\build\windows\md-clip-1.12.0-windows-arm64-setup.exe -AddToPath
```

Ohne `-Architecture` baut das Skript für den aktuellen Prozessor. Die
Verzeichnisse `build/windows/win-x64` und `build/windows/win-arm64` enthalten
die direkt ausführbaren Ausgaben. Für eine Prüfung ohne Setup-Compiler
`-SkipInstaller` angeben. Auf ARM64 sind die .NET-Programme nativ. Pandoc
und Strawberry Perl verwenden die x64-Emulation von Windows 11.
Vor einem Update oder der Deinstallation alle Vorschauen schließen. Läuft
der Dienst einer portablen Kopie, wartet man bis zum Ablauf ihrer Sicherung
(bis zu zehn Minuten) und startet das Setup erneut. Die Sicherung gehört zur
laufenden Sitzung und bleibt beim abgelehnten Versuch erhalten.

Die WPF-Oberfläche verwendet Geist. Der Markdown-Quelltext in der Vorschau
verwendet Geist Mono. Die Schriften werden in die App eingebettet und unter
`Licenses/Geist-OFL.txt` und `Licenses/Geist-SOURCE.json` dokumentiert.
Der Build liefert keine PDB-Dateien der App, CLI und Bibliothek aus. Die
private Perl-Laufzeit enthält die Module und Unicode-Daten ohne die separaten
POD-Handbuchseiten. Beim Upgrade entfernt Setup noch vorhandene, unveränderte
Handbuchseiten aus dem zuvor ausgelieferten Perl-Paket. Die Lizenztexte und Quellverweise liegen im jeweiligen Paket.
Bei einem kombinierten Build auf x64 prüft das Skript für ARM64 den
Paketinhalt und die mitgelieferten x64-Werkzeuge. Vor der Auslieferung
auf Windows ARM64 zusätzlich `build\windows\win-arm64\md-clip.exe --doctor --json`
ausführen und die HTML- und RTF-Konvertierung prüfen.

Ein lokaler Build hat keine öffentliche Windows-Herausgebersignatur. Die
Deinstallation über **Installierte Apps** entfernt die eigenen Verknüpfungen
und den vom Setup angelegten PATH-Eintrag. Der gewählte Undo-Modus bleibt
erhalten. Benutzerdefinierte PATH-Einträge bleiben unberührt.

## Updates

Für die Distribution kann der Build mit `-UpdateConfig VERZEICHNIS` einen
öffentlichen RSA-Schlüssel (`update-public.pem` im SubjectPublicKeyInfo-Format,
mindestens 2048 Bit) und eine HTTPS-Basisadresse mit abschließendem Schrägstrich
(`update-url.txt`) einbetten. Ohne Konfiguration findet kein Hintergrundabruf
statt. `--check-updates` meldet dann die fehlende Quelle. Keine privaten
Schlüssel im Projekt oder im Paket speichern.

Pro Prozessor liegt unter der Basisadresse eine `md-clip-arm64.json` bzw.
`md-clip-x64.json` mit den Feldern `Version` (drei Zahlen, durch Punkte
getrennt), `Architecture` (`arm64` oder `x64`) und `Sha256` (64 Hex-Zeichen).
Die dazugehörige `.json.sig` ist die binäre RSA-PSS-Signatur (SHA-256,
32 Byte Salz) der unveränderten JSON-Datei. Der Installer heißt
`md-clip-VERSION-windows-ARCHITEKTUR-setup.exe` und liegt im selben Verzeichnis.
Die Dateien müssen ohne HTTP-Umleitung erreichbar sein. Eine gültige
Update-Signatur ersetzt keine Windows-Herausgebersignatur.

Nur der normale App-Konvertierungsstart stößt nach der Aktion eine Prüfung
an, höchstens einmal in 24 Stunden. `--check-updates` startet die Suche
jederzeit sichtbar. Das Programm prüft zunächst die Signatur der Metadaten,
bietet nur neuere Versionen für die eigene Architektur an und prüft nach
Zustimmung den SHA-256-Wert des Downloads vor dem Start des Setups. Nach
der Installation gibt es keinen automatischen Neustart der App. Die
Zwischenablage wird dadurch nicht erneut konvertiert.

## Prüfen

Die folgenden Prüfungen verwenden keine echte Zwischenablage. Die UI-Probe
benötigt einen angemeldeten Desktop und ein neues Ausgabeverzeichnis.
Sie prüft die tatsächliche Fenstergröße und erzeugt zusätzliche Renderings
bei 100, 150 und 200 Prozent. Damit lässt sich die Darstellung vergleichen.
Ein Monitorwechsel bei geöffnetem Fenster ist separat zu prüfen.

```powershell
$cli = (Resolve-Path .\build\windows\win-arm64\md-clip.exe).Path
python tests/windows/cli.py $cli
.\tests\windows\build.ps1
dotnet run --project tests/windows/Native/Native.csproj -- --contracts
dotnet run --project tests/windows/Updates/Updates.csproj
dotnet run --project tests/windows/Views/Views.csproj -- --capture .\build\ansichten
```

Die folgenden Tests ersetzen die Zwischenablage, bedienen Fenster oder ändern
die Installation. Sie gehören in eine isolierte, angemeldete Testsitzung ohne
Zwischenablagesynchronisierung. Installer-Tests zuerst und nur ohne vorhandene
Installation ausführen. Für die Office-Probe werden Edge und möglichst Word
oder LibreOffice benötigt. Ein übersprungener Office-Test bestätigt keine
Kompatibilität mit Word.

```powershell
$setup = (Resolve-Path .\build\windows\md-clip-1.12.0-windows-arm64-setup.exe).Path
powershell -NoProfile -STA -File tests/windows/install.ps1 -Isolated -Installer $setup
powershell -NoProfile -STA -File tests/windows/clipboard.ps1 -Isolated -Gui -HelperFailure -Cli $cli
powershell -NoProfile -STA -File tests/windows/clipboard.ps1 -Isolated -ExpiryOnly -Cli $cli
dotnet run --project tests/windows/Native/Native.csproj -- --isolated $cli
python tests/windows/terminal.py --isolated $cli
powershell -NoProfile -STA -File tests/windows/office.ps1 -Isolated -Cli $cli
```

| Prüfung | Erwartetes Ergebnis |
|---|---|
| `cli.py` | Gleiche Markdown-Fixtures, Binärdaten, Berichte, Fehlercodes und Doctor-Ausgabe |
| `Views` | Standardgrößen und 256 logische Pixel Arbeitsbreite, Hell/Dunkel, Sprache der Bedienelemente, lesbares Textende, kein Fokuswechsel |
| `clipboard.ps1 -Gui` | Einstellungen, alle drei Antworten auf Deutsch und Englisch, native Vorschau und CLI-Fenster, Konkurrenz und einmaliges Undo |
| `-HelperFailure` | Der Test beendet den eigenen Helfer. Der neue Text bleibt erhalten, die Sicherung verfällt. |
| `-ExpiryOnly` | Nach zehn Minuten ohne weiteren Kopiervorgang ist keine Rücknahme mehr möglich. |
| `Native` | HTML-Auswahl, Prozessfristen und Nachkommen, verzögerte Lieferung, Bitmap und synthetisierte Formate sowie Fehler beim Schreiben |
| `terminal.py` | Die Antwort kommt aus der eigenen Testkonsole, die Nutzdaten aus stdin. |
| `office.ps1` | HTML und Unicode aus Edge, Office-Rich-Text, Schutz bei aktiven OLE-Objekten |
| `install.ps1` | Installation, Startmenüaktionen nach Sprachwechsel, PATH, Konvertierung, Deinstallation und Erhalt der Einstellung |

Für den Upgrade-Test eine frühere Testversion per `build.ps1 -Version`
bauen und in einem separaten Benutzerkonto installieren. Danach prüft
`dotnet run --project tests/windows/Updates/Updates.csproj -- $setup 1.12.0 --install-isolated`
mit einem temporären Schlüssel den echten Installer und die neue Produktversion.
