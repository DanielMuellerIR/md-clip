#!/usr/bin/env bash
# Liest den Bericht der Pipeline und bewertet Strukturverluste.

CONVERTED=0
RESULT=""
TABLE_CELLS_FLATTENED=0
LAYOUT_TABLES_FLATTENED=0
TABLES_TEXT=0
IMAGES_ALT=0
IMAGES_OMITTED=0
SOURCE_REASON=""

# Der Bericht enthält nur feste Kennungen und Anzahlen, niemals Nutztext.
# Neue Kennungen werden ausdrücklich aufgenommen, statt fremde Daten als
# Shell-Ausdruck oder als erfolgreich bewertete Konvertierung zu behandeln.
read_conversion_report() {
  local record="" code count count_value
  TABLE_CELLS_FLATTENED=0
  LAYOUT_TABLES_FLATTENED=0
  TABLES_TEXT=0
  IMAGES_ALT=0
  IMAGES_OMITTED=0
  SOURCE_REASON=""
  if [ ! -f "$MD_CLIP_RESULT_FILE" ]; then
    err "$(msg "Konvertierungsbericht konnte nicht gelesen werden." "Could not read the conversion report.")"
    return 3
  fi
  # Bash lässt NUL in einer zeilenweisen Abfrage weg. Der Bericht darf
  # ausschließlich die Bytes des TSV-Formats enthalten.
  if IFS= read -r -d '' record < "$MD_CLIP_RESULT_FILE"; then
    err "$(msg "Ungültiger Konvertierungsbericht." "Invalid conversion report.")"
    return 3
  fi
  record=""
  while IFS= read -r record; do
    case "$record" in
      *$'\t'*) code=${record%%$'\t'*}; count=${record#*$'\t'} ;;
      *) err "$(msg "Ungültiger Konvertierungsbericht." "Invalid conversion report.")"; return 3 ;;
    esac
    case "$count" in
      ""|*[!0-9]*) err "$(msg "Ungültiger Konvertierungsbericht." "Invalid conversion report.")"; return 3 ;;
    esac
    [ "${#count}" -le 9 ] || { err "$(msg "Ungültiger Konvertierungsbericht." "Invalid conversion report.")"; return 3; }
    count_value=$((10#$count))
    [ "$count_value" -gt 0 ] || { err "$(msg "Ungültiger Konvertierungsbericht." "Invalid conversion report.")"; return 3; }
    case "$code" in
      table-cells-flattened) TABLE_CELLS_FLATTENED=$((TABLE_CELLS_FLATTENED + count_value)) ;;
      layout-tables-flattened) LAYOUT_TABLES_FLATTENED=$((LAYOUT_TABLES_FLATTENED + count_value)) ;;
      tables-text) TABLES_TEXT=$((TABLES_TEXT + count_value)) ;;
      images-alt) IMAGES_ALT=$((IMAGES_ALT + count_value)) ;;
      images-omitted) IMAGES_OMITTED=$((IMAGES_OMITTED + count_value)) ;;
      table-nested|table-spanned|table-ambiguous|empty-document|rtf-header-invalid)
        [ -n "$SOURCE_REASON" ] || SOURCE_REASON="$code" ;;
      *) err "$(msg "Unbekannter Konvertierungsbericht: $code" "Unknown conversion report: $code")"; return 3 ;;
    esac
  done < "$MD_CLIP_RESULT_FILE" || { err "$(msg "Konvertierungsbericht konnte nicht gelesen werden." "Could not read the conversion report.")"; return 3; }
  [ -z "$record" ] || { err "$(msg "Unvollständiger Konvertierungsbericht." "Incomplete conversion report.")"; return 3; }
}

source_label() {
  case "$1" in html) printf 'HTML' ;; rtf) printf 'RTF' ;; plain) msg 'Klartext' 'Plain text' ;; esac
}

