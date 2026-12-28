#!/usr/bin/env bash
# Lese- und Schreibadapter, Rich-Text-Import und Benachrichtigung.

# Einige Clipboard-Anbieter liefern HTML als UTF-16. Die BOM bestimmt
# das Encoding. Bash-Variablen würden vor der Prüfung NUL-Bytes verlieren.
to_utf8() {
  local file="$1"
  local bom

  bom="$(head -c 3 "$file" | od -An -tx1 | tr -d ' \n')"

  case "$bom" in
    fffe*|feff*)
      # UTF-16, Little- oder Big-Endian. Wir übergeben iconv bewusst
      # „UTF-16" OHNE LE/BE-Suffix: In dieser Form wertet iconv die BOM
      # selbst aus, erkennt die Byte-Reihenfolge daran und entfernt sie
      # aus der Ausgabe. Mit „UTF-16LE" müssten wir die Reihenfolge selbst
      # bestimmen und die BOM bliebe als unsichtbares Zeichen im Text stehen.
      iconv -f UTF-16 -t UTF-8 < "$file"
      ;;
    efbbbf*)
      # UTF-8 mit BOM. Der Inhalt stimmt schon, nur die drei BOM-Bytes
      # müssen weg — sonst landen sie als unsichtbarer Fleck am Anfang des
      # Markdowns. `tail -c +4` gibt alles ab dem 4. Byte aus.
      tail -c +4 "$file"
      ;;
    *)
      # Kein BOM → schon reines UTF-8, unverändert durchreichen.
      cat "$file"
      ;;
  esac
}

# linux_clip_read: Liest den ersten verfügbaren der übergebenen MIME-Typen
# vom Clipboard und gibt ihn als UTF-8 auf stdout aus.
# Exit 0 = etwas gefunden, Exit 1 = kein Typ vorhanden, Exit 2 = Daten unlesbar.
#
# Mehrere Typen, weil sich die Programme nicht einig sind: RTF liegt je nach
# Quelle als text/rtf oder als application/rtf an.
linux_clip_read() {
  local mime tmp="$WORK_DIR/clipboard-source" failed=1

  for mime in "$@"; do
    # Ein fehlender Typ liefert keine Daten. Teilausgaben dagegen belegen
    # einen Lesefehler, auch wenn der nächste MIME-Typ gar nicht vorliegt.
    if [ "$CLIP_BACKEND" = "wayland" ]; then
      run_clip_reader wl-paste --no-newline --type "$mime" > "$tmp" 2>/dev/null
    else
      run_clip_reader xclip -selection clipboard -target "$mime" -out > "$tmp" 2>/dev/null
    fi || {
      if [ -s "$tmp" ]; then failed=2; fi
      continue
    }

    # Eine leere Datei kann entstehen, weil
    # manche xclip-Versionen bei fehlendem Typ trotzdem Exit 0 melden und
    # einfach nichts ausgeben.
    if [ -s "$tmp" ]; then
      # Auch bei Abbruch räumt die CLI das Arbeitsverzeichnis auf.
      # iconv kann vor einem Fehler bereits einen Teil ausgegeben haben.
      to_utf8 "$tmp" > "$tmp.utf8" || { failed=2; continue; }
      [ -s "$tmp.utf8" ] || continue
      cat "$tmp.utf8" || return 2
      rm -f "$tmp" "$tmp.utf8"
      return 0
    fi
  done

  rm -f "$tmp" "$tmp.utf8"
  return "$failed"
}

# clip_read_html: HTML-Flavor vom Clipboard holen.
# Exit 0 + HTML auf stdout, wenn vorhanden; sonst Exit 1 ohne Ausgabe.
clip_read_html() {
  if [ "$PLATFORM" = "macos" ]; then
    run_clip_reader "$HTML_HELPER" 2>/dev/null
  else
    linux_clip_read text/html
  fi
}

# clip_read_rtf: RTF-Flavor vom Clipboard holen.
#
# Auf macOS nutzen wir den Swift-Helper statt `pbpaste -Prefer rtf`, weil
# pbpaste auf Plain Text ausweicht, sobald zusätzlich zum RTF auch RTFD auf
# dem Clipboard liegt (typisch für TextEdit-Inhalte mit Bildern). Der Helper
# greift direkt auf den .rtf-Flavor in NSPasteboard zu — zuverlässig.
clip_read_rtf() {
  if [ "$PLATFORM" = "macos" ]; then
    run_clip_reader "$RTF_HELPER" 2>/dev/null
  else
    linux_clip_read text/rtf application/rtf
  fi
}

