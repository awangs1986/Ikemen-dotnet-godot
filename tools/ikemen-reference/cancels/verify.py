"""Compare authored cancel windows and command buffering at the actual pre-controller boundary."""
import argparse
import importlib.util
import json
from pathlib import Path
import platform
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
# Load independently of sibling fixtures also called cases.py.
def load_module(name, filename):
    spec = importlib.util.spec_from_file_location(name, filename)
    obj = importlib.util.module_from_spec(spec)
    sys.modules[name] = obj
    spec.loader.exec_module(obj)
    return obj


cases = load_module("cancel_fixture", HERE / "cases.py")
hits = load_module("cancel_hit_verifier", HERE.parent / "hits/verify.py")
OPTIONS = ["--p1", cases.FIGHTER, "--p2", cases.FIGHTER, "--stage", cases.STAGE,
           "--fight", "reference/fight.def", "--config", "reference/config.ini"]


def read_reference():
    records = {}
    for line in (HERE / "original.jsonl").read_bytes().splitlines():
        row = json.loads(line, parse_int=lambda s: -0.0 if s == "-0" else int(s))
        if "case" in row:
            current = records[row["case"]] = {**row, "frames": []}
        else:
            current["frames"].append(row["frame"])
    return records


def observed(row, detail):
    frame = hits.observed(row, detail)
    frame["script_start"] = []
    for p in (detail["player1"], detail["player2"]):
        before = p["script_start"]
        frame["script_start"].append({
            "state": before["state"], "state_time": before["state_time"], "pause": before["hit_pause_time"],
            "hit": before["move_hit"], "guarded": before["move_guarded"], "facing": before["facing"],
            "active": cases.COMMAND in before["commands"], "complete": cases.COMMAND in before["completed_commands"]
        })
    return frame


def metrics(case, rows):
    slot = case.slot - 1
    starts = [r["script_start"][slot] for r in rows]
    def ticks(condition):
        return [i for i, s in enumerate(starts) if condition(s)]
    def in_window(s):
        return s["state"] == 200 and case.first <= s["state_time"] <= case.last
    return {"case": case.name, "slot": case.slot, "window_state_time": [case.first, case.last], "contact_rule": case.rule,
            "input_finish": case.finish, "command_completed": ticks(lambda s: s["complete"]),
            "command_active": ticks(lambda s: s["active"]), "in_state_time_window": ticks(in_window),
            "eligible": ticks(lambda s: in_window(s) and s["pause"] == 0 and
                              (s["hit"] > 0 and s["guarded"] == 0 if case.rule == "hit" else
                               s["guarded"] > 0 and s["hit"] == 0)),
            "entered_special": next((r["frame"] for r in rows if r["players"][slot]["state"] == 220), None),
            "contacts": [[r["frame"], e["attacker"], e["target"], "guard" if r["hit_memory"][slot]["guarded"] else "hit"]
                         for r in rows for e in r["contacts"]], "final_life": rows[-1]["players"][1-slot]["life"],
            "frames": len(rows)}


def verify(dotnet, assembly, output, godot=None):
    originals = read_reference()
    output.mkdir(parents=True, exist_ok=True)
    data = output / "port.jsonl"
    matrix = []
    with tempfile.TemporaryDirectory() as directory, data.open("x", encoding="utf-8", newline="\n") as log:
        base = Path(directory)
        for case in cases.CASES:
            original = originals[case.name]
            game = base / case.name
            tape = cases.prepare(game, case)
            source, trace, detail = [base / (n + ".json") for n in ("input", "trace", "detail")]
            source.write_bytes((json.dumps(tape) + "\n").encode())
            hashes = {p.relative_to(game).as_posix(): hits.digest(p) for p in game.rglob("*") if p.is_file()}
            if hashes != original["provenance"]["fixture_files"] or hits.digest(source) != original["provenance"]["input_sha256"]:
                raise ValueError(f"{case.name}: original and port input assets differ")
            args = ["--root", game, *OPTIONS, "--input", source]
            subprocess.run([dotnet, assembly, *args, "--output", trace, "--details", detail], check=True, timeout=45)
            rows = [observed(row, d) for row, d in zip(hits.read(trace)["frames"], hits.read(detail), strict=True)]
            hits.compare(original["frames"], rows, case.name)
            summary = metrics(case, rows)
            if godot:
                summary["godot"] = []
                sample = HERE.parents[2] / "samples/WalkingMatch"
                for fps in (30, 120):
                    visible, extra = base / "godot.json", base / "gd-detail.json"
                    proc = subprocess.run([godot, "--headless", "--path", sample, "--fixed-fps", str(fps), "--",
                                           "--preset", "hit-confirm", *args, "--trace", visible, "--details", extra],
                                          check=True, text=True, capture_output=True, timeout=40)
                    if "ERROR:" in proc.stderr or (trace.read_bytes(), detail.read_bytes()) != (visible.read_bytes(), extra.read_bytes()):
                        raise ValueError(f"{case.name}: Godot {fps} FPS differs from CLI. {proc.stderr}")
                    summary["godot"].append({"fps": fps, "trace_sha256": hits.digest(visible), "details_sha256": hits.digest(extra)})
            matrix.append(summary)
            log.write(json.dumps({"case": case.name, "tape": tape}, separators=(",", ":")) + "\n")
            for frame in rows:
                log.write(json.dumps({"frame": frame}, separators=(",", ":")) + "\n")
    report = {"platform": platform.system(), "machine": platform.machine(),
              "source_commit": subprocess.check_output(["git", "-C", HERE, "rev-parse", "HEAD"], text=True).strip(),
              "core_sha256": hits.digest(assembly.parent / "Ikemen.Core.dll"), "cli_sha256": hits.digest(assembly),
              "original_sha256": hits.digest(HERE / "original.jsonl"), "port_sha256": hits.digest(data), "cases": matrix}
    if godot:
        report["godot"] = subprocess.check_output([godot, "--version"], text=True).strip()
    (output / "cancel-windows.json").write_text(json.dumps(report, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--godot")
    args = parser.parse_args()
    verify(args.dotnet, args.assembly.resolve(), args.output, args.godot)
