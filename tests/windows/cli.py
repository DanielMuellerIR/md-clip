#!/usr/bin/env python3
"""Datei- und stdin-Vertrag prüfen: py tests/windows/cli.py PFAD_ZUR_MD_CLIP_EXE."""

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


FIXTURES = Path(__file__).resolve().parents[1] / "fixtures"
TARGETS = ("gfm", "markdown", "commonmark")
UNDO_MODES = ("always", "ask", "safe")
COMPLEX_CELLS = (
    b"<table><tr><th>A</th><th>B</th></tr>"
    b"<tr><td>one<br>two</td><td><p>three</p><p>four</p></td></tr></table>"
)
SPANNED = b'<table><tr><th>A</th><th>B</th></tr><tr><td colspan="2">VALUE</td></tr></table>'


def markdown_text(data):
    # Zeilenenden dürfen sich unterscheiden, Leerzeichen und Schluss-LF bleiben prüfbar.
    return data.replace(b"\r\n", b"\n").decode("utf-8")


class WindowsCliTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory(prefix="md-clip Windows Test ")
        self.addCleanup(directory.cleanup)
        self.directory = Path(directory.name)

    def cli(self, *args, data=b"", status=0, language="de"):
        result = subprocess.run(
            [str(EXECUTABLE), *map(str, args)],
            input=data,
            env=dict(os.environ, MD_CLIP_LANGUAGE=language),
            capture_output=True,
            cwd=self.directory,
            timeout=30,
        )
        self.assertEqual(
            result.returncode, status,
            f"{args}: stderr={result.stderr.decode('utf-8', errors='replace')!r}, stdout={result.stdout!r}",
        )
        if status:
            self.assertEqual(result.stdout, b"", args)
            self.assertTrue(result.stderr, args)
        return result

    def html(self, source, *args, status=0):
        return self.cli("--stdin", "--from", "html", *args, data=source, status=status)

    def test_english(self):
        self.assertIn(b"convert formatted text", self.cli("--help", language="en").stdout)
        self.assertIn(b"Capabilities:", self.cli("--doctor", language="en").stdout)
        self.assertIn(b"Unknown argument", self.cli("--unknown", language="en", status=2).stderr)
        table = self.cli("--stdin", "--from", "html", "--tables", "text", data=SPANNED, language="en")
        self.assertIn(b"Table 1", table.stdout)
        self.assertIn(b"1 table rendered as labeled text", table.stderr)

    def test_help_version_and_diagnose(self):
        help_text = self.cli("-h").stdout
        for flag in (
            b"--stdin", b"--input", b"--from", b"--to", b"--strict", b"--images",
            b"--tables", b"--doctor", b"--undo-mode", b"--get-undo-mode", b"--set-undo-mode",
        ):
            self.assertIn(flag, help_text)
        self.assertRegex(self.cli("-v").stdout.decode("utf-8"), r"^md-clip \d+\.\d+")
        self.assertIn(b"F\xc3\xa4higkeiten", self.cli("--doctor").stdout)
        result = self.cli("--doctor", "--json")
        self.assertEqual(result.stderr, b"")
        report = json.loads(result.stdout)
        self.assertEqual(report["diagnostics_version"], 1)
        self.assertEqual(report["backend"].lower(), "windows")
        for flag in ("stdin", "files", "strict", "sandbox", "rtf_reader", "table_filter"):
            self.assertIs(report[flag], True, report)
        for capability in ("plain_input", "html_conversion", "rtf_conversion"):
            self.assertIs(report["capabilities"][capability], True, report)
        self.assertEqual(set(report["image_modes"]), {"keep", "alt", "omit"})
        self.assertEqual(set(report["table_modes"]), {"reject", "text"})
        self.assertIsInstance(report["session"]["status"], str)
        self.assertIsInstance(report["session"]["code"], str)
        self.assertIsInstance(report["diagnostics"], list)

    def test_bad_arguments(self):
        missing = self.directory / "fehlt.html"
        for args in (
            ("--unbekannt",), ("unerwartet",), ("--", "unerwartet"),
            ("--stdin",), ("--stdin", "--input", missing),
            ("--input",), ("--input", missing),
            ("--json",), ("--preview",), ("--preview-window",),
            ("--plain", "--from", "html"),
            ("--stdin", "--from", "text"), ("--stdin", "--plain", "--to", "html"),
            ("--stdin", "--plain", "--images", "drop"),
            ("--stdin", "--plain", "--tables", "drop"),
            ("--doctor", "--strict"), ("--help", "--version"),
        ):
            with self.subTest(args=args):
                self.cli(*args, status=2)

    def test_undo_mode_arguments_without_clipboard(self):
        saved = self.cli("--get-undo-mode").stdout.decode("utf-8").splitlines()
        self.assertEqual(len(saved), 1)
        self.assertIn(saved[0], UNDO_MODES)
        for mode in UNDO_MODES:
            with self.subTest(mode=mode):
                result = self.cli("--stdin", "--plain", "--undo-mode", mode, status=2)
                self.assertIn(b"--replace", result.stderr)
        self.cli("--stdin", "--plain", "--replace", "--undo-mode", "unbekannt", status=2)
        self.cli("--set-undo-mode", "unbekannt", status=2)
        self.cli("--get-undo-mode", "--strict", status=2)
        self.assertEqual(
            self.cli("--get-undo-mode").stdout.decode("utf-8").splitlines(), saved,
        )

    def test_plain_preserves_bytes_and_checks_empty_input(self):
        data = "Grüße 😀\n".encode("utf-8") + b"\x00\xff\x1a\r\n\n"
        source = self.directory / "Grüße mit Leerzeichen.txt"
        source.write_bytes(data)
        for args in (
            ("--input", source),
            ("--stdin", "-f", "plain"),
            ("--stdin", "-p", "--strict", "-t", "commonmark", "-q"),
        ):
            with self.subTest(args=args):
                self.assertEqual(self.cli(*args, data=data).stdout, data)
        self.cli("--stdin", "--plain", status=1)

    def test_shared_html_fixtures(self):
        sources = sorted(FIXTURES.glob("*.html"))
        self.assertTrue(sources, f"Keine HTML-Fixtures unter {FIXTURES}")
        for source in sources:
            ref = source.with_suffix(".expected.md")
            with self.subTest(fixture=source.name):
                result = self.cli("--input", source, "--quiet", "--to", "gfm")
                self.assertMultiLineEqual(markdown_text(result.stdout), markdown_text(ref.read_bytes()))
                self.assertEqual(result.stderr, b"")

    def test_rtf_from_file_and_stdin(self):
        source = FIXTURES / "word-rtf.rtf"
        expected = markdown_text(source.with_suffix(".expected.md").read_bytes())
        result = self.cli("--input", source, "--quiet")
        self.assertMultiLineEqual(markdown_text(result.stdout), expected)
        result = self.cli("--stdin", "--from", "rtf", "--verbose", data=source.read_bytes())
        self.assertMultiLineEqual(markdown_text(result.stdout), expected)
        self.assertIn(b"Quelle: rtf", result.stderr)
        for data in (b"<b>kein RTF</b>", rb"{\rtf10\ansi falsche Version}"):
            with self.subTest(data=data):
                result = self.cli("--stdin", "--from", "rtf", data=data, status=3)
                self.assertIn(b"RTF-Kopf", result.stderr)

    def test_dialects_and_structure_report(self):
        for target in TARGETS:
            with self.subTest(target=target):
                args = ("--to", target)
                result = self.html(COMPLEX_CELLS, *args)
                self.assertIn(b"one", result.stdout)
                self.assertIn(b"four", result.stdout)
                if target == "markdown":
                    self.assertNotIn(b"Vereinfachung", result.stderr)
                    self.assertEqual(self.html(COMPLEX_CELLS, *args, "--strict").stdout, result.stdout)
                else:
                    self.assertIn(b"one two", result.stdout)
                    self.assertIn(b"three four", result.stdout)
                    self.assertIn(b"2 Tabellenzellen", result.stderr)
                    strict = self.html(COMPLEX_CELLS, *args, "--strict", status=3)
                    self.assertIn(b"Strenger Modus", strict.stderr)
                quiet = self.html(COMPLEX_CELLS, *args, "--quiet")
                self.assertEqual(quiet.stdout, result.stdout)
                self.assertEqual(quiet.stderr, b"")

    def test_table_modes(self):
        simple = (
            b"<table><tr><th>Name</th><th>Wert</th></tr>"
            b"<tr><td>A</td><td>1</td></tr></table>"
        )
        expected = markdown_text((FIXTURES / "data-table.expected.md").read_bytes())
        self.assertMultiLineEqual(markdown_text(self.html(simple, "--strict").stdout), expected)
        rejected = self.html(SPANNED, "--tables", "reject", status=3)
        self.assertIn(b"verbundene Tabellenzellen", rejected.stderr)
        as_text = self.html(SPANNED, "--tables", "text")
        text = markdown_text(as_text.stdout)
        self.assertIn("Textdarstellung (2 Spalten)", text)
        self.assertIn("VALUE", text)
        self.assertIn(b"1 Tabelle als beschrifteten Text", as_text.stderr)
        strict = self.html(SPANNED, "--tables", "text", "--strict", status=3)
        self.assertIn(b"Strenger Modus", strict.stderr)

    def test_image_modes(self):
        source = b'<p>before <img src="diagram.png" alt="Diagramm"> after</p>'
        kept = self.html(source, "--images", "keep", "--strict")
        self.assertIn(b"![Diagramm](diagram.png)", kept.stdout)
        for mode, has_alt, note in (
            ("alt", True, b"1 Bild auf Alternativtext reduziert"),
            ("omit", False, b"1 Bild entfernt"),
        ):
            with self.subTest(mode=mode):
                result = self.html(source, "--images", mode)
                self.assertIn(b"before", result.stdout)
                self.assertIn(b"after", result.stdout)
                self.assertNotIn(b"diagram.png", result.stdout)
                self.assertEqual(b"Diagramm" in result.stdout, has_alt)
                self.assertIn(note, result.stderr)
                strict = self.html(source, "--images", mode, "--strict", status=3)
                self.assertIn(b"Bildvereinfachung", strict.stderr)
        self.html(b'<img src="diagram.png" alt="Diagramm">', "--images", "omit", status=3)

    def test_invisible_html_emits_no_markdown(self):
        self.html(b"<p><strong>&nbsp;</strong></p>", status=3)


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit("Aufruf: py tests/windows/cli.py PFAD_ZUR_MD_CLIP_EXE")
    EXECUTABLE = Path(sys.argv.pop(1)).resolve()
    if not EXECUTABLE.is_file():
        sys.exit(f"CLI-Datei fehlt: {EXECUTABLE}")
    unittest.main()
