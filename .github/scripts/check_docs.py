"""Validate tracked documentation paths on a case-sensitive GitHub checkout."""
import posixpath
import re
import subprocess
from pathlib import Path
from urllib.parse import unquote, urlsplit

files = set(subprocess.check_output(["git", "ls-files", "-z"]).decode().split("\0")) - {""}
directories = {p.as_posix() for f in files for p in Path(f).parents}
errors = []
count = 0
docs = {f for f in files if f.endswith(".md")}
for name in sorted(docs):
    source = Path(name).read_text(encoding="utf-8-sig")
    for line, text in enumerate(source.splitlines(), 1):
        for href in re.findall(r"\]\(<?([^<>\s)]+)>?(?:\s+\"[^\"]*\")?\)", text):
            parsed = urlsplit(href)
            if parsed.scheme or parsed.netloc or not parsed.path:
                continue
            target = posixpath.normpath(posixpath.join(posixpath.dirname(name), unquote(parsed.path)))
            count += 1
            if target not in files and target not in directories:
                errors.append(f"{name}:{line} points to missing {target}")

for root in (Path("."), Path("docker-compose"), Path("Frontend-2.0")):
    for current, other in (("README.md", "README.ru.md"), ("README.ru.md", "README.md")):
        name = (root / current).as_posix()
        if name not in docs or f"]({other})" not in (root / current).read_text(encoding="utf-8"):
            errors.append(f"{name} needs a language link to {other}")
if errors:
    raise SystemExit("\n".join(errors))
print(f"Checked {count} local references in {len(docs)} documents and all six language links.")
