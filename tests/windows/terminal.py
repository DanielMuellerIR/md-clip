"""Terminalvorschau in einer eigenen, unsichtbaren Windows-Konsole testen."""

import ctypes
from ctypes import wintypes
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile


def test_preview(cli):
    import msvcrt

    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    write = kernel.WriteConsoleInputW
    write.argtypes = [wintypes.HANDLE, wintypes.LPVOID, wintypes.DWORD, ctypes.POINTER(wintypes.DWORD)]
    write.restype = wintypes.BOOL
    original = b"Terminaltest vorher"
    replacement = b"Terminaltest nachher"
    try:
        # Ausschließlich in den Eingabepuffer unserer eigenen Konsole schreiben.
        # Die Nutzdaten kommen separat über stdin.
        with os.fdopen(os.open("CONIN$", os.O_RDWR | os.O_BINARY), "rb", buffering=0) as console:
            handle = msvcrt.get_osfhandle(console.fileno())
            for language, answer, expected in (("de", "nein", 4), ("de", "ja", 0),
                                               ("en", "ja", 4), ("en", "yes", 0)):
                subprocess.run([cli, "--stdin", "--plain", "--replace", "--quiet"], input=original, timeout=15, check=True)
                events = b"".join(
                    struct.pack("<H2xiHHHHI", 1, pressed, 1, ord(char.upper()), 0, ord(char), 0)
                    for char in answer + "\r" for pressed in (1, 0)
                )
                count = wintypes.DWORD()
                if not write(handle, events, len(events) // 20, ctypes.byref(count)):
                    raise ctypes.WinError(ctypes.get_last_error())
                if count.value != len(events) // 20:
                    raise RuntimeError("Die Konsole hat nicht alle Tasten angenommen.")
                result = subprocess.run([cli, "--stdin", "--plain", "--replace", "--preview", "--quiet"],
                                        input=replacement, timeout=15, env=dict(os.environ, MD_CLIP_LANGUAGE=language))
                if result.returncode != expected:
                    raise RuntimeError(f"Vorschau {answer} lieferte {result.returncode} statt {expected}.")
                current = subprocess.check_output([cli, "--plain", "--quiet"], timeout=15)
                if current != (original if expected == 4 else replacement):
                    raise RuntimeError("Falscher Clipboard-Text nach Terminalvorschau.")
    finally:
        subprocess.run([cli, "--internal-stop-for-setup"], timeout=10, check=True)


if __name__ == "__main__":
    if os.name != "nt" or len(sys.argv) != 3 or sys.argv[1] not in ("--isolated", "--child"):
        sys.exit("Nur im isolierten Windows-Testkonto: python terminal.py --isolated PFAD_ZUR_CLI")
    executable = str(Path(sys.argv[2]).resolve(strict=True))
    if sys.argv[1] == "--child":
        try:
            test_preview(executable)
        except Exception as error:
            Path(os.environ["MD_CLIP_CONSOLE_TEST_LOG"]).write_text(str(error), encoding="utf-8")
            sys.exit(1)
    else:
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        with tempfile.TemporaryDirectory() as work:
            log = Path(work) / "error.txt"
            result = subprocess.run([sys.executable, __file__, "--child", executable],
                                    creationflags=subprocess.CREATE_NEW_CONSOLE, startupinfo=startup,
                                    env=dict(os.environ, MD_CLIP_CONSOLE_TEST_LOG=str(log)), timeout=90)
            if result.returncode:
                sys.exit(log.read_text(encoding="utf-8") if log.exists() else "Die Testkonsole ist fehlgeschlagen.")
        print("OK: getrennte Daten- und Terminaleingabe, Abbrechen und Übernehmen.")
