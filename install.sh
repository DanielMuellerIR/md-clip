#!/usr/bin/env bash
# install.sh — CLI direkt aus diesem Git-Clone einrichten (macOS und Linux).
#
# Was passiert hier:
#   1. Prüfen, dass die Abhängigkeiten da sind (plattformabhängig).
#   2. Nur macOS: Swift-Helper aus helpers/clipboard-*.swift kompilieren.
#      Linux liest mit xclip/wl-clipboard; der Python-Helfer sichert alle Formate.
#   3. Symlink auf bin/md-clip anlegen (macOS: /usr/local/bin,
#      Linux: ~/.local/bin — dort braucht es kein sudo).
#
# Idempotent: kann mehrfach aufgerufen werden, baut den Helper bei Bedarf neu
# und überschreibt einen veralteten Symlink.

set -euo pipefail

# Projekt-Root ist das Verzeichnis, in dem dieses Skript liegt.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

# Pfade im Projekt.
MAIN_SCRIPT="bin/md-clip"

# --- Plattform erkennen (spiegelt bin/md-clip) ---
# shellcheck source=lib/language.sh
source "$SCRIPT_DIR/lib/language.sh"
case "$(uname -s)" in
  Darwin) PLATFORM="macos" ;;
  Linux)  PLATFORM="linux" ;;
  *)
    echo "$(msgf "FEHLER: Nicht unterstützte Plattform: %s" "ERROR: Unsupported platform: %s" "$(uname -s)")"
    echo "$(msg "       md-clip läuft auf macOS und Linux." "       md-clip runs on macOS and Linux.")"
    exit 2
    ;;
esac
select_language "$PLATFORM"

# Derselbe Fähigkeitscheck wie im Produkt, ohne Versionsstrings zu raten.
# shellcheck source=lib/pipeline.sh
source "$SCRIPT_DIR/lib/pipeline.sh"

# Default-Installationsziel. Kann per Env-Variable überschrieben werden,
# z.B. INSTALL_PREFIX=~/bin ./install.sh
#
# Unterschiedliche Defaults pro Plattform: Auf macOS ist /usr/local/bin der
# eingebürgerte Ort für Handinstalliertes (und via Homebrew meist schon dem
# Nutzer überschrieben). Auf Linux gehört /usr/local/bin root, jede
# Installation bräuchte also sudo — ~/.local/bin ist dort der vom
# XDG-Standard vorgesehene Nutzer-Ort und liegt bei den meisten
# Distributionen schon im PATH.
if [ "$PLATFORM" = "macos" ]; then
  INSTALL_PREFIX="${INSTALL_PREFIX:-/usr/local/bin}"
else
  INSTALL_PREFIX="${INSTALL_PREFIX:-$HOME/.local/bin}"
fi
INSTALL_TARGET="$INSTALL_PREFIX/md-clip"
ABS_MAIN="$SCRIPT_DIR/$MAIN_SCRIPT"

