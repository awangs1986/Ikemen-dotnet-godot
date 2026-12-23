#!/usr/bin/env python3
"""Capture real Linux openat calls while Ikemen selects, loads and compiles Reference Walker."""

import argparse
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import tempfile
import time

from package_cases import CASES, CHAR, DEF, prepare
from reference import ROOT, REVISION, read_json, sha256, write_json


def capture(build, binary, case, strace):
    with tempfile.TemporaryDirectory(prefix="ikemen-package-") as temporary:
        work = Path(temporary)
        game = work / "game"
        for name in ("data", "external", "font"):
            shutil.copytree(build / name, game / name)
        shutil.copytree(ROOT / "fixture", game, dirs_exist_ok=True)
        prepare(game, case)
        paths = {p.relative_to(game).as_posix() for p in (game / CHAR).rglob("*") if p.is_file()}
        paths.update(p.relative_to(game).as_posix() for p in (game / "reference").glob("extra.*"))
        paths.update(("reference/backup.cns.zss", "Case.CnS", "data/walker.air", "walker.air"))
        trace = work / "ticks.json"
        stderr = work / "stderr"
        env = dict(os.environ, IKEMEN_REFERENCE_INPUT=str(ROOT / "cases/walk.json"),
                   IKEMEN_REFERENCE_OUTPUT=str(trace), SDL_AUDIODRIVER="dummy")
        expected_error = case in ("missing-air", "preload-data-only")
        with stderr.open("w") as log:
            process = subprocess.Popen([strace, "-ff", "-qq", "-ttt", "-s", "4096", "-e", "trace=openat",
                                        "-o", str(work / "open"), str(binary), "-config", "reference/config.ini"],
                                       cwd=game, env=env, stdout=subprocess.DEVNULL, stderr=log,
                                       start_new_session=True)
            try:
                deadline = time.monotonic() + 45
                while process.poll() is None:
                    # The engine waits for the crash dialog. The logged Go error is the observation.
                    if expected_error and "goroutine" in stderr.read_text(errors="replace"):
                        break
                    if time.monotonic() > deadline:
                        raise RuntimeError(f"{case}: engine timed out")
                    time.sleep(0.1)
            finally:
                if process.poll() is None:
                    os.killpg(process.pid, signal.SIGTERM)
                process.wait(timeout=5)

        diagnostic = re.search(r"(?m)^Panic: (.+?)(?:\n\n|\ngoroutine)", stderr.read_text(errors="replace"), re.S)
        if expected_error:
            if not diagnostic or trace.exists():
                raise RuntimeError(f"{case}: absent upstream error or unexpected match")
            return {"error": diagnostic.group(1).strip(), "definitionSha256": sha256(game / DEF)}
        if process.returncode != 0 or not trace.is_file():
            raise RuntimeError(f"{case}: no completed match\n{stderr.read_text(errors='replace')[-3000:]}")
        reads = []
        for log in work.glob("open.*"):
            for line in log.read_text().splitlines():
                match = re.match(r'^(\d+\.\d+) openat\(AT_FDCWD, "([^"]*)", O_RDONLY\|O_CLOEXEC\)\s+= \d+', line)
                if match and match[2] in paths:
                    reads.append((match[1], match[2]))
        reads = [path for _, path in sorted(reads)]
        definition = DEF.as_posix()
        starts = [i for i in range(len(reads) - 1) if reads[i:i + 2] == [definition, definition]]
        if len(starts) != 2 or reads[0] != definition:
            raise RuntimeError(f"{case}: cannot identify selection and both fighter loads: {reads}")
        frames = read_json(trace)["frames"]
        player = frames[7]["players"][0]
        return {
            "definitionSha256": sha256(game / DEF),
            "selection": reads[1:starts[0]],
            "firstFighter": [p for p in reads[starts[0]:starts[1]] if p != definition],
            "matchFrames": len(frames),
            "player1AtFrame7": {"state": player["state"], "x": player["position"][0]},
        }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", required=True, type=Path)
    parser.add_argument("--strace", default="strace")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    build = args.build.resolve()
    metadata = read_json(build / "build.json")
    binary = build / metadata["binary"]
    if metadata["upstream_commit"] != REVISION or sha256(binary) != metadata["binary_sha256"]:
        parser.error("pinned build or binary digest mismatch")
    evidence = {key: metadata[key] for key in ("upstream_commit", "source_sha256", "binary_sha256", "go")}
    evidence["inputSha256"] = sha256(ROOT / "cases/walk.json")
    evidence["cases"] = {case: capture(build, binary, case, args.strace) for case in CASES}
    write_json(args.output, evidence)
