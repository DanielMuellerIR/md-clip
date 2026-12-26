# Einmaliges Undo der vollständigen Clipboard-Ersetzung

`md-clip --replace` versucht vor dem Schreiben, alle angebotenen Formate zu
sichern. **Der Standardmodus `always` erlaubt auch eine Ersetzung ohne Undo.**
Die Warnung erscheint im Status, bei `--notify` auch in der Einblendung.
`--quiet` unterdrückt Erfolgsmeldungen. Die Vorschau zeigt Hinweise weiterhin. Die Konvertierung, eine optionale Vorschau und das
Schreiben bilden eine Operation. `md-clip --undo` nimmt die letzte erfolgreiche
Ersetzung einmalig zurück; es lässt sich mit `--quiet` und `--notify`, aber
nicht mit Konvertierungsoptionen kombinieren.

Die Sicherung enthält rohe Bytes aller unterstützten angebotenen Formate;
unter macOS zusätzlich alle einzelnen Pasteboard-Items. HTML, RTF, Bilddaten,
Dateiverweise, benutzerdefinierte Formate und leere Formatrepräsentationen werden
nicht auf Klartext reduziert. Aktive Lieferanten können nicht rekonstruiert
werden: macOS-Datei-Versprechen werden deshalb abgelehnt. Ein nicht lesbares
Format, mehr als 128 Formate, mehr als 64 MiB oder ein blockierter Lieferant
können die vollständige Sicherung verhindern. Nur wenn die ursprüngliche
Generation noch überprüfbar ist, kann der Helfer eine Vorbereitung ohne
Sicherung ausstellen. Eine neue Kopie, ein defekter Dienst, eine bereits
laufende Vorbereitung oder eine unklare Generation erlauben keinen solchen
Ausweichweg. Für die Konvertierung muss eine lesbare Quelle verbleiben.
Auf macOS und Linux hat jeder Leseversuch fünf Sekunden Zeit. Bei einem
Abbruch verwirft die CLI auch bereits gelieferte Teilinhalte und versucht
bei automatischer Quellenwahl die nächste Quelle. Unter Windows gilt die
64-MiB-Grenze beim Lesen für jedes Quellformat einzeln und bei der Sicherung
für alle Formate zusammen.

Läuft nach einem Upgrade noch ein älterer Undo-Dienst auf macOS oder Linux,
kann dieser nur vollständige Sicherungen vorbereiten. Bis er sich beendet,
setzt daher auch `always` oder `ask` eine vollständige Sicherung voraus.
Das bisherige Undo bleibt bei einem abgelehnten Versuch erhalten.

## Auswahl bei unvollständiger Sicherung

- `always` ersetzt auch ohne Undo und meldet das Ergebnis.
- `safe` verlangt die vollständige Sicherung. Ein Fehlschlag lässt das
  Clipboard unverändert (Exit 1).
- `ask` fragt erst nach erfolgreicher Konvertierung und einer etwaigen Vorschau.
  „Der aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen.
  Trotzdem ersetzen?“ **Einmal ja** gilt für diesen Vorgang. **Immer ja** speichert
  `always`. Abbrechen und Schließen schreiben nichts (Exit 4). Im Terminal
  gelten `einmal` und `immer`, auf Englisch `once` und `always`. Bei umgeleitetem stdin oder stderr bricht die
  reine CLI die Rückfrage ohne Warten mit Exit 4 ab.

`--set-undo-mode always|ask|safe` speichert die Wahl für folgende Aufrufe.
`--get-undo-mode` liest sie, `--undo-mode` überschreibt sie nur für die aktuelle
Ersetzung. Die Datei enthält ausschließlich den Modus. Sie liegt unter Windows
in `%LOCALAPPDATA%\md-clip\undo-mode`, unter macOS in
`~/Library/Application Support/md-clip/undo-mode` und unter Linux in
`$XDG_CONFIG_HOME/md-clip/undo-mode` (Standard `~/.config/md-clip/undo-mode`).
Auf macOS und Linux beendet die CLI eine Ersetzung mit Exit 2, wenn sie den
gespeicherten Modus nicht lesen kann. Eine beschädigte Einstellung lässt sich
mit `--set-undo-mode` korrigieren.

## Gültigkeit und Lebensdauer

Die Sicherung liegt ausschließlich im Arbeitsspeicher eines lokalen Helfers,
nicht in einer Clipboard-Historie oder einer Sicherungsdatei. Private lokale
Sockets bzw. Windows-Named-Pipes dienen nur der Kommunikation. Die ohnehin temporären Eingabe- und
Ausgabedateien der Konvertierung sind keine dauerhafte Undo-Ablage.

Undo gilt höchstens zehn Minuten ab dem Ersetzen und endet schon vorher bei
einem neuen Clipboard-Eigentümer. Eine neue Kopie mit identischen
Bytes zählt ebenfalls als Änderung. Fehlgeschlagene Konvertierungen und
abgelehnte Vorschauen schreiben nicht; ihre vorbereitete Sicherung wird
verworfen. Parallel vorbereitete Ersetzungen werden abgelehnt. Auch eine
Vorbereitung verfällt nach zehn Minuten, falls ihr Aufrufer verschwindet.