source_failure_reason() {
  if [ "$STRICT" -eq 1 ] && { [ "$IMAGES_ALT" -gt 0 ] || [ "$IMAGES_OMITTED" -gt 0 ]; }; then
    msg 'Strenger Modus verbietet die Bildvereinfachung' 'strict mode prevents image simplification'
    return
  fi
  if [ "$STRICT" -eq 1 ] && { [ "$TABLE_CELLS_FLATTENED" -gt 0 ] || [ "$LAYOUT_TABLES_FLATTENED" -gt 0 ] || [ "$TABLES_TEXT" -gt 0 ]; }; then
    msg 'Strenger Modus verbietet die nötige Strukturvereinfachung' 'strict mode prevents the required structural changes'
    return
  fi
  case "$SOURCE_REASON" in
    rtf-header-invalid) msg 'kein gültiger RTF-Kopf' 'invalid RTF header' ;;
    table-nested) msg 'verschachtelte Tabelle nicht darstellbar' 'cannot represent nested tables' ;;
    table-spanned) msg 'verbundene Tabellenzellen nicht darstellbar' 'cannot represent merged table cells' ;;
    table-ambiguous) msg 'Tabellenzellen nicht eindeutig zuordenbar' 'ambiguous table cell positions' ;;
    empty-document)
      if [ "$IMAGES_ALT" -gt 0 ] || [ "$IMAGES_OMITTED" -gt 0 ]; then
        msg 'Bildbehandlung lässt keinen sichtbaren Inhalt' 'no visible content remains after processing images'
      else msg 'kein sichtbarer Rich-Text-Inhalt' 'no visible rich text content'; fi ;;
    *)
      if [ "$1" -eq 2 ]; then msg 'benötigtes Werkzeug oder Fähigkeit fehlt' 'a required tool or feature is missing'
      else msg 'Konvertierung fehlgeschlagen' 'conversion failed'; fi ;;
  esac
}

report_simplifications() {
  local label
  if [ "$TABLE_CELLS_FLATTENED" -gt 0 ]; then
    label=$(msg "Tabellenzellen" "table cells")
    if [ "$TABLE_CELLS_FLATTENED" -eq 1 ]; then label=$(msg "Tabellenzelle" "table cell"); fi
    conversion_note "$(msg "md-clip: Vereinfachung: $TABLE_CELLS_FLATTENED $label; Blockgrenzen und Umbrüche zusammengeführt." "md-clip: Simplified: $TABLE_CELLS_FLATTENED $label; merged block boundaries and line breaks.")"
  fi
  if [ "$LAYOUT_TABLES_FLATTENED" -gt 0 ]; then
    label=$(msg "RTF-Layouttabellen" "RTF layout tables")
    if [ "$LAYOUT_TABLES_FLATTENED" -eq 1 ]; then label=$(msg "RTF-Layouttabelle" "RTF layout table"); fi
    conversion_note "$(msg "md-clip: Vereinfachung: $LAYOUT_TABLES_FLATTENED $label in Absätze umgewandelt." "md-clip: Simplified: $LAYOUT_TABLES_FLATTENED $label converted to paragraphs.")"
  fi
  if [ "$TABLES_TEXT" -gt 0 ]; then
    label=$(msg "Tabellen" "tables")
    if [ "$TABLES_TEXT" -eq 1 ]; then label=$(msg "Tabelle" "table"); fi
    conversion_note "$(msg "md-clip: Vereinfachung: $TABLES_TEXT $label als beschrifteten Text dargestellt." "md-clip: Simplified: $TABLES_TEXT $label rendered as labeled text.")"
  fi
  if [ "$IMAGES_ALT" -gt 0 ]; then
    label=$(msg "Bilder" "images")
    if [ "$IMAGES_ALT" -eq 1 ]; then label=$(msg "Bild" "image"); fi
    conversion_note "$(msg "md-clip: Vereinfachung: $IMAGES_ALT $label auf Alternativtext reduziert." "md-clip: Simplified: $IMAGES_ALT $label reduced to alt text.")"
  fi
  if [ "$IMAGES_OMITTED" -gt 0 ]; then
    label=$(msg "Bilder" "images")
    if [ "$IMAGES_OMITTED" -eq 1 ]; then label=$(msg "Bild" "image"); fi
    conversion_note "$(msg "md-clip: Vereinfachung: $IMAGES_OMITTED $label entfernt." "md-clip: Simplified: $IMAGES_OMITTED $label removed.")"
  fi
}

has_simplification() {
  [ "$TABLE_CELLS_FLATTENED" -gt 0 ] || [ "$LAYOUT_TABLES_FLATTENED" -gt 0 ] \
    || [ "$IMAGES_ALT" -gt 0 ] || [ "$IMAGES_OMITTED" -gt 0 ] || [ "$TABLES_TEXT" -gt 0 ]
}
