"""Run on macOS against an isolated Debug build, without contacting providers."""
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
    proc = subprocess.Popen(["dotnet", binary, "daemon"], env=dict(os.environ, TIDE_DATA_DIR=directory))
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
                response = urlopen(req, timeout=8)
            except HTTPError as error:
                response = error
            with response:
                assert response.status == status, (path, response.status)
                return json.load(response)

        native = (root / "api-token").read_text()
        for path in ["/", "/app.js", "/auth.js", "/style.css", "/auth/return/google", "/auth/return/microsoft"]:
            with urlopen(origin + path) as response:
                text = response.read().decode()
                assert text and native not in text and "__TOKEN__" not in text
        call("/search", status=401)
        call("/control/resume", {}, status=401)
        call("/auth/setup", {"code": "wrong"}, status=401)
        code = {"code": (root / "setup-code.txt").read_text()}
        session = call("/auth/setup", code)["session"]
        assert (root / "setup-code.txt").read_text() == code["code"]
        again = call("/auth/setup", code)["session"]
        assert again != session
        call("/auth/logout", {}, again)
        assert call("/health", key=session)["status"] == "ok"
        for provider, host, client in [("google", "accounts.google.com", "test.apps.googleusercontent.com"),
                                       ("microsoft", "login.microsoftonline.com", "11111111-1111-1111-1111-111111111111")]:
            config = dict(provider=provider, clientId=client, secret="example")
            call("/auth/start", config, status=401)
            result = call("/auth/start", config, session)
            url = urlsplit(result["url"])
            query = parse_qs(url.query)
            assert url.hostname == host and query["code_challenge_method"] == ["S256"]
            assert query["redirect_uri"] == [origin + "/auth/return/" + provider]
            call("/auth/finish", dict(state=query["state"][0], proof="wrong", provider=provider, code="x"), session, 401)
        call("/auth/logout", {}, session)
        call("/health", key=session, status=401)
        call("/control/stop", {}, native)
        assert proc.wait(timeout=5) == 0
        print("Authentication smoke test passed")
    finally:
        if proc.poll() is None:
            proc.terminate()
            proc.wait()