Kann der Dienst die Antwort einer erfolgreichen Vorbereitung nicht übertragen,
gibt er deren Token sofort frei. Vorheriges Undo bleibt erhalten. Scheitert nur
die Antwort nach einer bereits geschriebenen Ersetzung, bleiben Ergebnis und
Undo gültig. Eine erfolgreiche Socket-Übertragung beweist allerdings nicht, dass
der Client die Antwort danach vollständig verarbeitet hat; dieser Fall bleibt
an die bestehende Ablaufzeit gebunden.

Auf macOS bleibt nach einem Schreibfehler beim Ersetzen oder Wiederherstellen
ein Undo möglich, solange der Helfer die dabei entstandene Clipboard-Generation
kennt und kein anderer Vorgang sie geändert hat. Ein erfolgreiches Undo
verbraucht die Sicherung. Leere Ausgangs-Clipboards können
bei Datei-/stdin-Eingaben wieder leer hergestellt werden. Nach dem Verlust oder
Neustart des Helfers gibt es keine rekonstruierbare Sicherung.

## Plattformen

macOS verwendet einen nativen Swift-Helfer mit `NSPasteboard`. Jede Sicherung
und jedes Schreiben prüft `changeCount`; Nutzdaten werden in kurzlebigen,
zeitlich begrenzten Worker-Prozessen materialisiert. Der Helfer reist im
App-Bundle mit und gehört zu Build-, Signatur- und Kompatibilitätsprüfungen.
Die Quellinstallation baut ihn über `install.sh`.

Linux verwendet Python 3 mit den nativen Clipboard-Protokollen. Unter X11 sind
`libX11` und `libXfixes` erforderlich; die Auswahl und Eigentümerwechsel werden
auf derselben Verbindung beobachtet. Unter Wayland braucht es `ext-data-control`
oder `wlr-data-control`. Nicht unterstützte Compositoren und mehrdeutige
Sitzungen verhindern das Ersetzen, statt eine unvollständige Sicherung zu
versprechen. Ein Linux-Helfer bleibt Eigentümer und liefert seine Daten weiter,
solange kein anderer Prozess die Auswahl übernimmt. Nach Ablauf des Undo hält
er nur noch das aktuelle Angebot, nach Wiederherstellung die zurückgegebenen
Daten; diese sind dann der aktuelle Clipboard-Inhalt. Wird er beendet oder die
Desktop-Verbindung getrennt, kann das Angebot verloren gehen.

Windows verwendet einen benutzer- und sitzungsgebundenen Helfer mit einer
eigenen Fensterkennung. Der Leseprozess materialisiert die Formate innerhalb
von fünf Sekunden. Er kann bereits erfasste Quellen an den Helfer übergeben,
auch wenn ein weiterer Anbieter hängt. Win32-Formate wie Unicode, RTF,
HTML, DIB und Dateilisten sowie unterstützte Grafik-Handles haben eigene
Kopierwege. Aktive OLE-Objekte, virtuelle Dateien, private und nicht sicher
kopierbare Formate erlauben keine Zusage einer vollständigen Wiederherstellung.
Eine Ersetzung ohne Sicherung erzeugt niemals einen Undo-Eintrag.

## Konkurrenzgrenze

Unter Windows vergleicht der Helfer Sequenznummer und Eigentümer bei geöffneter
Zwischenablage unmittelbar vor dem Leeren. Die Daten für das Schreiben werden
vorher angelegt. Schlägt das Schreiben nach dem Leeren fehl, bleibt eine
vorhandene Sicherung für die bekannte eigene Generation erhalten. Die
Betriebssystemaufrufe beim Eigentümerwechsel können auf fremde Programme warten.


Weder `NSPasteboard` noch die unterstützten Linux-Protokolle bieten hier eine
atomare Operation „nur schreiben, wenn derselbe Eigentümer noch gilt“. Der
Helfer prüft unmittelbar vor dem Schreiben und bindet Undo an seinen eigenen
Schreibvorgang. Eine neue Kopie genau zwischen Prüfung und Schreiben kann
weiterhin überschrieben werden. Dieser verbleibende Wettlauf gehört zum
Produktvertrag; identische Bytes allein sind niemals ein Gültigkeitsnachweis.

## Prüfungen

Die Helfer werden mit unabhängigen nativen Lesern geprüft: vollständiger
Formatvergleich, binäre und leere Daten, einmalige Wiederherstellung, neuer
Eigentümer mit identischen Bytes, nicht lesbare und verzögerte Angebote,
Größen-/Zeitgrenzen, parallele Vorbereitung und private Socket-Ablage.
CLI-Vertragstests prüfen außerdem Abbruch vor dem Schreiben und die
Unverträglichkeit von `--undo` mit Konvertierungsoptionen. Die gemeinsame
Pipeline bleibt unverändert die Quelle der Fixture-Tests. Eine synthetische
Gegenprobe ersetzt keine echte Browser-Klickabnahme auf dem Desktop.
