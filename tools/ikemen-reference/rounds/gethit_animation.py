"""Observe GetHitVar(animtype) on a normal two-player sweep without taking a snapshot."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import FIGHTER, HERE, REFERENCE, STAGE, prepare

ATTACKS = {"default": "", "air-up-inherited": "air.animtype = Up\n",
           "explicit-fall": "air.animtype = Up\nfall.animtype = Hard\n"}


def games(root, name):
    game, source = root / "game", root / "input.json"
    tape, _ = prepare(game, "fall")
    cns = game / "chars/hit-confirm/round.cns"
    cns.write_text(cns.read_text().replace("ground.type = Trip", ATTACKS[name] + "ground.type = Trip"))
    tape["inputs"] = tape["inputs"][:18]
    source.write_bytes((json.dumps(tape) + "\n").encode())
    return game, source


def hashes(root):
    return {p.relative_to(root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(root.rglob("*")) if p.is_file()}


def capture(build, output):
    records = {}
    for name in ATTACKS:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            game, tape = games(root, name)
            trace = root / "trace.json"
            run = subprocess.run([sys.executable, REFERENCE / "reference.py", "record", "--build", build, "--fixture", game,
                                  "--input", tape, "--output", trace], check=True, text=True, capture_output=True, timeout=60)
            rows = [json.loads(line.partition(" ")[2]) for line in run.stdout.splitlines() if line.startswith("HIT18_PLAYER ")]
            ordinary = json.loads(trace.read_bytes())
            by_tick = {r["tick"]: r["hit_anim"] for r in rows if r["slot"] == 2}
            records[name] = {"input_sha256": hashlib.sha256(tape.read_bytes()).hexdigest(),
                             "assets": hashes(game), "frames": [[f["frame"],f["players"][1]["state"],by_tick[f["tick"]]]
                                                                 for f in ordinary["frames"]]}
    output.write_text(json.dumps({"build":json.loads((build / "build.json").read_bytes()),"cases":records},indent=2)+"\n")


def verify(dotnet, assembly, original):
    records = json.loads(original.read_bytes())["cases"]
    for name in ATTACKS:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            game, tape = games(root, name)
            reference = records[name]
            if hashes(game) != reference["assets"] or hashlib.sha256(tape.read_bytes()).hexdigest() != reference["input_sha256"]:
                raise ValueError(f"{name}: different upstream and port resources or input")
            details = root / "details.json"
            subprocess.run([dotnet, assembly, "--root", game, "--p1", FIGHTER, "--p2", FIGHTER, "--stage", STAGE,
                            "--fight", "reference/fight.def", "--config", "reference/config.ini", "--wins","2",
                            "--input",tape,"--output",root/"trace.json","--details",details], check=True, timeout=45)
            result = [[f["frame"], f["player2"]["state"], f["player2"]["hit"]["hit_animation_type"]]
                      for f in json.loads(details.read_bytes())]
            for expected, actual in zip(reference["frames"],result,strict=True):
                if actual!=expected: raise AssertionError(f"{name} frame {expected[0]}: Go {expected}, port {actual}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path)
    parser.add_argument("--output", type=Path, default=HERE / "gethit-animation.json")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", type=Path)
    args = parser.parse_args()
    if args.build is not None: capture(args.build.resolve(),args.output)
    elif args.assembly is not None: verify(args.dotnet,args.assembly.resolve(),args.output)
    else: parser.error("Use --build for a native observation or --assembly to check an ordinary match.")
