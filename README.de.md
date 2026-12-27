# md-clip

**🌐 Sprache / Language:** [English](README.md) · [Deutsch](README.de.md)

md-clip wandelt formatierten Text aus der Zwischenablage, aus Dateien oder
von der Standardeingabe (stdin) in Markdown um.

Kopiere zum Beispiel einen Absatz aus dem Browser oder aus Word und starte
md-clip. Beim Einfügen erhältst du Markdown mit Überschriften, Links und
Listen. Unter macOS und Windows 11 kannst du das Ergebnis vor dem Ersetzen
in einem eigenen Fenster prüfen. Die Kommandozeile läuft auch unter Linux.

md-clip verwendet bei deutscher Anzeigesprache Deutsch,
sonst Englisch. Nach einer Änderung genügt ein Neustart von md-clip.
Unter macOS und Linux prüft die CLI der Reihe nach `LC_ALL`, `LC_MESSAGES`
und `LANG`. Für gleichbleibende Meldungen und Tabellenbeschriftungen in
Skripten vor dem Start `MD_CLIP_LANGUAGE=de` oder `MD_CLIP_LANGUAGE=en` setzen.

## Downloads

| System | Installation |
|---|---|
| macOS 14 oder neuer, Apple Silicon | [Signiertes und notarisiertes DMG 1.12.1](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.1/md-clip-1.12.1.dmg) |
| Windows 11, Intel oder AMD | [Setup für x64 1.12.0](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.0/md-clip-1.12.0-windows-x64-setup.exe) |
| Windows 11, ARM-Prozessor | [Setup für ARM64 1.12.0](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.0/md-clip-1.12.0-windows-arm64-setup.exe) |
| Linux, X11 oder Wayland | [CLI aus dem Quelltext installieren](#kommandozeile-aus-dem-quelltext-installieren) |

[Versionshinweise](https://github.com/DanielMuellerIR/md-clip/releases) ·
[SHA-256-Prüfsumme für macOS](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.1/SHA256SUMS) ·
[SHA-256-Prüfsummen für Windows](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.0/SHA256SUMS)

**Vor jeder Ersetzung** versucht md-clip, den bisherigen Inhalt zu sichern. Gelingt das nicht vollständig, ersetzt es
ihn standardmäßig trotzdem. Dabei kann der aktuelle Inhalt der Zwischenablage
verloren gehen. Wer das vermeiden möchte, kann [eine Rückfrage oder den
sicheren Modus einstellen](#konvertieren-und-rückgängig-machen).

## macOS-App installieren

Das DMG enthält die App und pandoc.

1. Das DMG öffnen und md-clip in den Ordner **Programme** ziehen.
2. Die App aus **Programme** starten. Beim ersten Start kann sie den Befehl
   `md-clip` in `/usr/local/bin/` einrichten. macOS fragt dabei nach dem Passwort.
3. Formatierten Text kopieren, md-clip öffnen und das Ergebnis im Markdown-Editor
   einfügen. Für den nächsten Aufruf kann die App im Dock bleiben.

Die App beendet sich nach der Konvertierung. Ein separater Helfer sucht höchstens
einmal täglich nach einem Update. Installiert wird nach Bestätigung. Mit
`md-clip --check-updates` lässt sich die Suche sofort öffnen. Die aktualisierte App
läuft beim nächsten Start. [Details zum App-Start und zur
CLI-Einrichtung](docs/DISTRIBUTION.md#kommandozeile-aus-der-app)

![Die macOS-Vorschau zeigt Markdown mit Überschriften, einer Liste und einem Link.](assets/screenshots/macos-preview-de.png)

## Windows 11

Das Setup installiert die App und die Kommandozeile für das eigene
Benutzerkonto. Die Windows-Installer haben keine Herausgebersignatur.
Windows kann deshalb vor dem Ausführen warnen. Für diese Version gibt es
keine automatische Windows-Updatequelle. Neue Versionen sind über die
[GitHub-Releases](https://github.com/DanielMuellerIR/md-clip/releases) erhältlich.

Im Startmenü unter **md-clip** ersetzt **Konvertieren** die Zwischenablage
sofort. **Vorschau** zeigt das Ergebnis vor der Übernahme. **Rückgängig**
stellt die letzte verfügbare Sicherung wieder her. **Einstellungen** legt
fest, was bei einer unvollständigen Sicherung passiert. Wer den Befehl
`md-clip` im Terminal verwenden möchte, wählt beim Installieren die
PATH-Option und öffnet anschließend ein neues Terminal.

Die App und CLI laufen auf ARM64 nativ. Die mitgelieferten x64-Versionen von
pandoc und Perl nutzen dort die Windows-Emulation.
[Windows-Anleitung und Build aus dem Quelltext](docs/WINDOWS.md)

<img src="assets/screenshots/windows-settings-de.png" width="546" alt="In den Windows-Einstellungen ist „Vor dem Ersetzen fragen“ ausgewählt.">

## Kommandozeile aus dem Quelltext installieren

```bash
git clone https://github.com/DanielMuellerIR/md-clip.git
cd md-clip
```

**macOS:** Mit [Homebrew](https://brew.sh) und den Xcode Command Line Tools mit Swift 6
(`xcode-select --install`) im Projektverzeichnis ausführen:

```bash
brew bundle
./install.sh
```

**Linux:** Die CLI benötigt pandoc mit RTF-Reader und Sandbox, Perl sowie Python 3.
Für X11 sind `xclip`, `libX11` und `libXfixes` nötig. Unter Wayland liest
`wl-paste` aus dem Paket `wl-clipboard`. Der Compositor muss für Ersetzen und
Undo `ext-data-control` oder `wlr-data-control` anbieten. Die optionale
Erfolgsmeldung verwendet `notify-send`.

| Distribution | Paketinstallation |
|---|---|
| Debian, Ubuntu, Mint | `sudo apt install pandoc perl python3 xclip wl-clipboard libx11-6 libxfixes3` |
| Fedora | `sudo dnf install pandoc perl python3 xclip wl-clipboard libX11 libXfixes` |
| Arch | `sudo pacman -S pandoc perl python xclip wl-clipboard libx11 libxfixes` |

Für die Zwischenablage sind die Pakete der eigenen Sitzung erforderlich. Ubuntu 22.04 braucht
eine neuere pandoc-Version mit RTF-Reader. [Offizielle pandoc-Downloads](https://github.com/jgm/pandoc/releases)

Anschließend `./install.sh` ausführen. Linux verlinkt den Befehl in
`~/.local/bin`, das im `PATH` liegen muss. Die CLI verwendet die Dateien des
Klons, solange der Link eingerichtet ist.

## Konvertieren und rückgängig machen

```bash
md-clip                         # Clipboard als Markdown auf stdout
md-clip --replace               # Clipboard durch Markdown ersetzen
md-clip --preview --replace     # vorher im Terminal prüfen
md-clip --undo                  # ursprüngliche Formate wiederherstellen
```

Zum Beispiel wird aus einem kopierten Absatz mit **Fettdruck** und einem
[Link](https://example.com) folgendes Markdown:

```markdown
Ein Absatz mit **Fettdruck** und einem [Link](https://example.com).
```

`--replace` versucht, alle ursprünglichen Formate zu sichern. **Wenn die
Sicherung unvollständig bleibt, ersetzt md-clip den Inhalt standardmäßig
trotzdem. Der aktuelle Inhalt der Zwischenablage kann dabei verloren gehen.**
Dann weist md-clip auf die fehlende Rücknahme hin. Bei erfolgreicher Sicherung
gilt Undo einmalig, höchstens zehn Minuten und bis zur nächsten Änderung.

| Modus | Verhalten bei unvollständiger Sicherung |
|---|---|
| `always` (Standard) | Trotzdem ersetzen |
| `ask` | Abbrechen, einmal ersetzen oder künftig immer ersetzen |
| `safe` | Ersetzung abbrechen |

```bash
md-clip --settings                 # Einstellungen unter Windows und macOS
md-clip --set-undo-mode ask        # dauerhaft für App und CLI
md-clip --get-undo-mode            # gespeicherten Modus anzeigen
md-clip --replace --undo-mode safe # nur für diesen Aufruf
```

Bei `ask` lautet die Frage im Dialog „Der aktuelle Inhalt der Zwischenablage
kann beim Ersetzen verloren gehen. Trotzdem ersetzen?“ **Einmal ja** gilt für
diese Ersetzung. **Immer ja** speichert `always`. **Abbrechen** lässt die
Zwischenablage unverändert.

In der Mac-Vorschau öffnet ⌘, die Einstellungen. Bei `ask` bricht die CLI
ohne interaktives Terminal bei fehlender Sicherung mit Exit 4 ab. Leere oder
fehlgeschlagene Konvertierungen und eine neue Kopie verhindern in jedem Modus
das Ersetzen. Die Terminalvorschau übernimmt nach Eingabe von `ja`
(englisch `yes`). Ist keine Sicherung verfügbar, nimmt die Rückfrage im
Terminal `einmal` oder `immer` an (englisch `once` oder `always`).
[Rücknahme und Plattformgrenzen](docs/CLIPBOARD-UNDO.md)

## Dateien und stdin

```bash
printf '<p>Hallo <strong>Welt</strong></p>' | md-clip --stdin --from html
md-clip --input artikel.html > artikel.md
md-clip --input notizen.txt --plain > kopie.txt
```

Datei und stdin funktionieren ohne Desktop. Erst mit `--replace` schreiben sie
in die Zwischenablage. Bei Dateien erkennt md-clip `.html`, `.htm`, `.rtf`,
`.txt` und `.md` anhand der kleingeschriebenen Endung. stdin braucht
`--from html|rtf|plain` oder `--plain`. HTML-Dateien verwenden UTF-8 und
Klartext wird bytegenau durchgereicht.

stdout enthält die Nutzdaten. Status und Diagnose gehen an stderr.
`--quiet` blendet Statusmeldungen aus, Fehler bleiben sichtbar.

| Exit-Status | Bedeutung |
|---|---|
| `0` | Aktion erfolgreich |
| `1` | Quelle oder Sicherung nicht lesbar, Clipboard geändert oder Undo abgelaufen |
| `2` | Ungültige Eingabe oder fehlende Abhängigkeit |
| `3` | Konvertierung abgelehnt, verfügbarer Quellversuch fehlgeschlagen oder Schreiben gescheitert |
| `4` | Vorschau oder Rückfrage abgebrochen |
| `130`, `143` | Durch INT bzw. TERM beendet. Bereits auf stdout ausgegebene Teilbytes verwerfen. |

## Quellen und Markdown-Optionen

Automatisch versucht md-clip die verfügbaren Clipboard-Formate in der Reihenfolge
HTML, RTF, Klartext. Bei erkanntem Microsoft-Word-HTML hat RTF Vorrang.
`--from html` oder `--from rtf` wählen dieses Format ohne Rückfall.
`--verbose` zeigt den verwendeten Pfad und übersprungene Versuche.

| Option | Wirkung |
|---|---|
| `--plain`, `-p` | Klartext ausgeben |
| `--to gfm\|markdown\|commonmark` | Markdown-Dialekt wählen. Standard ist GFM. |
| `--strict` | Bekannte Vereinfachungen und den Rückfall von fehlgeschlagenem Rich Text auf Klartext ablehnen |
| `--tables reject\|text` | Komplexe Tabellen ablehnen oder mit lokalisierten Beschriftungen als Text darstellen |
| `--images keep\|alt\|omit` | Gelesene Bildreferenzen erhalten, durch Alternativtext ersetzen oder entfernen |
| `--notify`, `-n` | Erfolgsmeldung anzeigen |
| `--help` | Vollständige Liste der Optionen und Kurzformen anzeigen |

Formatierte Quellen können Informationen bereits beim Kopieren verlieren.
`--strict` lehnt bekannte Vereinfachungen der Konvertierung ab.
Sprachloser Code kann je nach pandoc-Version und Markdown-Dialekt eingerückt
oder mit Codezäunen erscheinen. Bildreferenzen bleiben standardmäßig erhalten.
Bei relativen Bildadressen muss die Datei am Ziel erreichbar sein.
Zeilenumbrüche innerhalb eines Absatzes erscheinen als zwei Leerzeichen am
Zeilenende. Beim Entfernen dieser Leerzeichen geht der Umbruch verloren.
[Beispiele und Inhaltsgrenzen](docs/CONVERSION.md) ·
[Komplexe Tabellen](docs/TABLES.md) ·
[Konvertierungsbericht und Strict](docs/CONVERSION-REPORT.md)

## Tastenkürzel und Vorschau

Auf macOS in **Kurzbefehle** eine Aktion **Shell-Skript ausführen** mit
`/usr/local/bin/md-clip --replace --notify` anlegen. In den Details des
Kurzbefehls lässt sich eine Tastenkombination hinzufügen. Falls macOS die
Ausführung blockiert, in den Kurzbefehle-Einstellungen Skriptaktionen zulassen.

Die App kann das vorbereitete Markdown vor der Übernahme in einem eigenen
Fenster zeigen. Die folgenden Aufrufe funktionieren auch ohne eingerichteten CLI-Link.

```bash
open -n -a "md-clip" --args --preview   # ab App-Version 1.10.0
open -n -a "md-clip" --args --undo      # ab App-Version 1.9.0
open -n -a "md-clip" --args --settings  # ab App-Version 1.11.0
```

Bei älteren Versionen kann ein App-Start mit Argumenten sofort konvertieren.
Die native CLI-Vorschau verwendet `md-clip --replace --preview-window`.
[Bedienung der nativen Vorschau](docs/PREVIEW.md)

Unter Windows lässt sich in den Eigenschaften einer Startmenü-Verknüpfung
eine Tastenkombination festlegen. Im Vorschaufenster übernimmt Strg+Enter
das Ergebnis. Escape bricht ab und Strg+Z nimmt die vorige Ersetzung zurück.

Unter Linux lässt sich `md-clip --replace --notify` in den
Tastatureinstellungen der Desktop-Umgebung als Tastenkürzel hinterlegen.

## Diagnose und Entwicklung

```bash
md-clip --version
md-clip --doctor
md-clip --doctor --json
```

Doctor zeigt das verwendete Backend, vorhandene Werkzeuge und Fähigkeiten, ohne
Clipboard-Inhalte abzurufen. [Diagnosefelder](docs/DIAGNOSTICS.md) ·
[Zeichenkodierung](docs/ENCODING.md)

`./tests/run-all.sh` startet die zur Plattform passenden isolierten Basisprüfungen.
[Tests und Beiträge](CONTRIBUTING.md) ·
[macOS-App bauen und veröffentlichen](docs/DISTRIBUTION.md) ·
[Sparkle-Updates](docs/SPARKLE-RELEASE.md) · [Versionshistorie](CHANGELOG.md)

## Umgang mit Daten

Die Konvertierung läuft lokal und kann Arbeitsdateien im temporären
Systemordner anlegen. Der Helfer für die Rücknahme hält die
Zwischenablagesicherung im Arbeitsspeicher und verwirft sie bei Ablauf.
Unter macOS ruft Sparkle eine Updatequelle auf GitHub Pages ab. Die
Windows-Pakete für 1.12.0 enthalten keine Updatequelle.
[Zwischenablagesicherung](docs/CLIPBOARD-UNDO.md) ·
[macOS-Updatekonfiguration](docs/SPARKLE-RELEASE.md)

## Lizenz

md-clip steht unter der [MIT-Lizenz](LICENSE). Die Apps rufen pandoc als
separates Programm auf und liefern Drittsoftware mit. Die
[Drittanbieternachweise](docs/THIRD-PARTY-NOTICES.md#deutsch) nennen die
Komponenten, ihre Lizenzdateien im Paket und die Bezugsquelle für den
pandoc-Quellcode.