# Vor allen Abhängigkeitsprüfungen erklären, wenn die CLI bereits über die App
# eingerichtet ist. App-Nutzer brauchen weder System-pandoc noch Swift-Helper;
# ein später Fehler dazu würde den eigentlichen Sachverhalt verschleiern.
check_install_target() {
  if [ -L "$INSTALL_TARGET" ]; then
    CURRENT_TARGET=$(readlink "$INSTALL_TARGET")
    if [ "$CURRENT_TARGET" != "$ABS_MAIN" ] && [ -e "$INSTALL_TARGET" ]; then
      case "$CURRENT_TARGET" in
        */md-clip.app/Contents/Resources/bin/md-clip)
          echo "$(msg "ABBRUCH: md-clip ist bereits über die installierte App eingerichtet:" "STOP: md-clip is already set up through the installed app:")"
          echo "         $INSTALL_TARGET → $CURRENT_TARGET"
          echo
          echo "$(msg "         ./install.sh ist nur für die CLI direkt aus diesem Git-Clone gedacht" "      ./install.sh is only for the CLI in this Git checkout.")"
          echo "$(msg "         und wird für die App oder Sparkle-Updates nicht benötigt." "      The app and Sparkle updates do not need it.")"
          echo
          echo "$(msg "         App jetzt manuell auf Updates prüfen:" "      To check for app updates manually, run:")"
          echo "           md-clip --check-updates"
          echo
          echo "$(msg "         Ziel bleibt unverändert." "      Destination unchanged.")"
          ;;
        *)
          echo "$(msg "FEHLER: Der Befehl md-clip gehört bereits zu einer anderen Installation:" "ERROR: The md-clip command already belongs to another installation:")"
          echo "        $INSTALL_TARGET → $CURRENT_TARGET"
          echo "$(msg "        Ziel bleibt unverändert." "       Destination unchanged.")"
          ;;
      esac
      exit 2
    fi
  elif [ -e "$INSTALL_TARGET" ]; then
    echo "$(msg "FEHLER: Installationsziel ist bereits eine Datei oder ein Verzeichnis:" "ERROR: The installation target is already a file or directory:")"
    echo "        $INSTALL_TARGET"
    echo "$(msg "        Ziel bleibt unverändert." "       Destination unchanged.")"
    exit 2
  fi
}

echo "$(msg "==> md-clip-CLI direkt aus dem Git-Clone installieren" "==> Install the md-clip CLI from this Git checkout")"
echo "$(msg "    Projekt:   $SCRIPT_DIR" "    Project:   $SCRIPT_DIR")"
echo "$(msg "    Plattform: $PLATFORM" "    Platform:  $PLATFORM")"
echo "$(msg "    Ziel:      $INSTALL_TARGET" "    Target:    $INSTALL_TARGET")"
echo "$(msg "    App:       wird von diesem Skript nicht installiert" "    App:       this script does not install the app")"
echo

check_install_target

# --- 1. Dependency-Check ---
# Sammelt ALLE fehlenden Pakete und meldet sie in einem Rutsch. Wer drei
# Sachen nicht installiert hat, soll nicht dreimal hintereinander scheitern.
missing=()
command -v pandoc >/dev/null 2>&1 || missing+=("pandoc")
command -v perl   >/dev/null 2>&1 || missing+=("perl")

if [ "$PLATFORM" = "linux" ]; then
  command -v python3 >/dev/null 2>&1 || missing+=("$(msg 'python3 (vollständiges Undo)' 'python3 (full undo support)')")
  # Nur das Backend der laufenden Sitzung ist Pflicht. WAYLAND_DISPLAY ist
  # auch hier die Produkt-Weiche; DISPLAY wäre unter Wayland durch XWayland
  # häufig ebenfalls gesetzt und würde die falsche Abhängigkeit verlangen.
  if [ -n "${WAYLAND_DISPLAY:-}" ]; then
    if ! command -v wl-paste >/dev/null 2>&1; then
      missing+=("$(msg 'wl-clipboard (Wayland-Sitzung; wl-paste)' 'wl-clipboard (Wayland session, wl-paste)')")
    fi
  else
    command -v xclip >/dev/null 2>&1 || missing+=("$(msg 'xclip (X11-Sitzung)' 'xclip (X11 session)')")
  fi
fi

if [ "${#missing[@]}" -gt 0 ]; then
  echo "$(msg "FEHLER: Fehlende Abhängigkeiten: ${missing[*]}" "ERROR: Missing dependencies: ${missing[*]}")"
  echo
  if [ "$PLATFORM" = "macos" ]; then
    echo "       Installation: brew install pandoc"
  else
    echo "       Installation (Debian/Ubuntu/Mint):"
    echo "         sudo apt install pandoc xclip wl-clipboard libnotify-bin python3 libx11-6 libxfixes3"
    echo "       Installation (Fedora):"
    echo "         sudo dnf install pandoc xclip wl-clipboard libnotify python3 libX11 libXfixes"
    echo "       Installation (Arch):"
    echo "         sudo pacman -S pandoc xclip wl-clipboard libnotify python libx11 libxfixes"
  fi
  exit 2