# clip_read_text: Plain-Text vom Clipboard holen.
clip_read_text() {
  if [ "$PLATFORM" = "macos" ]; then
    run_clip_reader pbpaste
  elif [ "$CLIP_BACKEND" = "wayland" ]; then
    # --no-newline: wl-paste hängt sonst ein Newline an, das im Original
    # nicht stand. pbpaste tut das nicht — so verhalten sich beide gleich.
    run_clip_reader wl-paste --no-newline 2>/dev/null
  else
    run_clip_reader xclip -selection clipboard -out 2>/dev/null
  fi
}

# Die Helfer halten die vollständige Formatsicherung nur im Arbeitsspeicher.
# Die Ersetzung bleibt an dieselbe Clipboard-Generation wie die Sicherung gebunden.
undo_helper_path() {
  local name
  if [ "$PLATFORM" = macos ]; then name=clipboard-undo; else name=clipboard-undo-linux.py; fi
  if [ -x "$SCRIPT_DIR/$name" ]; then
    printf '%s\n' "$SCRIPT_DIR/$name"
  else
    printf '%s\n' "$PROJECT_ROOT/helpers/$name"
  fi
}

clip_undo_command() {
  local helper
  helper=$(undo_helper_path)
  [ -x "$helper" ] || { err "$(msg "Undo-Helfer fehlt (install.sh ausführen)." "Undo helper missing. Run install.sh.")"; return 2; }
  "$helper" "$@"
}

native_preview_helper_path() {
  [ "$PLATFORM" = macos ] || return 2
  if [ -n "$BUNDLE_MACOS_DIR" ] && [ -x "$BUNDLE_MACOS_DIR/md-clip-preview" ]; then
    printf '%s\n' "$BUNDLE_MACOS_DIR/md-clip-preview"
  else printf '%s\n' "$PROJECT_ROOT/helpers/md-clip-preview"; fi
}

native_preview_available() {
  local helper
  helper=$(native_preview_helper_path) || return 1
  [ -x "$helper" ]
}

clip_read_tools_ready() {
  case "$PLATFORM:$CLIP_BACKEND" in
    macos:*) command -v pbpaste ;;
    linux:x11) command -v xclip ;;
    linux:wayland) command -v wl-paste ;;
  esac >/dev/null 2>&1
}

# Feste Kennung statt ungefilterter Helferfehler; Diagnose liest keine Nutzdaten.
clip_diagnose() {
  local helper diagnosis
  helper=$(undo_helper_path)
  [ -x "$helper" ] || { printf 'undo-helper-missing'; return; }
  if [ "$PLATFORM" = linux ] && ! command -v python3 >/dev/null 2>&1; then
    printf 'python-missing'; return
  fi
  diagnosis=$("$helper" diagnose 2>/dev/null) || { printf 'undo-helper-failed'; return; }
  case "$diagnosis" in
    ok|macos-session-missing|python-unsupported|local-security-unsupported|runtime-unsafe|x11-session-missing|x11-connect-failed|x11-libraries-missing|x11-xfixes-missing|wayland-runtime-missing|wayland-connect-failed|wayland-data-control-missing|wayland-seat-unsupported)
      printf '%s' "$diagnosis" ;;
    *) printf 'undo-helper-failed' ;;
  esac
}

clip_prepare_replace() { clip_undo_command prepare; }
clip_cancel_replace() { clip_undo_command cancel "$1"; }
clip_restore() { clip_undo_command undo; }

# clip_write_text ersetzt alle Rich-Flavors durch Text. Der Helfer prüft direkt
# davor den ursprünglichen Eigentümer und bindet Undo an seinen Schreibvorgang.
clip_write_text() {
  clip_undo_command replace "$UNDO_TOKEN"
}

# rtf_fix_escaped_newlines liegt in lib/pipeline.sh und wird dort von
# Produkt und Tests gemeinsam verwendet.

