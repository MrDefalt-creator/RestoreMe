"""Exercise only the throw-away deployment created by the Recovery drill workflow."""
import hashlib
import http.cookiejar
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

if os.getenv("GITHUB_ACTIONS") != "true" or os.getenv("RUNNER_ENVIRONMENT") != "github-hosted":
    raise SystemExit("This drill requires a fresh GitHub-hosted runner")

client = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
base = "http://localhost:8080/api/"


def api(route, body=None):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(base + route, data=data, headers={"Content-Type": "application/json"})
    try:
        with client.open(req, timeout=30) as response:
            return json.loads(response.read() or b"null")
    except urllib.error.HTTPError as error:
        raise RuntimeError(f"{route} failed with HTTP {error.code}") from None


def wait_for(label, check):
    for _ in range(120):
        result = check()
        if result:
            return result
        time.sleep(1)
    raise RuntimeError("Timed out waiting for " + label)


def sql(engine, statement, database=None):
    if engine == "postgres":
        command = ["docker", "exec", "-i", "restoreme-postgres", "psql", "-XAt",
                   "-v", "ON_ERROR_STOP=1", "-U", "restoreme_user", "-d", database or "postgres"]
    else:
        command = ["docker", "exec", "-i", "-e", "MYSQL_PWD", "drill-mysql", "mysql", "-N", "-B", "-uroot"]
        if database:
            command.append(database)
    return subprocess.check_output(command, input=statement, text=True).strip()


def restore(artifact, target=None, dry=False, expect="completed"):
    source = api(f"restore/v2/destination/{artifact}")["source"]
    job = api("restore/v2", dict(artifactId=artifact, targetName=target, expectedSource=source,
                                dryRun=dry, force=False))["restoreJobId"]

    def terminal():
        status = api(f"restore/{job}/status")["status"]
        return status if status in ("completed", "failed") else None

    result = wait_for("restore", terminal)
    assert result == expect, f"Expected {expect}, got {result}"
    print(f"Restore {job}: dry={dry}, status={result}")


def prepared(root):
    # Match each database's client version to its server. These wrappers run only
    # inside this job. No passwords are written to scripts or command arguments.
    for exe, container, var in [
        ("pg_dump", "restoreme-postgres", "PGPASSWORD"), ("psql", "restoreme-postgres", "PGPASSWORD"),
        ("mysqldump", "drill-mysql", "MYSQL_PWD"), ("mysql", "drill-mysql", "MYSQL_PWD"),
    ]:
        wrapper = root / exe
        wrapper.write_text(f'#!/bin/sh\nexec docker exec -i -e {var} {container} {exe} "$@"\n')
        wrapper.chmod(0o700)
    os.environ["MYSQL_PWD"] = os.environ["MYSQL_ROOT_PASSWORD"]
    wait_for("MySQL", lambda: subprocess.run(
        ["docker", "exec", "-e", "MYSQL_PWD", "drill-mysql", "mysql", "-h127.0.0.1", "-uroot", "-e", "SELECT 1"],
        capture_output=True).returncode == 0)
    for engine in ("postgres", "mysql"):
        sql(engine, "CREATE DATABASE drill_source;")
        sql(engine, "CREATE DATABASE drill_target;")
        sql(engine, "CREATE TABLE samples (id int primary key); INSERT INTO samples VALUES (42);", "drill_source")


def run(root, agent):
    def registered():
        if agent.poll() is not None:
            raise RuntimeError("Agent exited before enrollment")
        return api("agents")

    host = wait_for("registration", registered)[0]["id"]
    print("Agent registered")
    site = root / "site"
    site.mkdir()
    (site / "index.txt").write_text("saved")
    (root / "neighbor").write_text("keep")
    sample = root / "large.bin"
    with sample.open("wb") as stream:
        for _ in range(128):
            stream.write(os.urandom(1024 * 1024))
    with sample.open("rb") as stream:
        checksum = hashlib.file_digest(stream, "sha256").hexdigest()

    def backup(name, kind, path=None, settings=None):
        before = {item["id"] for item in api("backupartifacts")}
        api(f"policies/create_policy/{host}", dict(name=name, type=kind, sourcePath=path,
            databaseSettings=settings, interval=86400, compressDumps=True))
        def next_artifact():
            return next((a for a in api("backupartifacts") if a["id"] not in before), None)
        saved = wait_for(name, next_artifact)
        assert saved["integrityStatus"].lower() == "verified"
        print(f"{name} stored and verified ({saved['size']} bytes)")
        return saved["id"]

    folder = backup("Directory", "filesystem", str(site))
    (site / "index.txt").write_text("current")
    restore(folder, dry=True)
    assert (site / "index.txt").read_text() == "current"
    assert not list(root.glob("site.pre-restore-*"))
    restore(folder)
    assert (site / "index.txt").read_text() == "saved"
    assert (root / "neighbor").read_text() == "keep"
    assert next(root.glob("site.pre-restore-*/index.txt")).read_text() == "current"
    large = backup("Large file", "filesystem", str(sample))
    restore(large, "restored.bin")
    with (root / "restored.bin").open("rb") as stream:
        assert hashlib.file_digest(stream, "sha256").hexdigest() == checksum

    for engine, port, user, password in [
        ("postgres", 5432, "restoreme_user", Path("docker-compose/secrets/postgres-password.txt").read_text().strip()),
        ("mysql", 3306, "root", os.environ["MYSQL_ROOT_PASSWORD"]),
    ]:
        db = dict(engine=engine, authMode="credentials", host="127.0.0.1", port=port,
                  username=user, password=password, databaseName="drill_source")
        artifact = backup(engine, engine, settings=db)
        restore(artifact, "drill_target")
        assert sql(engine, "SELECT id FROM samples;", "drill_target") == "42"
        if engine == "postgres":
            # The second CREATE TABLE must fail, including when psql reads stdin.
            restore(artifact, "drill_target", expect="failed")
    print("All recoveries verified")


with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    prepared(root)
    dev = json.loads(Path("Backup/Backup.Server.Api/appsettings.Development.json").read_text(encoding="utf-8-sig"))
    admin = dev["SecuritySeed"]["Users"][0]
    api("auth/login", {"username": admin["Username"], "password": admin["Password"]})
    token = api("agents/install-tokens", {"preApprovedName": "drill"})["token"]
    env = dict(os.environ, RESTOREME_ENROLLMENT_TOKEN=token, RESTOREME_STATE_DIR=str(root / "state"),
               RESTOREME_SERVER="http://localhost:8080", Agent__PolicySyncIntervalSeconds="2",
               Agent__HeartbeatIntervalSeconds="10", PATH=str(root) + os.pathsep + os.environ["PATH"])
    binary = Path(os.environ["RUNNER_TEMP"]) / "agent" / "Backup.Agent.Worker"
    with subprocess.Popen([binary], env=env, cwd=binary.parent,
                          stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT) as agent:
        try:
            run(root, agent)
        finally:
            agent.terminate()
            try:
                agent.wait(timeout=10)
            except subprocess.TimeoutExpired:
                agent.kill()
