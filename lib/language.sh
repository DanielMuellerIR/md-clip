#!/usr/bin/env bash
# Vor der UTF-8-Umstellung aufrufen. Alle Kindprozesse erben dieselbe Sprache.
select_language() {
  local locale
  case "${MD_CLIP_LANGUAGE:-}" in
    de|en) export MD_CLIP_LANGUAGE; return ;;
  esac
  locale=${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}
  if [ "$1" = app ] || { [ "$1" = macos ] && [ -z "$locale" ]; }; then
    # Nur die erste Anzeigesprache zählt, auch wenn Deutsch weiter unten steht.
    locale=$(defaults read -g AppleLanguages 2>/dev/null | awk -F '[^a-zA-Z]+' '
      { for (i = 1; i <= NF; i++) if ($i != "") { print $i; exit } }
    ') || locale=""
  fi
  case "$locale" in
    [dD][eE]|[dD][eE][-_.@]*) MD_CLIP_LANGUAGE=de ;;
    *) MD_CLIP_LANGUAGE=en ;;
  esac
  export MD_CLIP_LANGUAGE
}

msg() {
  if [ "${MD_CLIP_LANGUAGE:-}" = de ]; then printf '%s' "$1"
  else printf '%s' "$2"; fi
}

# Nur feste Formatvorlagen übergeben. Pfade und Nutzdaten sind eigene Argumente.
msgf() {
  local format="$2"
  if [ "${MD_CLIP_LANGUAGE:-}" = de ]; then format="$1"; fi
  shift 2
  # shellcheck disable=SC2059
  printf -- "$format" "$@"
}
