#!/usr/bin/env python3
"""Replay startup motif selection against archived Linux Go observations."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile


HERE = Path(__file__).resolve().parent
REFERENCE_FILES = {
    "loose": ("linux-motif-comparison.json", "ade0ebdbb83bb64127585a418c2c785415b362074eba21f3e040681e85cf5878",
              ("none", "r", "rubric", "both")),
    "archive": ("linux-archived-motif-comparison.json", "cbd0596a07396e84f60cb294e8ffe1f3b4fb08a2654b6449e94a89081ed78e39",
                ("configured", "explicit", "rubric-folder", "override", "missing-entry")),
}
FIELDS = ("path", "name", "motif_sha256")


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def setup(root, kind):
    shutil.copytree(HERE / "fixture", root)
    if kind != "archive":
        return
    # These exact DEF bytes also appear in the archived observation digests.
    config = root / "probe37/config.ini"
    raw = config.read_bytes()
    old = b"Motif = data/port37-base/system.def"
    if raw.count(old) != 1:
        raise ValueError("The tracked fixture no longer contains the original motif assignment")
    config.write_bytes(raw.replace(old, b"Motif = data/themes.zip/scenes/system.def"))
    archived = b'[Info]\r\nname = "Archived title"\r\nname = Repeated title\r\n'
    for path, member, data in (
        ("data/themes.zip", "Scenes/System.Def", archived),
        ("themes.zip", "Scenes/System.Def", b"[Info]\nname = Root archive\n"),
        ("data/collection.zip", "System.Def", archived),
    ):
        with zipfile.ZipFile(root / path, "x") as archive:
            archive.writestr(member, data)
    (root / "system.def").write_bytes(b"[Info]\nname = Loose fallback\n")


def reference_material(root, logical_path):
    if ".zip/" in logical_path:
        filename, member = logical_path.split(".zip/", 1)
        with zipfile.ZipFile(root / (filename + ".zip")) as archive:
            names = [n for n in archive.namelist() if n.casefold() == member.casefold()]
            if len(names) != 1:
                raise ValueError(f"Expected one fixture member for {logical_path}")
            return archive.read(names[0])
    return (root / logical_path).read_bytes()


def run(dotnet, probe, out):
    core = probe.with_name("Ikemen.Core.dll")
    report = {"reference_mode": "archived-go-observations-not-rerun",
              "candidate": {"probe_sha256": digest(probe), "core_sha256": digest(core)}, "cases": []}
    for kind, (file, expected_digest, ids) in REFERENCE_FILES.items():
        frozen = HERE / "evidence" / file
        if digest(frozen) != expected_digest:
            raise ValueError(f"Frozen reference digest mismatch: {file}")
        cases = json.loads(frozen.read_bytes())["cases"]
        if tuple(case.get("id", case.get("case")) for case in cases) != ids:
            raise ValueError(f"Unexpected fixed scenario roster: {file}")
        for case, case_id in zip(cases, ids, strict=True):
            archived = case["upstream"]
            with tempfile.TemporaryDirectory(prefix="startup-fixture-", dir=out) as temp:
                root = Path(temp) / "content"
                setup(root, kind)
                expected_bytes = reference_material(root, archived["path"])
                if hashlib.sha256(expected_bytes).hexdigest() != archived["motif_sha256"]:
                    raise ValueError(f"Fixture bytes differ from frozen selection: {kind}/{case_id}")
                config_sha = digest(root / "probe37/config.ini")
                result = subprocess.run([dotnet, str(probe), str(root), *case["arguments"]],
                                        cwd=temp, capture_output=True, timeout=15, check=False)
                stem = out / f"{kind}-{case_id}"
                stem.with_suffix(".json").write_bytes(result.stdout)
                stem.with_suffix(".stderr").write_bytes(result.stderr)
                try:
                    candidate = json.loads(result.stdout)
                except ValueError:
                    candidate = {}
                if not isinstance(candidate, dict):
                    candidate = {}
                verdict = (result.returncode == 0 and candidate.get("platform") == "linux"
                           and candidate.get("process_architecture") == "x64"
                           and all(candidate.get(field) == archived[field] for field in FIELDS))
                report["cases"].append({"id": f"{kind}/{case_id}", "args": case["arguments"],
                                        "config_sha256": config_sha, "reference_sha256": expected_digest,
                                        "exit": result.returncode, "expected": archived,
                                        "observed": {field: candidate.get(field) for field in FIELDS},
                                        "pass": verdict})
    (out / "receipt.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    return 0 if all(case["pass"] for case in report["cases"]) else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", required=True)
    parser.add_argument("--probe", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    try:
        args.out.mkdir(parents=True)
        return run(args.dotnet, args.probe.resolve(strict=True), args.out.resolve())
    except (OSError, ValueError, subprocess.TimeoutExpired) as error:
        parser.exit(2, f"{error}\n")


if __name__ == "__main__":
    raise SystemExit(main())
