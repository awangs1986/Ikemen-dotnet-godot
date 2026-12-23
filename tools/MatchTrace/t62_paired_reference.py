"""Compare same-input stock battle windows from fixed Go and the Linux Core."""
import argparse
import hashlib
import json
from pathlib import Path

EXACT = ("state", "state_time", "action", "life", "facing", "hit_pause_time")
CONTACT = ("attacker", "target", "guarded", "projectile_id", "reversed")
POSITION_TOLERANCE = 0.0001
CASES = {
    "kfm720-p1-crouching": ([(290, True)], [(290, 152), (303, 153), (343, 0)]),
    "kfm720-p1-standing": ([(290, False)], [(290, 5070), (321, 5110)]),
    "kfm_zaxis-p1-ground": ([(290, False), (341, False)], [(341, 5080), (354, 5081), (377, 5110)]),
    "kfm_zaxis-p1-early": ([(290, False)], [(290, 5070), (321, 5110)]),
}


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def compare(case, folder, expectation, *, reflection=False):
    paths = {name: folder / (name + ".json") for name in ("input", "scenario", "go", "candidate")}
    data = {name: json.loads(path.read_bytes()) for name, path in paths.items()}
    go, port = data["go"], data["candidate"]
    inputs = data["input"]["inputs"]
    expected_go_input = [{"domain": "battle", "tick": i, "players": row}
                         for i, row in enumerate(inputs) if row != [0, 0]]
    if go["completion"] != "complete" or data["scenario"]["input"] != expected_go_input:
        raise ValueError(f"{case} incomplete or used a different input tape")
    if data["scenario"]["seed"] != data["input"]["seed"] or data["scenario"]["limits"]["battle"] != len(inputs):
        raise ValueError(f"{case} used a different seed or frame window")

    observations = {phase: [r for r in go["observations"] if (r["domain"], r["phase"]) == ("battle", phase)]
                    for phase in ("input", "end", "collision")}
    for phase, rows in observations.items():
        if [r["tick"] for r in rows] != list(range(len(inputs))):
            raise ValueError(f"{case}/{phase} missing or duplicate ticks")
    if [r["tick"] for r in port] != list(range(207, 207 + len(inputs))):
        raise ValueError(f"{case} C# ticks incomplete")

    first = None
    position_max = 0
    seen = []
    states = {}
    for i, c in enumerate(port):
        tick = c["tick"]
        go_input, row, hit = (observations[k][i]["values"] for k in ("input", "end", "collision"))
        cue = [c["input"][slot] for slot in ("player1", "player2")]
        if not (go_input["input"] == row["input"] == inputs[i] == cue):
            raise ValueError(f"{case} input differs at tick {tick}")
        pairs = [("engine_tick", row["engine_tick"], tick),
                 ("round_state", row["round_state"], c["round_state"])]
        gc, cc = [[tuple(h.get(f, False) if f == "reversed" else h[f] for f in CONTACT) for h in r] for r in (hit["resolved_contacts"], c["contacts"])]
        pairs.append(("contacts", gc, cc))
        if any((a,t) != ((2,1) if reflection and reversed_hit else (1,2)) for a,t,_,_,reversed_hit in gc):
            raise ValueError(f"{case} wrong contact slots")
        seen.extend((tick, g) for _, _, g, _, _ in gc)
        states[tick] = row["players"][1]["state"]

        for n, (a, b) in enumerate(zip(row["players"], (c["player1"],c["player2"]), strict=True), 1):
            pairs.extend((f"p{n}.{f}", a[f], b[f]) for f in EXACT)
            pairs.append((f"p{n}.power", a["power"], b["hit"]["power"]))
            for k, axis in enumerate("xyz"):
                delta = abs(a["position"][k] - b["position"][axis])
                position_max = max(position_max, delta)
                if delta > POSITION_TOLERANCE:
                    pairs.append((f"p{n}.position.{axis}", a["position"][k], b["position"][axis]))
        if first is None:
            first = next(({"tick":tick, "field":f, "go":a, "candidate":b}
                          for f,a,b in pairs if a != b), None)
    hits, landmarks = expectation
    if seen != [tuple(h) for h in hits] or any(states.get(tick) != state for tick,state in landmarks):
        raise ValueError(f"{case} did not actually observe the intended reference behavior")
    return {"id":case, "frames":len(inputs), "first_difference":first, "position_max_difference":position_max,
            "go_contacts":seen, "go_defender_landmarks":landmarks,
            "files_sha256":{name:sha(path) for name,path in paths.items()}}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("cases", "observer", "matchtrace", "output"):
        p.add_argument("--"+name, type=Path, required=True)
    p.add_argument("--plan", type=Path,
                   help="JSON object mapping case directory to [expected contacts, defender landmarks].")
    args = p.parse_args()
    plan = json.loads(args.plan.read_bytes()) if args.plan else CASES
    if not isinstance(plan, dict) or not plan:
        p.error("The comparison plan needs at least one case")
    if any(case in (".", "..") or Path(case).name != case for case in plan):
        p.error("Case keys must be names, not file paths")
    results = [compare(case,args.cases/case,expectation) for case, expectation in plan.items()]
    report = {"scope":"fresh pinned Go Linux observer vs fresh Linux candidate; direct battle only",
              "fields":["engine_tick","input","round_state","ordered contacts",*EXACT,"power","x/y/z position"],
              "position_tolerance":POSITION_TOLERANCE, "go_sha256":sha(args.observer),
              "matchtrace_sha256":sha(args.matchtrace), "core_sha256":sha(args.matchtrace.with_name("Ikemen.Core.dll")),
              "results":results}
    args.output.write_text(json.dumps(report,indent=2)+"\n")
    for r in results:
        print(r["id"], "PASS" if r["first_difference"] is None else r["first_difference"])
    return int(any(r["first_difference"] is not None for r in results))


if __name__ == "__main__":
    raise SystemExit(main())
