"""Index official T62 player command entry points. Discovery is not runtime coverage."""
import argparse
import hashlib
import json
from pathlib import Path
import re
from zipfile import ZipFile

SOURCES = {
    "kfm720": "kfm720.cmd",
    "kfm_zss": "command.zss",
    "kfm_zaxis": "command.zss",
}
CNS_ENTRY = re.compile(r"^\s*value\s*=\s*(\d+)\s*$", re.I)
ZSS_ENTRY = re.compile(r"\bchangeState\s*\{\s*value\s*:\s*(\d+)\s*[;}]", re.I)


def entries(text, legacy):
    if not legacy:
        return [(number, int(m[1])) for number, line in enumerate(text.splitlines(), 1)
                if (m := ZSS_ENTRY.search(line.partition("#")[0]))]
    result, block = [], []
    # A sentinel flushes the final controller at EOF as well.
    for number, line in enumerate([*text.splitlines(), "["], 1):
        line = line.partition(";")[0]
        if line.lstrip().startswith("["):
            if block and block[0][1].strip().lower().startswith("[state -1"):
                is_transition = any(re.fullmatch(r"\s*type\s*=\s*changestate\s*", l, re.I) for _, l in block)
                if is_transition:
                    result.extend((i, int(m[1])) for i, l in block if (m := CNS_ENTRY.match(l)))
            block = []
        block.append((number, line))
    return result


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for arg in ("archive", "lock", "output"):
        p.add_argument("--" + arg, required=True, type=Path)
    a = p.parse_args()
    with a.archive.open("rb") as f:
        sha = hashlib.file_digest(f, "sha256").hexdigest()
    if sha != json.loads(a.lock.read_bytes())["archives"]["windows-x64"]["sha256"]:
        raise ValueError("Unexpected stock archive")
    roster = {}
    with ZipFile(a.archive) as z:
        for name, filename in SOURCES.items():
            path = f"chars/{name}/{filename}"
            blob = z.read(path)
            out = entries(blob.decode("utf-8-sig"), filename.endswith(".cmd"))
            if not out or len({state for _, state in out}) != len(out):
                raise ValueError(f"Ambiguous stock entry rows in {path}")
            roster[name] = {"source": path, "source_sha256": hashlib.sha256(blob).hexdigest(),
                            "direct_targets": [{"state": state, "line": line} for line, state in sorted(out, key=lambda x: x[1])]}
    a.output.write_text(json.dumps({"archive_sha256": sha, "scope": "static direct literal ChangeState targets only",
                                    "excludes": ["follow-up and common states", "eligibility and costs",
                                                 "alternate inputs targeting the same state", "AI and runtime coverage"],
                                    "fighters": roster}, indent=2) + "\n")


if __name__ == "__main__":
    main()
