#!/usr/bin/env python3
"""Sprachwahl am echten CLI-Einstieg, ohne Zugriff auf das Clipboard."""
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
CLI = ROOT / "bin/md-clip"


def run(*args, data=b"", status=0, **settings):
    env = os.environ.copy()
    for name in ("MD_CLIP_LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG"):
        env.pop(name, None)
    env.update(settings)
    result = subprocess.run([str(CLI), *args], input=data, capture_output=True, env=env, timeout=20)
    assert result.returncode == status, (args, result)
    return result


for settings, expected in (
    (dict(LANG="de_DE.UTF-8"), "de"),
    (dict(LANG="de-CH"), "de"),
    (dict(LANG="en_GB.UTF-8"), "en"),
    (dict(LANG="fr_FR.UTF-8"), "en"),
    (dict(LANG="de_AT.UTF-8", LC_MESSAGES="it_IT.UTF-8"), "en"),
    (dict(LANG="fr_FR.UTF-8", LC_MESSAGES="de_AT.UTF-8"), "de"),
    (dict(LC_ALL="C", LC_MESSAGES="de_DE.UTF-8"), "en"),
    (dict(LC_ALL="en_US.UTF-8", MD_CLIP_LANGUAGE="de"), "de"),
    (dict(LC_ALL="de_DE.UTF-8", MD_CLIP_LANGUAGE="en"), "en"),
):
    help_text = run("--help", **settings).stdout
    assert (b"Convert clipboard contents" if expected == "en" else b"Clipboard-Inhalt") in help_text, settings

raw = "Zeile 1\nGrüße — café\n\n".encode()
table = b'<table><tr><th>A</th><th>B</th></tr><tr><td colspan="2">VALUE</td></tr></table>'
codes = []
for language in ("de", "en"):
    env = dict(MD_CLIP_LANGUAGE=language)
    german = language == "de"
    error = run("--unknown", status=2, **env)
    assert not error.stdout and (b"Unbekannte Option" if german else b"Unknown option") in error.stderr
    plain = run("--stdin", "--plain", "--verbose", data=raw, **env)
    assert plain.stdout == raw and (b"Quelle: plain" if german else b"Source: plain") in plain.stderr
    report = json.loads(run("--doctor", "--json", **env).stdout)
    codes.append([(d["code"], d["severity"]) for d in report["diagnostics"]])
    assert (b"F\xc3\xa4higkeiten" if german else b"Capabilities") in run("--doctor", **env).stdout
    html = ("--stdin", "--from", "html")
    result = run(*html, "--tables", "text", data=table, **env)
    assert (b"Tabelle 1" if german else b"Table 1") in result.stdout, result
    assert (b"Spalten 1" if german else b"Columns 1") in result.stdout and result.stdout.count(b"VALUE") == 1
    assert (b"Vereinfachung" if german else b"Simplified") in result.stderr
    rejected = run(*html, data=table, status=3, **env)
    assert not rejected.stdout and (b"verbundene Tabellenzellen" if german else b"merged table cells") in rejected.stderr
    helper = subprocess.run([sys.executable, str(ROOT / "helpers/clipboard-undo-linux.py"), "invalid"],
                            capture_output=True, env=dict(os.environ, **env), timeout=5)
    assert helper.returncode == 2 and (b"Aufruf:" if german else b"Usage:") in helper.stderr
assert codes[0] == codes[1]
print("OK: Sprachwahl, englischer Standard, Diagnosecodes, Tabellen und unveränderte Nutzdaten")
