"""Play the recorded round fixtures through the pure C# CLI and the Godot game's standard entry."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from cases import FIGHTER, HERE, REFERENCE, ROOT, ROBOT, ROBOT_STAGE, STAGE, prepare


def originals(path):
    matches = {}
    for line in path.read_text().splitlines():
        row = json.loads(line)
        if "case" in row:
            current = {**row, "battle": [], "rounds": []}
            matches[row["case"]] = current
        else:
            current["battle"].append(row["battle"])
            current["rounds"].append(row["round"])
    return matches


def run(args, log):
    with log.open("w") as out:
        child = subprocess.run(args, cwd=ROOT, stdout=out, stderr=subprocess.STDOUT, timeout=150)
    text = log.read_text(errors="replace")
    if child.returncode or any(line.startswith("ERROR:") for line in text.splitlines()):
        raise RuntimeError(f"{log.name}: exit {child.returncode}\n{text[-2400:]}")


def check_rounds(expected, path):
    actual = json.loads(path.read_bytes())
    if len(actual) != len(expected):
        raise ValueError(f"{path}: {len(actual)} round snapshots, expected {len(expected)}")
    for frame, (left, right) in enumerate(zip(expected, actual)):
        if left != right:
            difference = {key: (left[key], right.get(key)) for key in left if left[key] != right.get(key)}
            raise ValueError(f"{path}: round frame {frame}: {difference}")


def isolated_keyboard(out, dotnet, godot):
    evidence = out / "base-only"
    evidence.mkdir()
    with tempfile.TemporaryDirectory(prefix="sprite-duel-consumer-") as name:
        checkout = Path(name)
        for part in ("src/Ikemen.Core", "src/Ikemen.Godot", "samples/SpriteDuel", "samples/Shared/SpriteDuel"):
            shutil.copytree(ROOT / part, checkout / part, ignore=shutil.ignore_patterns("bin", "obj", ".godot", "__pycache__"))
        sample = checkout / "samples/SpriteDuel"
        run([dotnet, "build", str(sample / "SpriteDuel.csproj")], evidence / "build.log")
        host = [godot, "--headless", "--path", str(sample)]
        run(host + ["--editor", "--import"], evidence / "import.log")
        run(host + ["--fixed-fps", "120", "--", "--input", str(out / "keyboard/input.json"), "--trace", str(evidence / "trace.json"),
                    "--rounds", str(evidence / "rounds.json")], evidence / "match.log")
        for check, source in (("trace.json","core.json"), ("rounds.json","core-rounds.json")):
            if (evidence / check).read_bytes() != (out / "keyboard" / source).read_bytes():
                raise ValueError("The independently assembled 2D game changed the full match.")
        if (checkout / "extensions").exists() or any(checkout.rglob("*.glb")) or any(checkout.rglob("Ikemen.Skeletal3D.dll")):
            raise ValueError("Unexpected 3D asset or package in the isolated 2D game.")
        (evidence / "result.json").write_text(json.dumps({"frames":len(json.loads((evidence / "rounds.json").read_bytes())),
            "extensions":False,"glb":False,"skeletal_assembly":False,
            "trace_sha256":hashlib.sha256((evidence / "trace.json").read_bytes()).hexdigest()}, indent=2) + "\n")


def verify(path, out, dotnet, godot):
    out.mkdir(parents=True, exist_ok=True)
    matches = originals(path)
    sample = ROOT / "samples/SpriteDuel"
    run([dotnet, "build", str(ROOT / "tools/MatchTrace"), "-c", "Release"], out / "core-build.log")
    run([dotnet, "build", str(sample / "SpriteDuel.csproj")], out / "godot-build.log")
    engine = [godot, "--headless", "--path", str(sample)]
    run(engine + ["--editor", "--import"], out / "import.log")
    compiler = [dotnet, str(ROOT / "tools/MatchTrace/bin/Release/net8.0/MatchTrace.dll")]
    results = {}
    for name, expected in matches.items():
        folder = out / name
        folder.mkdir()
        game, tape = folder / "game", folder / "input.json"
        inputs, limit = prepare(game, name)
        assert expected["tape"] == inputs and expected["round_ticks"] == limit
        hashes = {p.relative_to(game).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest() for p in game.rglob("*") if p.is_file()}
        if hashes != expected["provenance"]["fixture_files"]:
            raise ValueError(f"{name}: reconstructed character or stage source differs from the pinned Go run")
        tape.write_text(json.dumps(inputs) + "\n")
        if name == "robot":
            with ZipFile(sample / "content/duel.zip") as archive:
                files = {p.relative_to(game).as_posix(): p for p in game.rglob("*") if p.is_file()}
                if set(files) != set(archive.namelist()) or any(files[n].read_bytes() != archive.read(n) for n in files):
                    raise ValueError("The default game's embedded package differs from the independent fixture.")
        go = folder / "original.json"
        go.write_text(json.dumps({"schema": 1, "seed": inputs["seed"], "frames": expected["battle"]}))
        fighter, stage = (ROBOT, ROBOT_STAGE) if name in ("robot", "keyboard") else (FIGHTER, STAGE)
        common = ["--p1", fighter, "--p2", fighter, "--stage", stage, "--fight", "reference/fight.def",
                  "--config", "reference/config.ini", "--input", str(tape), "--wins", "2"]
        if limit is not None:
            common += ["--round-ticks", str(limit)]
        hosts = [("core", compiler, "--output", ["--root", str(game)])]
        hosts += [(f"godot-{fps}", engine + ["--fixed-fps", str(fps), "--"], "--trace",
                   [] if name in ("robot", "keyboard") else ["--root", str(game)]) for fps in (30, 120)]
        for label, host, flag, root_args in hosts:
            battle = folder / (label + ".json")
            rounds = folder / (label + "-rounds.json")
            run(host + root_args + common + [flag, str(battle), "--rounds", str(rounds)], folder / (label + ".log"))
            run([sys.executable, str(REFERENCE / "reference.py"), "compare", str(go), str(battle)], folder / (label + "-compare.json"))
            check_rounds(expected["rounds"], rounds)
            if battle.read_bytes() != (folder / "core.json").read_bytes() or rounds.read_bytes() != (folder / "core-rounds.json").read_bytes():
                raise ValueError(f"{name}: changing host or rendering frequency changed a combat or round snapshot")
        results[name] = {"frames": len(inputs["inputs"]), "battle_sha256": hashlib.sha256((folder / "core.json").read_bytes()).hexdigest(),
                         "rounds_sha256": hashlib.sha256((folder / "core-rounds.json").read_bytes()).hexdigest()}
    (out / "comparison.json").write_text(json.dumps(results, indent=2) + "\n")
    isolated_keyboard(out, dotnet, godot)
    print("PASS original battle and round fields in pure C# and Godot at 30/120 FPS:", {k:v["frames"] for k,v in results.items()})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--original", type=Path, default=HERE / "original.jsonl")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--dotnet", default=os.environ.get("DOTNET", "dotnet"))
    parser.add_argument("--godot", default=os.environ.get("GODOT_MONO", "godot"))
    args = parser.parse_args()
    verify(args.original, args.output.resolve(), args.dotnet, args.godot)