fi

if [ "$PLATFORM" = "linux" ] && ! pandoc_supports_rtf; then
  echo "$(msg "FEHLER: Das installierte pandoc unterstützt das Eingabeformat RTF nicht." "ERROR: The installed version of pandoc does not support RTF input.")"
  echo "$(msg "        Bitte pandoc >= 2.15 installieren; die Paketversion von" "       Install pandoc 2.15 or later. The version packaged with")"
  echo "$(msg "        Ubuntu 22.04 ist dafür zu alt." "       Ubuntu 22.04 is too old.")"
  exit 2
fi

# `--sandbox` steckt in jedem HTML→Markdown-Aufruf und gibt es erst ab
# pandoc 2.15. Ohne die Prüfung liefe die Installation durch und erst die
# erste Konvertierung schlüge fehl.
if ! pandoc_supports_sandbox; then
  echo "$(msg "FEHLER: Das installierte pandoc kennt die Option --sandbox nicht." "ERROR: The installed version of pandoc does not support --sandbox.")"
  echo "$(msg "        Bitte pandoc >= 2.15 installieren." "       Install pandoc 2.15 or later.")"
  exit 2
fi
echo "$(msgf "✓ pandoc gefunden: %s" "✓ Found pandoc: %s" "$(pandoc --version | head -1)")"

# --- 2. Swift-Helper kompilieren (nur macOS) ---
# Auf Linux gibt es kein NSPasteboard und damit nichts zu bauen — das
# Clipboard liest dort xclip bzw. wl-paste.
if [ "$PLATFORM" = "macos" ]; then
  # swiftc kommt mit den Xcode CommandLineTools (xcode-select --install).
  # Wenn kein swiftc da ist, geben wir einen klaren Hinweis.
  if ! command -v swiftc >/dev/null 2>&1; then
    echo "$(msg "FEHLER: swiftc nicht gefunden. Der macOS-Build benötigt Swift 6." "ERROR: swiftc not found. The macOS build requires Swift 6.")"
    echo "       Installation: xcode-select --install"
    exit 2
  fi

  # shellcheck source=wrappers/macos-helpers.sh
  source "$SCRIPT_DIR/wrappers/macos-helpers.sh"
  target=$(uname -m)
  for helper in clipboard-html clipboard-rtf clipboard-undo md-clip-preview; do
    binary="helpers/$helper"
    if [ ! -x "$binary" ] || [ "helpers/$helper.swift" -nt "$binary" ] ||
      [ "helpers/$helper-main.swift" -nt "$binary" ] || [ wrappers/macos-helpers.sh -nt "$binary" ]; then
      echo "$(msg "==> Kompiliere $helper" "==> Compiling $helper")"
      compile_macos_helper "$helper" "$binary" "$target"
      chmod +x "$binary"
    else
      echo "$(msg "✓ Helper-Binary ist aktuell: $binary" "✓ Helper binary is up to date: $binary")"
    fi
  done
else
  "$SCRIPT_DIR/helpers/clipboard-undo-linux.py" dependencies || exit 2
  echo "$(msg "✓ Linux-Undo-Helfer und benötigte Bibliotheken verfügbar" "✓ Linux undo helper and required libraries are available")"
fi

# --- 3. Hauptskript ausführbar machen ---
chmod +x "$MAIN_SCRIPT"

