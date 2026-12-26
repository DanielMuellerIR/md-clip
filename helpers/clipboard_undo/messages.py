"""Dienstmeldungen erst im aufrufenden Prozess übersetzen, auch für ältere Dienste."""
import os
import re


_ENGLISH = {
    "Clipboard-Undo benötigt Linux und Python 3.8 oder neuer.": "Clipboard undo requires Linux and Python 3.8 or later.",
    "Sichere lokale Clipboard-Undo-Verbindungen werden nicht unterstützt.": "Secure local clipboard undo connections are unsupported.",
    "X11-Undo benötigt libX11 und libXfixes.": "X11 undo requires libX11 and libXfixes.",
    "Dieser Clipboard-Helfer benötigt Linux.": "This clipboard helper requires Linux.",
    "Kein gültiges Clipboard-Undo verfügbar.": "No clipboard backup is available to undo.",
    "Clipboard-Undo-Dienst konnte nicht gestartet werden.": "Could not start the clipboard undo service.",
    "Markdown-Ausgabe überschreitet 64 MiB.": "Markdown output exceeds 64 MiB.",
    "Clipboard-Undo-Dienst hat keine gültige Antwort geliefert.": "The clipboard undo service returned an invalid response.",
    "Unbekannter Clipboard-Undo-Aufruf.": "Unknown clipboard undo command.",
    "Ungültiger Clipboard-Undo-Aufruf.": "Invalid clipboard undo command.",
    "Clipboard-Undo-Dienst oder Sitzungsverbindung nicht verfügbar.": "Clipboard undo service or session connection unavailable.",
    "Zeitlimit beim Lesen des Clipboards erreicht.": "Timed out while reading the clipboard.",
    "XDG_RUNTIME_DIR ist kein privates Sitzungsverzeichnis.": "XDG_RUNTIME_DIR is not a private session directory.",
    "Clipboard-Undo-Verzeichnis ist nicht sicher.": "The clipboard undo directory is unsafe.",
    "Clipboard-Undo-Verzeichnis wurde ausgetauscht.": "The clipboard undo directory was replaced.",
    "Clipboard-Undo-Socket ist nicht sicher.": "The clipboard undo socket is unsafe.",
    "Clipboard-Undo-Prozess gehört einem anderen Benutzer.": "The clipboard undo process belongs to another user.",
    "Clipboard-Undo-Anfrage überschreitet das Zeitlimit.": "The clipboard undo request timed out.",
    "Unvollständige Clipboard-Undo-Anfrage.": "Incomplete clipboard undo request.",
    "Clipboard-Undo-Anfrage ist zu groß.": "The clipboard undo request is too large.",
    "Ungültige Clipboard-Undo-Anfrage.": "Invalid clipboard undo request.",
    "Clipboard-Undo-Ausgabe ist zu groß.": "Clipboard undo output is too large.",
    "Ungültige Clipboard-Undo-Anfrage oder Verbindung.": "Invalid clipboard undo request or connection.",
    "Eine Clipboard-Konvertierung ist bereits vorbereitet.": "A clipboard conversion is already pending.",
    "Clipboard wurde während der Sicherung geändert.": "The clipboard changed during backup.",
    "Clipboard-Sicherung fehlt oder ist abgelaufen.": "The clipboard backup is missing or has expired.",
    "Clipboard wurde seit der Sicherung geändert.": "The clipboard changed after backup.",
    "Die Markdown-Ausgabe ist kein UTF-8-Text.": "Markdown output is not valid UTF-8.",
    "Clipboard wurde nach der Konvertierung geändert.": "The clipboard changed after conversion.",
    "Ungültige Wayland-Nachricht.": "Invalid Wayland message.",
    "Ungültiger Wayland-Formatname.": "Invalid Wayland format name.",
    "Wayland-Sitzung oder XDG_RUNTIME_DIR fehlt.": "Missing Wayland session or XDG_RUNTIME_DIR.",
    "Wayland-Verbindung nicht verfügbar.": "Wayland connection unavailable.",
    "Wayland-Undo benötigt Data-Control.": "Wayland undo requires data control.",
    "Wayland-Undo benötigt genau einen Seat.": "Wayland undo requires exactly one seat.",
    "Das erste Wayland-Clipboard-Angebot ist nicht stabil lesbar.": "The initial Wayland clipboard offer is unstable.",
    "Wayland-Objektgrenze erreicht.": "Wayland object limit reached.",
    "Wayland-Verbindung wurde beendet.": "The Wayland connection closed.",
    "Unvollständige Wayland-Nachricht.": "Incomplete Wayland message.",
    "Wayland lehnt Data-Control ab.": "Wayland denied data control.",
    "Wayland-Sitzung wurde geändert.": "The Wayland session changed.",
    "Wayland Data-Control wurde beendet.": "Wayland data control stopped.",
    "Ungültiger Wayland-Datentransfer.": "Invalid Wayland data transfer.",
    "Clipboard-Formatangebot ist unvollständig oder zu groß.": "The clipboard format list is incomplete or too large.",
    "Clipboard-Format antwortet nicht rechtzeitig.": "A clipboard format timed out.",
    "Clipboard überschreitet die Sicherungsgrenze von 64 MiB.": "The clipboard exceeds the 64 MiB backup limit.",
    "Clipboard-Schreiben wurde abgewiesen.": "The clipboard write was rejected.",
    "X11-Verbindung nicht verfügbar.": "X11 connection unavailable.",
    "X11-Server unterstützt XFixes nicht.": "The X11 server does not support XFixes.",
    "X11-Transfergröße ist unbrauchbar.": "Invalid X11 transfer size.",
    "X11-Clipboard-Anfrage wurde abgewiesen.": "The X11 clipboard request was rejected.",
    "X11-Format ist nicht vollständig lesbar oder zu groß.": "An X11 format is too large or could not be read in full.",
    "X11-Transferfenster ist nicht mehr verfügbar.": "The X11 transfer window is no longer available.",
    "Formatantwort": "format response",
    "Ein angebotenes X11-Format ist nicht lesbar.": "Could not read an offered X11 format.",
    "INCR-Daten": "INCR data",
    "X11-INCR änderte sein Datenformat.": "X11-INCR changed its data format.",
    "X11-TARGETS ist nicht vollständig lesbar.": "Could not read X11 TARGETS in full.",
    "X11-Clipboard bietet nicht sicher wiederherstellbare Formate an.": "The X11 clipboard offers formats that cannot be safely restored.",
    "X11-Clipboard-Formatangebot ist unvollständig oder zu groß.": "The X11 clipboard format list is incomplete or too large.",
    "Ungültige X11-MULTIPLE-Anfrage.": "Invalid X11 MULTIPLE request.",
}


