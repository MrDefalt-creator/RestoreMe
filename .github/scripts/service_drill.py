"""Install the published agent as a real service on a disposable hosted runner."""
import json
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import shutil
import subprocess
import sys
import threading
import time
import uuid

if os.getenv("GITHUB_ACTIONS") != "true" or os.getenv("RUNNER_ENVIRONMENT") != "github-hosted":
    raise SystemExit("This drill requires a fresh GitHub-hosted runner")

windows = sys.platform == "win32"
binary = Path(os.environ["RUNNER_TEMP"]) / "service" / ("Backup.Agent.Worker.exe" if windows else "Backup.Agent.Worker")
identity = str(uuid.uuid4())
registered = 0
heartbeat = threading.Event()


class Endpoint(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path.startswith("/installers/binaries/"):
            self.send_response(200)
            self.send_header("Content-Length", str(binary.stat().st_size))
            self.end_headers()
            with binary.open("rb") as stream:
                shutil.copyfileobj(stream, self.wfile)
        elif self.path == "/missing":
            self.send_error(404)
        elif self.path.endswith("/pending"):
            self.send_response(204)
            self.end_headers()
        else:
            self.send_response(200)
            self.end_headers()
            self.wfile.write(b"[]")

    def do_POST(self):
        global registered
        if self.path == "/api/Agents/register_pending":
            registered += 1
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps(dict(pendingId=identity, agentId=identity, accessToken="test-agent")).encode())
        elif self.path == "/api/Agents/heartbeat/" + identity:
            self.send_response(200)
            self.end_headers()
            heartbeat.set()
        else:
            self.send_error(404)


def service_pid():
    cmd = (["powershell.exe", "-NoProfile", "-Command",
            "(Get-CimInstance Win32_Service -Filter \"Name='RestoreMeAgent'\").ProcessId"]
           if windows else ["systemctl", "show", "-p", "MainPID", "--value", "restoreme-agent"])
    return int(subprocess.check_output(cmd).strip())


with ThreadingHTTPServer(("127.0.0.1", 0), Endpoint) as api:
    threading.Thread(target=api.serve_forever, daemon=True).start()
    url = f"http://127.0.0.1:{api.server_port}"
    if windows:
        command = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "installers/install-agent.ps1"]
        install = command + ["-Server", url, "-Token", "test-enrollment"]
        missing = install + ["-BinaryUrl", url + "/missing"]
        uninstall = command + ["-Uninstall"]
    else:
        command = ["sudo", "bash", "installers/install-agent.sh"]
        install = command + ["--server", url, "--token", "test-enrollment"]
        missing = install + ["--binary-url", url + "/missing"]
        uninstall = command + ["--uninstall"]

    for attempt in range(3):
        heartbeat.clear()
        subprocess.run(install, check=True, timeout=90)
        assert heartbeat.wait(45), "Service did not contact the test backend"
        assert registered == 1, "An update or normal uninstall lost the enrolled identity"
        pid = service_pid()
        assert pid > 0, "Agent stopped"
        if attempt == 0:
            first_pid = pid
            assert subprocess.run(missing, capture_output=True, timeout=45).returncode != 0
            assert service_pid() == pid, "Failed download interrupted the existing agent"
        elif attempt == 1:
            assert pid != first_pid, "Update did not load the newly installed binary"
            subprocess.run(uninstall, check=True, timeout=60)
            time.sleep(2)
    subprocess.run(uninstall, check=True, timeout=60)
    api.shutdown()
    print("Install, failed download, update, uninstall and reinstall preserved the same identity.")
