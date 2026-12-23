"""Compare standing defense, timing and actual follow-up inputs with original Ikemen GO."""
import argparse
import importlib.util
import json
from pathlib import Path
import platform
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent


def module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    loaded = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(loaded)
    return loaded


cases = module("guard_cases", HERE / "cases.py")
hits = module("strike_verifier", HERE.parent / "hits/verify.py")
probe = module("action_probe", HERE.parents[1] / "MatchTrace/probe_action.py")


def read_reference():
    result = {}
    for line in (HERE / "original.jsonl").read_bytes().splitlines():
        row = json.loads(line, parse_int=lambda t: -0.0 if t == "-0" else int(t))
        if "case" in row:
            current = result[row["case"]] = {**row, "frames": []}
        elif "frame" in row:
            current["frames"].append(row["frame"])
        else:
            current["probes"] = row["probes"]
    return result


def details(row, detail):
    combined = hits.observed(row, detail)
    combined["guard_state"] = []
    for p in (detail["player1"], detail["player2"]):
        hit = p["hit"]
        combined["guard_state"].append({
            "ctrl": p["control"], "guarding": hit["guarding"], "in_guard_dist": hit["in_guard_distance"],
            "gethit_guarded": hit["get_hit_guarded"], "ctrl_time": hit["control_time"], "guard_count": hit["guard_count"],
            "guard_velocity": hit["hit_velocity"]["x"]
        })
    return combined


def intervals(rows, slot, field):
    values = [f["frame"] for f in rows if (f["players"][slot-1]["hit_pause_time"] if field == "hit_pause_time"
                                         else f["hit_memory"][slot-1][field]) > 0]
    return [min(values), max(values)] if values else None


def timing(name, rows, trials):
    start = cases.FIRST_ACTIVE
    def first(predicate):
        return next((r["frame"] for r in rows[start:] if predicate(r)), None)
    def frozen(slot):
        ticks = []
        for a, b in zip(rows, rows[1:]):
            before, after = a["players"][slot-1], b["players"][slot-1]
            clocks = ("state", "state_time", "action", "air_element", "air_element_time", "draw_element")
            if before["hit_pause_time"] > 0 and all(before[k] == after[k] for k in clocks):
                ticks.append(b["frame"])
        return [ticks[0], ticks[-1]] if ticks else None
    return {"case": name, "frames": len(rows),
            "contact": first(lambda r: bool(r["contacts"])),
            "attacker_hitpause_positive": intervals(rows, 1, "hit_pause_time"),
            "defender_hitpause_positive": intervals(rows, 2, "hit_pause_time"), "defender_shake_positive": intervals(rows, 2, "shake"),
            "attacker_frozen": frozen(1), "defender_frozen": frozen(2),
            "p1_recovery_end_state": first(lambda r: r["players"][0]["state"] != 200),
            "p2_reaction_end_state": first(lambda r: r["players"][1]["state"] not in (5000, 5001, 150, 151))
                                     if any(r["contacts"] for r in rows) else None,
            "p1_control_tick": first(lambda r: r["guard_state"][0]["ctrl"]),
            "p2_control_tick": first(lambda r: r["guard_state"][1]["ctrl"]),
            **({"p1_first_action": trials["p1"], "p2_first_action": trials["p2"], "advantage": trials["advantage"],
                "branches": len(trials["trials"])} if trials else {})}