# rtf_to_html: RTF von stdin nach HTML auf stdout.
#
# macOS: textutil (Bordmittel, nutzt Apples eigenen RTF-Parser).
# Linux: pandocs RTF-Reader (seit pandoc 2.19), plus die Spec-Korrektur oben.
#
# Beide Wege liefern für tests/fixtures/word-rtf.rtf identisches Markdown —
# das pinnt der word-rtf-Test auf beiden Plattformen gegen dieselbe Erwartung.
rtf_to_html() {
  if [ "$PLATFORM" = "macos" ]; then
    # textutil setzt die \par-Kurzform von sich aus korrekt um — hier ist
    # rtf_fix_escaped_newlines nicht nötig und bleibt bewusst weg, damit der
    # macOS-Pfad exakt der bisherige bleibt.
    textutil -convert html -format rtf -stdin -stdout
  else
    rtf_fix_escaped_newlines | pandoc -f rtf -t html
  fi
}

# Nur Werkzeuge des tatsächlich ausgeführten Weges prüfen. Rückgabe statt
# exit: auto darf einen nicht verfügbaren Rich-Weg überspringen.
check_dependencies() {
  local kind="$1" tool
  local required=()
  if [ "$kind" = write ]; then
    clip_undo_command available || return 2
    return 0
  fi
  case "$kind" in
    html|rtf) required=(pandoc perl) ;;
  esac
  if [ "$kind" = rtf ] && [ "$PLATFORM" = macos ]; then required+=(textutil); fi
  if [ "$kind" = read ]; then
    case "$PLATFORM:$CLIP_BACKEND:$kind" in
      macos:*:read)
        case "$FROM" in
          html) [ -x "$HTML_HELPER" ] || { err "$(msg "HTML-Helper fehlt (install.sh ausführen)." "HTML helper missing. Run install.sh.")"; return 2; } ;;
          rtf) [ -x "$RTF_HELPER" ] || { err "$(msg "RTF-Helper fehlt (install.sh ausführen)." "RTF helper missing. Run install.sh.")"; return 2; } ;;
          plain) required=(pbpaste) ;;
          auto) ;; # Fehlende einzelne Flavor-Werkzeuge überspringen.
        esac ;;
      linux:wayland:read) required=(wl-paste) ;;
      linux:x11:read) required=(xclip) ;;
    esac
  fi
  for tool in ${required[@]+"${required[@]}"}; do
    command -v "$tool" >/dev/null 2>&1 || {
      err "$(msg "Fehlende Dependency: $tool" "Missing dependency: $tool")"; return 2;
    }
  done
  case "$kind" in
    html|rtf)
      if ! pandoc_supports_sandbox; then
        err "$(msg "Das installierte pandoc kennt die Option --sandbox nicht. Bitte pandoc >= 2.15 installieren." "The installed version of pandoc does not support --sandbox. Install pandoc 2.15 or later.")"
        return 2
      fi ;;
  esac
  if [ "$kind" = rtf ] && [ "$PLATFORM" = linux ] && ! pandoc_supports_rtf; then
    err "$(msg "Pandoc unterstützt das Eingabeformat RTF nicht. Bitte pandoc >= 2.15 installieren." "Pandoc does not support RTF input. Install pandoc 2.15 or later.")"
    return 2
  fi
}

