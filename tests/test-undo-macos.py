#!/usr/bin/env python3
"""Native Undo-Tests mit ausschließlich privater macOS-Zwischenablage."""
import os
import json
from pathlib import Path
import platform
import socket
import subprocess
import tempfile

if platform.system() != "Darwin":
    print("SKIP: native Undo-Tests benötigen macOS")
    raise SystemExit(0)
root = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory(prefix="md-clip-undo-tests-", dir="/private/tmp") as work:
    work = Path(work)
    helper = work / "clipboard-undo"
    driver = work / "undo-tests"
    cache = work / "module-cache"
    target = platform.machine() + "-apple-macos14.0"
    subprocess.run(["swiftc", "-O", "-target", target, "-swift-version", "6", "-warnings-as-errors",
                    "-module-cache-path", str(cache), str(root / "helpers/clipboard-undo.swift"),
                    str(root / "tests/clipboard-undo-test-main.swift"), "-o", str(helper)], check=True)
    subprocess.run(["swiftc", "-target", target, "-module-cache-path", str(cache),
                    str(root / "tests/test-undo-macos.swift"), "-o", str(driver)], check=True)
    diagnosis_directory = work / "diagnosis-only"
    diagnosis = subprocess.run([str(helper), "diagnose"], capture_output=True, timeout=10,
                               env=dict(os.environ, MD_CLIP_TEST_DIRECTORY=str(diagnosis_directory),
                                        MD_CLIP_TEST_PASTEBOARD="md-clip-doctor-private-test"))
    assert diagnosis.returncode == 0 and diagnosis.stdout.strip() in (b"ok", b"macos-session-missing"), diagnosis.stderr
    assert not diagnosis_directory.exists(), "Diagnose erzeugt keinen Dienstordner"
    print("OK: native macOS-Diagnose ohne Dienststart")
    status = subprocess.run([str(helper), "status", "unused"], capture_output=True, timeout=10,
                            env=dict(os.environ, MD_CLIP_TEST_DIRECTORY=str(diagnosis_directory)))
    assert status.returncode == 0 and json.loads(status.stdout) == {"version": 1, "undo_available": False, "pending_valid": False}, status.stderr
    assert not diagnosis_directory.exists()
    print("OK: frischer macOS-Status ohne Dienstordner")
    legacy = work / "legacy"
    legacy.mkdir(mode=0o700)
    with socket.socket(socket.AF_UNIX) as server:
        server.bind(str(legacy / "service.sock"))
        (legacy / "service.sock").chmod(0o600)
        server.listen()
        server.settimeout(5)
        for rejection in [
            {"status": 1, "message": "Der Undo-Befehl ist ungültig."},
            {"status": 1, "message": "Changed message", "reason": "unknown-command"},
        ]:
            with subprocess.Popen([str(helper), "prepare-optional"], stdout=subprocess.PIPE,
                                  env=dict(os.environ, MD_CLIP_TEST_DIRECTORY=str(legacy))) as client:
                try:
                    for command, reply in [
                        ("prepare-optional", rejection),
                        ("prepare", {"status": 0, "token": "legacy-token"}),
                    ]:
                        with server.accept()[0] as connection:
                            connection.settimeout(5)
                            with connection.makefile("rb") as stream:
                                size = int.from_bytes(stream.read(4), "big")
                                assert json.loads(stream.read(size))["command"] == command
                            data = json.dumps(reply).encode()
                            connection.sendall(len(data).to_bytes(4, "big") + data)
                    assert client.communicate(timeout=5)[0].strip() == b"legacy-token"
                    assert client.returncode == 0
                finally:
                    if client.poll() is None:
                        client.kill()
    print("OK: sicherer Rückfall bei laufendem Vorgängerdienst")
    try:
        subprocess.run([str(driver), str(helper), str(work)], check=True, timeout=180)
    finally:
        # Ein fehlgeschlagener Test darf keinen Dienst mit Nutzdaten zurücklassen.
        for service in [work / "service"]:
            environment = dict(os.environ, MD_CLIP_TEST_DIRECTORY=str(service))
            subprocess.run([str(helper), "stop"], env=environment,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=30)
