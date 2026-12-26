"""Run after the recovery drill on its disposable GitHub-hosted Compose stack."""
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile
import urllib.request

if os.getenv("GITHUB_ACTIONS") != "true" or os.getenv("RUNNER_ENVIRONMENT") != "github-hosted":
    raise SystemExit("This check requires a fresh GitHub-hosted runner")

subprocess.run(["docker", "exec", "restoreme-postgres", "psql", "-U", "restoreme_user",
                "-d", "postgres", "-c", "CREATE DATABASE production_smoke"], check=True)
with tempfile.TemporaryDirectory() as temp:
    root = Path(temp)
    for filename in ("postgres-password.txt", "postgres-connection.txt", "minio-access-key.txt", "minio-secret-key.txt"):
        shutil.copyfile(Path("secrets") / filename, root / filename)
    connection = root / "postgres-connection.txt"
    connection.write_text(connection.read_text().replace("Database=restoreme_db", "Database=production_smoke"))
    admin_password = secrets.token_hex(24)
    config = root / ".env.prod"
    values = {
        "Jwt__SigningKey": secrets.token_hex(48),
        "AgentEnrollment__EnrollmentToken": secrets.token_hex(32),
        "SecuritySeed__Users__0__Password": admin_password,
        "RESTOREME_SECRETS_DIR": str(root),
    }
    lines = []
    for line in Path(".env.prod.example").read_text().splitlines():
        key = line.partition("=")[0]
        lines.append(key + "=" + values[key] if key in values else line)
    config.write_text("\n".join(lines) + "\n")
    compose = ["docker", "compose", "--env-file", ".env", "--env-file", str(config),
               "-f", "docker-compose.yml", "-f", "docker-compose.prod.yml"]
    subprocess.run([*compose, "up", "-d", "--no-deps", "--no-build", "--wait", "--wait-timeout", "120", "backend"], check=True)
    body = json.dumps(dict(username="admin", password=admin_password)).encode()
    request = urllib.request.Request("http://localhost:8080/api/auth/login", data=body,
                                     headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=15) as response:
        assert response.status == 200
        assert any(c.startswith("access_token=") and "secure" in c.lower()
                   for c in response.headers.get_all("Set-Cookie", []))
    print("Production overlay applied migrations and authenticated the bootstrap admin.")
