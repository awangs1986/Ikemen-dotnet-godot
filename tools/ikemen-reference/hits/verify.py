"""Run a built MatchTrace assembly against the pinned original and retain the actual frames."""
import argparse
import hashlib
import json
from pathlib import Path
import platform
from struct import pack
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent


def read(path):
    return json.loads(path.read_bytes(), parse_int=lambda t: -0.0 if t == "-0" else int(t))


def observed(row, detail):
    def boxes(rects):
        return [[r[k] for k in ("left", "top", "right", "bottom")] for r in rects]

    players = []
    for slot in (1, 2):
        m = detail[f"player{slot}"]["hit"]
        players.append({
            "slot": slot, "hit": m["move_hit"], "contact": m["move_contact"], "guarded": m["move_guarded"],
            "hit_count": m["hit_count"], "target_slot": m["target_slot"], "power": m["power"],
            "red_life": m["red_life"], "dizzy_points": m["dizzy_points"], "guard_points": m["guard_points"],
            "shake": m["shake"], "slide": m["slide"], "hit_time": m["hit_time"], "hit_anim": m["hit_animation_type"],
            "pending_damage": m["pending_damage"], "hit_velocity": [m["hit_velocity"][axis] for axis in ("x", "y", "z")],
            "attack": boxes(m["attack"]), "hurt": boxes(m["hurt"])
        })
    contacts = [{"attacker": e["attacker"], "target": e["target"], "attack": boxes(e["attack"]), "hurt": boxes(e["hurt"])}
                for e in detail["contacts"]]
    return {**row, "hit_memory": players, "contacts": contacts}


def compare(expected, actual, path="frame", floating=False):
    if isinstance(expected, dict) and isinstance(actual, dict):
        if expected.keys() != actual.keys():
            raise ValueError(f"{path}: different fields {expected.keys() ^ actual.keys()}")
        for key in expected:
            compare(expected[key], actual[key], f"{path}.{key}", key in {"position", "facing", "attack", "hurt", "hit_velocity"})
    elif isinstance(expected, list) and isinstance(actual, list):
        if len(expected) != len(actual):
            raise ValueError(f"{path}: expected {len(expected)} entries, received {len(actual)}")
        for i, (before, after) in enumerate(zip(expected, actual)):
            compare(before, after, f"{path}[{i}]", floating)
    elif floating:
        if pack(">f", expected) != pack(">f", actual):
            raise ValueError(f"{path}: original {expected!r}, port {actual!r} (binary32)")
    elif type(expected) is not type(actual) or expected != actual:
        raise ValueError(f"{path}: original {expected!r}, port {actual!r}")


def verify(dotnet, assembly, output, godot=None):
    from cases import CASES, FIGHTER, prepare
    source = HERE / "original.json"
    original = read(source)
    sample = HERE.parents[2] / "samples/WalkingMatch"
    output.mkdir(parents=True, exist_ok=True)
    tracefile = output / "csharp.jsonl"
    matrix = []
    with tempfile.TemporaryDirectory() as work:
        base = Path(work)
        with tracefile.open("x", encoding="utf-8", newline="\n") as result:
            for name in CASES:
                game = base / name
                tape = base / "input.json"
                trace, detail = base / "trace.json", base / "detail.json"
                tape.write_bytes((json.dumps(prepare(game, name)) + "\n").encode())
                fixture_hashes = {p.relative_to(game).as_posix(): digest(p) for p in game.rglob("*") if p.is_file()}
                provenance = original[name]["provenance"]
                if digest(tape) != provenance["input_sha256"] or fixture_hashes != provenance["fixture_files"]:
                    raise ValueError(f"{name}: game files or input differ from the original capture")
                p2 = "chars/second/reference-walker.def" if name == "priority" else FIGHTER
                args = ["--root", game, "--config", "reference/config.ini", "--p1", FIGHTER, "--p2", p2,
                        "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def", "--input", tape]
                subprocess.run([dotnet, assembly, *args, "--output", trace,
                                "--details", detail], check=True, timeout=45)
                rows = [observed(row, frame) for row, frame in zip(read(trace)["frames"], read(detail), strict=True)]
                compare(original[name]["frames"], rows, name)
                for row in rows:
                    result.write(json.dumps({"case": name, **row}, separators=(",", ":")) + "\n")
                record = {"case": name, "frames": len(rows), "input_sha256": digest(tape),
                          "contact_frames": [[row["frame"], e["attacker"], e["target"]]
                                             for row in rows for e in row["contacts"]]}
                if godot:
                    record["godot"] = []
                    for fps in (30, 120):
                        game_trace, game_details = base / "godot-trace.json", base / "godot-detail.json"
                        process = subprocess.run([godot, "--headless", "--path", sample, "--fixed-fps", str(fps),
                                                  "--", *args, "--trace", game_trace, "--details", game_details],
                                                 check=True, text=True, capture_output=True, timeout=45)
                        if "ERROR:" in process.stderr or (game_trace.read_bytes(), game_details.read_bytes()) != (
                                trace.read_bytes(), detail.read_bytes()):
                            raise ValueError(f"{name} at {fps} FPS: Godot and core produced different output. {process.stderr}")
                        renders = next(int(s.split()[1]) for s in process.stdout.splitlines() if s.startswith("RENDER_FRAMES "))
                        record["godot"].append({"fps": fps, "render_frames": renders, "trace_sha256": digest(game_trace),
                                                "details_sha256": digest(game_details)})
                matrix.append(record)
    report = {"platform": platform.system(), "machine": platform.machine(),
              "source_commit": subprocess.check_output(["git", "-C", HERE, "rev-parse", "HEAD"], text=True).strip(),
              "core_sha256": digest(assembly.parent / "Ikemen.Core.dll"), "cli_sha256": digest(assembly),
              "reference_sha256": digest(source), "result_file": tracefile.name, "result_sha256": digest(tracefile),
              "cases": matrix}
    if godot:
        report["godot"] = subprocess.check_output([godot, "--version"], text=True).strip()
    with (output / "comparison.json").open("x", encoding="utf-8", newline="\n") as report_file:
        report_file.write(json.dumps(report, indent=2) + "\n")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--godot", help="Also verify the built WalkingMatch Godot .NET project at 30 and 120 render FPS")
    args = parser.parse_args()
    verify(args.dotnet, args.assembly.resolve(), args.output, args.godot)