def verify(dotnet, assembly, output, godot=None, source_manifest=None):
    # Packaged sources have no .git. Preserve their verified manifest identity
    # separately; a snapshot must not be recorded as a Git commit.
    source_identity = ({"source_commit": None, "source_manifest_sha256": hits.digest(source_manifest)}
              if source_manifest is not None else
              {"source_commit": subprocess.check_output(
                  ["git", "-C", HERE, "rev-parse", "HEAD"], text=True).strip()})
    originals = read_reference()
    output.mkdir(parents=True, exist_ok=True)
    proof = output / "port.jsonl"
    matrix = []
    with tempfile.TemporaryDirectory() as folder, proof.open("x", encoding="utf-8", newline="\n") as saved:
        base = Path(folder)
        for name in cases.CASES:
            expected = originals[name]
            game = base / name
            tape = cases.prepare(game, name)
            source, trace, detail = [base / (n + ".json") for n in ("input", "trace", "details")]
            source.write_bytes((json.dumps(tape) + "\n").encode())
            hashes = {p.relative_to(game).as_posix(): hits.digest(p) for p in game.rglob("*") if p.is_file()}
            if hashes != expected["provenance"]["fixture_files"] or hits.digest(source) != expected["provenance"]["input_sha256"]:
                raise ValueError(f"{name}: source content or inputs differ from the original capture")
            options = ["--root", game, "--p1", cases.FIGHTER, "--p2", cases.FIGHTER, "--config", "reference/config.ini",
                       "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def"]
            subprocess.run([dotnet, assembly, *options, "--input", source, "--output", trace, "--details", detail],
                           check=True, timeout=45)
            raw = hits.read(detail)
            rows = [details(r, d) for r, d in zip(hits.read(trace)["frames"], raw, strict=True)]
            hits.compare(expected["frames"], rows, name)
            for fi, d in enumerate(raw):
                for e in d["contacts"]:
                    known = expected["frames"][fi]["guard_state"][e["target"] - 1]["gethit_guarded"]
                    if e["guarded"] != known:
                        raise ValueError(f"{name} frame {fi}: event type differs from original")
            rendered = []
            if godot:
                sample = HERE.parents[2] / "samples/WalkingMatch"
                for fps in (30, 120):
                    godot_trace, godot_detail = base / "godot.json", base / "godot-extra.json"
                    run = subprocess.run([godot, "--headless", "--path", sample, "--fixed-fps", str(fps), "--",
                                          *options, "--input", source, "--trace", godot_trace, "--details", godot_detail],
                                         capture_output=True, check=True, text=True, timeout=50)
                    if "ERROR:" in run.stderr or (trace.read_bytes(), detail.read_bytes()) != (
                            godot_trace.read_bytes(), godot_detail.read_bytes()):
                        raise ValueError(f"{name}: Godot {fps} FPS differs from CLI: {run.stderr}")
                    rendered.append({"fps": fps, "trace_sha256": hits.digest(godot_trace), "details_sha256": hits.digest(godot_detail)})
            measured = None
            if name in cases.PROBE_CASES:
                trials = probe.scan(tape, probe.match_runner(dotnet, assembly, options, base), cases.PROBE_STATE, cases.PROBE_BUTTON,
                                    cases.FIRST_ACTIVE if name == "whiff" else cases.FIRST_ACTIVE + 1, 27)
                p1, p2 = probe.first_action(trials, 1), probe.first_action(trials, 2)
                if p1 is None or p2 is None:
                    raise ValueError(f"{name}: no executable follow-up found: {p1=} {p2=}")
                measured = {"p1": p1, "p2": p2, "advantage": p2-p1, "trials": trials}
                hits.compare(expected["probes"], measured, name + ".probes")
            summary = timing(name, rows, measured)
            if rendered:
                summary["godot"] = rendered
            matrix.append(summary)
            saved.write(json.dumps({"case": name, "tape": tape}, separators=(",", ":")) + "\n")
            for r in rows:
                saved.write(json.dumps({"frame": r}, separators=(",", ":")) + "\n")
            if measured:
                saved.write(json.dumps({"probes": measured}, separators=(",", ":")) + "\n")
    report = {"platform": platform.system(), "machine": platform.machine(),
              **source_identity,
              "core_sha256": hits.digest(assembly.parent / "Ikemen.Core.dll"), "cli_sha256": hits.digest(assembly),
              "original_sha256": hits.digest(HERE / "original.jsonl"), "port_sha256": hits.digest(proof), "scenarios": matrix}
    if godot:
        report["godot"] = subprocess.check_output([godot, "--version"], text=True).strip()
    (output / "timing.json").write_text(json.dumps(report, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--godot")
    parser.add_argument("--source-manifest", type=Path, help="Verified file manifest for an unpacked source snapshot")
    args = parser.parse_args()
    verify(args.dotnet, args.assembly.resolve(), args.output, args.godot, args.source_manifest)