# --- 4. Symlink sicher anlegen ---
if [ ! -d "$INSTALL_PREFIX" ]; then
  # Ein fehlendes Verzeichnis IM EIGENEN HOME legen wir einfach an: Das ist
  # der Normalfall auf Linux (~/.local/bin existiert auf einem frischen
  # System oft noch nicht) und braucht weder sudo noch eine Rückfrage.
  # Außerhalb des Homes bleiben wir vorsichtig und fragen nicht ungefragt
  # nach sudo, um irgendwo im System ein Verzeichnis anzulegen.
  case "$INSTALL_PREFIX" in
    "$HOME"/*)
      echo "$(msg "==> Lege $INSTALL_PREFIX an" "==> Creating $INSTALL_PREFIX")"
      mkdir -p "$INSTALL_PREFIX"
      ;;
    *)
      echo "$(msg "FEHLER: Verzeichnis existiert nicht: $INSTALL_PREFIX" "ERROR: Directory does not exist: $INSTALL_PREFIX")"
      echo "$(msg "       Vorher gezielt anlegen, zum Beispiel:" "       Create it first, for example:")"
      echo "         sudo mkdir -p \"$INSTALL_PREFIX\""
      echo "$(msg "       oder INSTALL_PREFIX auf ein Verzeichnis im Benutzerordner setzen." "       or set INSTALL_PREFIX to a directory in your home folder.")"
      exit 2
      ;;
  esac
fi

# Reguläre Dateien, Verzeichnisse und lebende fremde Symlinks gehören dem
# Nutzer. Ersetzen dürfen wir nur unseren eigenen Symlink oder einen
# nachweislich toten Symlink.
check_install_target

# Verlinken bewusst OHNE `ln -sf`. Zwischen der Prüfung direkt darüber und
# diesem Befehl liegt ein kurzer Moment, in dem am Ziel etwas Fremdes entstehen
# kann — und bei /usr/local/bin läuft der Befehl mit Root-Rechten. `-f` würde
# das ungefragt ersetzen. Stattdessen nehmen wir gezielt nur den eigenen oder
# toten Symlink weg (mehr hat check_install_target gerade nicht durchgelassen)
# und verlinken dann; taucht in diesem Moment doch etwas anderes auf, scheitert
# `ln` statt zu überschreiben. Denselben Weg geht der privilegierte Schritt in
# wrappers/launcher.sh.
#
# `-w` testet auf Schreibbarkeit aus Sicht des aktuellen Prozesses.
if [ -w "$INSTALL_PREFIX" ]; then
  if [ -L "$INSTALL_TARGET" ]; then
    rm -f "$INSTALL_TARGET"
  fi
  ln -s "$ABS_MAIN" "$INSTALL_TARGET"
else
  echo "$(msg "==> $INSTALL_PREFIX braucht sudo zum Schreiben" "==> Writing to $INSTALL_PREFIX requires sudo")"
  if [ -L "$INSTALL_TARGET" ]; then
    sudo rm -f "$INSTALL_TARGET"
  fi
  sudo ln -s "$ABS_MAIN" "$INSTALL_TARGET"
fi

echo "✓ Symlink: $INSTALL_TARGET → $ABS_MAIN"

# Ein Symlink, den der PATH nicht findet, sieht aus wie eine kaputte
# Installation („command not found"). Lieber hier einmal deutlich sagen.
# Die :-Rahmen um beide Seiten verhindern Teiltreffer (/usr/local/bin
# soll nicht in /usr/local/binaries „gefunden" werden).
case ":$PATH:" in
  *":$INSTALL_PREFIX:"*) ;;
  *)
    echo
    echo "$(msg "HINWEIS: $INSTALL_PREFIX liegt nicht in deinem PATH." "NOTE: $INSTALL_PREFIX is not in your PATH.")"
    echo "$(msg "         Ergänze in ~/.bashrc bzw. ~/.zshrc:" "      Add this to ~/.bashrc or ~/.zshrc:")"
    echo "           export PATH=\"$INSTALL_PREFIX:\$PATH\""
    ;;
esac

echo
echo "$(msg "Fertig. Test:" "Done. Try this command:")"
echo "  printf '%s\\n' '<p>$(msg "Hallo <b>Welt</b>" "Hello <b>World</b>")</p>' | md-clip --stdin --from html"