# notify: Desktop-Notification anzeigen, wenn --notify gesetzt ist.
# Auf macOS via osascript (Bordmittel), auf Linux via notify-send (libnotify).
notify() {
  if [ "$NOTIFY" -eq 0 ] || [ "$QUIET" -eq 1 ]; then
    return 0
  fi

  if [ "$PLATFORM" = "macos" ]; then
    # Bundle-Layout: Die Erfolgsmeldung zeigt der HUD-Helfer als kurzes
    # Einblend-Fenster der App — ohne Erlaubnis-Mechanik des Notification
    # Centers, die für md-clips Aufrufwege (Dock, Hotkey, Skript) nicht
    # tragfähig ist (Begründung in helpers/md-clip-hud.swift). Entkoppelt
    # gestartet: Das Ein-/Ausblenden dauert gut zwei Sekunden, und darauf
    # soll weder die CLI noch der Launcher warten. Der osascript-Weg unten
    # bleibt der Fallback der git-Installation ohne App-Bundle.
    local hud
    hud="$BUNDLE_MACOS_DIR/md-clip-hud"
    if [ -n "$BUNDLE_MACOS_DIR" ] && [ -x "$hud" ]; then
      "$hud" "$1" >/dev/null 2>&1 &
      return 0
    fi
    # Anführungszeichen und Backslashes im Meldungstext würden den AppleScript-
    # Parser durcheinander bringen, wenn wir sie roh in den String interpolieren.
    # Lösung: osascript als argv-Aufruf (-e mit getrennten Argumenten) — dann
    # wird der Text als AppleScript-Literal übergeben, nicht als String-Konkatenation.
    # Das umgeht die Injection vollständig, weil kein String-Building mehr nötig ist.
    osascript \
      -e 'on run argv' \
      -e 'display notification (item 1 of argv) with title "md-clip"' \
      -e 'end run' \
      -- "$1" || true
  else
    # notify-send nimmt Titel und Text als zwei normale Argumente — kein
    # String-Building, also auch hier keine Injection möglich. Das `--`
    # trennt Optionen von Argumenten, damit eine Meldung, die mit „-"
    # beginnt, nicht als Flag missverstanden wird.
    #
    # `|| true`, weil notify-send einen laufenden Notification-Daemon über
    # D-Bus braucht: Über SSH, in einem Container oder in einer reinen
    # Terminal-Sitzung gibt es keinen — die fehlende Notification darf den
    # eigentlichen Job (Markdown konvertieren) niemals scheitern lassen.
    notify-send -- "md-clip" "$1" || true
  fi
}

# is_mso_html: Prüft, ob ein HTML-Blob aus Microsoft Word stammt.
# Word legt seine eigene HTML-Variante aufs Clipboard, voller Office-XML-
# Namespaces und mso-*-CSS — strukturell so verbogen, dass Pandoc damit
# komplett überfordert ist (Output: rohes HTML statt Markdown). Wenn wir
# diese Variante erkennen, ist der RTF-Pfad fast immer das bessere
# Ergebnis. Heuristik:
#   1. Office-Namespace im <html>-Tag (sehr zuverlässig), ODER
#   2. mindestens 10 `mso-`-Marker im Body (Fallback für variantenreiche
#      Office-Versionen).
# Argument: $1 = erfasste HTML-Datei.
# Rückgabe: 0 wenn MSO, 1 wenn normales HTML.
is_mso_html() {
  command -v perl >/dev/null 2>&1 || return 1
  # NUL nur für die Heuristik entfernen. Auch minifiziertes HTML kann zehn
  # Marker auf derselben Zeile enthalten.
  perl -0777 -e '
    my $html = <STDIN>;
    exit 1 unless defined $html;
    $html =~ tr/\0//d;
    exit 0 if $html =~ /microsoft-com:office|name=Generator content="Microsoft/;
    for (1 .. 10) { exit 1 unless $html =~ /mso-/g; }
  ' < "$1"
}

# Nur die Präferenz liegt auf der Platte, nie der Inhalt der Sicherung.
undo_mode_path() {
  if [ "$PLATFORM" = macos ]; then
    printf '%s/Library/Application Support/md-clip/undo-mode\n' "${HOME:?}"
  else
    printf '%s/md-clip/undo-mode\n' "${XDG_CONFIG_HOME:-${HOME:?}/.config}"
  fi
}