def english(message: str) -> str:
    if message in _ENGLISH:
        return _ENGLISH[message]
    # Nur die festen numerischen Felder des X11-Helfers übernehmen.
    match = re.fullmatch(r"(.+) \(X11-Typ (\d+), (.+)\)\.", message)
    if match:
        reason, target, phase = match.groups()
        return f"{english(reason + '.').rstrip('.')} (X11 type {target}, {english(phase)})."
    for pattern, template in (
        (r"INCR-Daten, (\d+) Bytes gelesen", "INCR data, {} bytes read"),
        (r"X11-INCR-Ankündigung ist ungültig \(Format (\d+), (\d+) Bytes\)\.",
         "Invalid X11 INCR announcement (format {}, {} bytes)."),
        (r"X11-INCR überschreitet die Sicherungsgrenze \((\d+) > (\d+) Bytes\)\.",
         "X11 INCR exceeds the backup limit ({} > {} bytes)."),
        (r"X11-INCR ist unvollständig \((\d+) von mindestens (\d+) Bytes\)\.",
         "Incomplete X11 INCR transfer ({} of at least {} bytes)."),
    ):
        match = re.fullmatch(pattern, message)
        if match:
            return template.format(*match.groups())
    return message


def localized(message: str) -> str:
    return message if os.environ.get("MD_CLIP_LANGUAGE") == "de" else english(message)
