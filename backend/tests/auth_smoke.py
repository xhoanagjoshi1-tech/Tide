"""Run on macOS against an isolated Debug build, without contacting the portal."""
import json
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import parse_qs, urlsplit
from urllib.request import Request, urlopen

if sys.platform != "darwin":
    raise SystemExit("This test uses the macOS TIDE_DATA_DIR override.")

binary = Path(__file__).resolve().parents[1] / "bin/Debug/net10.0/Tide.dll"
with tempfile.TemporaryDirectory() as directory:
    root = Path(directory)
    portal = "http://localhost:9"
    proc = subprocess.Popen(["dotnet", binary, "daemon"], env=dict(os.environ, TIDE_DATA_DIR=directory, TIDE_PORTAL=portal))
    try:
        for _ in range(120):
            if (root / "effective-port").exists():
                break
            time.sleep(.1)
        origin = "http://127.0.0.1:" + (root / "effective-port").read_text()

        def call(path, body=None, key="", status=200):
            data = None if body is None else json.dumps(body).encode()
            req = Request(origin + path, data, {"Origin": origin, "Content-Type": "application/json",
                                                "Authorization": "Bearer " + key})
            try:
                response = urlopen(req, timeout=20)
            except HTTPError as error:
                response = error
            with response:
                assert response.status == status, (path, response.status)
                return json.load(response)

        native = (root / "api-token").read_text()
        for path in ["/", "/app.js", "/auth.js", "/style.css", "/auth/return/tide"]:
            with urlopen(origin + path) as response:
                text = response.read().decode()
                assert text and native not in text
        call("/search", status=401)
        call("/control/resume", {}, status=401)
        call("/ticket", {}, status=401)
        ticket = call("/ticket", {}, native)["ticket"]
        session = call("/auth/open", {"ticket": ticket})["session"]
        call("/auth/open", {"ticket": ticket}, status=401)
        call("/health", key=session, status=401)  # Not signed in yet.
        url = urlsplit(call("/auth/start", {"isNew": False}, session)["url"])
        query = parse_qs(url.query)
        assert portal.endswith(url.netloc) and url.path == "/Connect" and len(query["challenge"][0]) == 43
        call("/auth/finish", {"state": "wrong", "code": "x"}, session, 401)
        call("/auth/finish", {"state": query["state"][0], "code": "x"}, session, 502)
        call("/control/stop", {}, native)
        assert proc.wait(timeout=5) == 0
        print("Authentication smoke test passed")
    finally:
        if proc.poll() is None:
            proc.terminate()
            proc.wait()