read_undo_mode() {
  local path value parent failure
  path=$(undo_mode_path) || return 2
  if [ ! -e "$path" ]; then
    # -e allein unterscheidet fehlende Einstellungen nicht von gesperrten
    # Verzeichnissen, defekten Links oder einer Datei im Elternpfad.
    # Auch ein zu langer Pfad oder ein E/A-Fehler kann -e scheitern lassen.
    # Bei einer unbekannten Diagnose vorsichtshalber nicht ersetzen.
    failure=$(LC_ALL=C stat -- "$path" 2>&1 >/dev/null) && return 2
    case "$failure" in *": No such file or directory") ;; *) return 2 ;; esac
    parent=$path
    while [ ! -e "$parent" ]; do
      [ ! -L "$parent" ] || return 2
      case "$parent" in
        /|.) return 2 ;;
        */*) parent=${parent%/*}; parent=${parent:-/} ;;
        *) parent=. ;;
      esac
    done
    [ -d "$parent" ] && [ -x "$parent" ] || return 2
    printf 'always\n'
    return
  fi
  [ -f "$path" ] && value=$(cat "$path") || return 2
  case "$value" in
    always|ask|safe) printf '%s\n' "$value" ;;
    *) return 2 ;;
  esac
}

save_undo_mode() (
  local path tmp
  umask 077
  path=$(undo_mode_path) || exit 2
  mkdir -p "${path%/*}" && [ ! -d "$path" ] || exit 2
  tmp=$(mktemp "$path.XXXXXX") || exit 2
  trap 'rm -f "$tmp"' EXIT
  printf '%s\n' "$1" > "$tmp" && mv -f "$tmp" "$path"
)

choose_undo_mode() {
  local choice
  choice=$(osascript - "$1" <<'APPLESCRIPT'
on run argv
    set modes to {"always", "ask", "safe"}
    set german to (system attribute "MD_CLIP_LANGUAGE") is "de"
    if german then
        set titles to {"Immer konvertieren", "Nachfragen", "Sicherer Modus"}
        set heading to "md-clip – Einstellungen"
        set question to "Wenn die Zwischenablage nicht vollständig gesichert werden kann:"
        set saveTitle to "Speichern"
        set cancelTitle to "Abbrechen"
    else
        set titles to {"Always replace", "Ask before replacing", "Cancel replacement"}
        set heading to "md-clip – Settings"
        set question to "If md-clip cannot back up all clipboard contents:"
        set saveTitle to "Save"
        set cancelTitle to "Cancel"
    end if
    repeat with idx from 1 to 3
        if item idx of modes is item 1 of argv then set currentMode to item idx of titles
    end repeat
    set picked to choose from list titles with title heading with prompt question default items {currentMode} OK button name saveTitle cancel button name cancelTitle
    if picked is false then return "cancel"
    repeat with idx from 1 to 3
        if item idx of titles is item 1 of picked then return item idx of modes
    end repeat
end run
APPLESCRIPT
  ) || return 2
  case "$choice" in
    always|ask|safe) save_undo_mode "$choice" ;;
    cancel) return 0 ;;
    *) return 2 ;;
  esac
}

confirm_unsecured() {
  local answer warning
  warning="$(msg "Der aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen. Trotzdem ersetzen?" "You may lose the current clipboard contents. Replace them anyway?")"
  if [ "$PLATFORM" = macos ] && { [ "${MD_CLIP_GUI:-}" = 1 ] || [ "$NATIVE_PREVIEW" -eq 1 ]; }; then
    run_io_command osascript - "$warning" > "$WORK_DIR/answer" 2>/dev/null <<'APPLESCRIPT' || return 4
on run argv
    if (system attribute "MD_CLIP_LANGUAGE") is "de" then
        set heading to "md-clip – Rücknahme nicht möglich"
        set choices to {"Abbrechen", "Einmal ja", "Immer ja"}
    else
        set heading to "md-clip – Undo Unavailable"
        set choices to {"Cancel", "Just Once", "Always"}
    end if
    set clicked to button returned of (display dialog (item 1 of argv) with title heading buttons choices default button 1 cancel button 1 with icon caution)
    if clicked is item 2 of choices then return "once"
    if clicked is item 3 of choices then return "always"
    return "cancel"
end run
APPLESCRIPT
    IFS= read -r answer < "$WORK_DIR/answer" || return 4
  else
    # Kein Wechsel zu /dev/tty bei umgeleiteter CLI, etwa aus einem Skript.
    if [ ! -t 0 ] || [ ! -t 2 ] || ! ( : < /dev/tty ) 2>/dev/null; then
      err "$(msg "Rücknahme nicht möglich. Für eine Ersetzung ohne Nachfrage --undo-mode always angeben." "Undo unavailable. Use --undo-mode always to replace without confirmation.")"
      return 4
    fi
    msgf '%s\n[einmal/immer/Abbrechen] ' '%s\n[once/always/Cancel] ' "$warning" >&2
    IFS= read -r answer </dev/tty || return 4
    case "$MD_CLIP_LANGUAGE:$answer" in
      de:einmal|en:once) answer=once ;;
      de:immer|en:always) answer=always ;;
      *) return 4 ;;
    esac
  fi
  case "$answer" in
    once) return 0 ;;
    always) save_undo_mode always || { err "$(msg "Einstellung konnte nicht gespeichert werden." "Could not save the setting.")"; return 2; } ;;
    *) return 4 ;;
  esac
}
