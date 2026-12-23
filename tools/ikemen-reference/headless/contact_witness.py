"""Read R18 full-engine trace witnesses without running or advancing either engine.

For an independent readback, give this script the case name, trace.json and the
Go phases.json or Godot console.log. The Windows pairing job binds their digest
and compares every frame separately, including the raw same-site geometry.
"""
import argparse
from collections import defaultdict
import json
from pathlib import Path
import re
import sys

from contact_matrix import CASES, OWNERS, MOVES, EXTRA, PHYSICAL

if (Path(__file__).parent / "boxes.py").is_file():  # Frozen extract in the Windows comparison kit
    from boxes import fighter_box_samples
else:
    sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
    from parity_acceptance import fighter_box_samples


def markers(lines):
    result = []
    for line in lines:
        match = re.search(r"(?:\[r18\] -?\d+(?: -?\d+){5}|\[trace-console\] author \d+ game \d+ life \d+ hit \d+)", line)
        if match:
            result.append(match[0])
    return result


def sample(name, trace, reference, lines):
    data = defaultdict(list)
    gaps = []
    def check(condition, tag):
        if not condition:
            gaps.append(tag)
    if name not in CASES + PHYSICAL or trace["completion"] != "complete":
        raise ValueError("Wrong case or incomplete trace")
    for row in trace["observations"]:
        if row["domain"] == "battle":
            data[row["phase"]].append(row)
    length = len(data["input"])
    for phase in ("input", "end", "damage", "hit-check", "collision", "object-contacts", "helpers"):
        if [x["tick"] for x in data[phase]] != list(range(length)) or not length:
            raise ValueError("Missing or repeated " + phase)
    end = [r["values"]["players"] for r in data["end"]]
    damage = [r["values"]["players"] for r in data["damage"]]
    life = [[p["life"] for p in actors] for actors in end]
    pending = [[p["pending_damage"] for p in actors] for actors in damage]
    alive = [[p["alive"] for p in actors] for actors in damage]
    x = [[p["position"][0] for p in actors] for actors in end]
    facing = [[p["facing"] for p in actors] for actors in end]
    contacts = [[r["tick"], c["attacker"], c["target"], c["attacker_id"], c["target_id"]]
                for r in data["object-contacts"] for c in r["values"]["contacts"]]
    charges = []
    for t in sorted({c[0] for c in contacts}):
        if t + 1 == length:
            gaps.append("missing-post-contact-tick")
            continue
        charges.append(dict(t=t, before=life[t], pending=pending[t], after=life[t+1], alive=alive[t+1]))
        check([v-d for v,d in zip(life[t], pending[t])] == life[t+1], "next-life")
    check(all(all(row) for row in alive), "unexpected-KO")
    resolved = [[r["tick"], c["attacker"], c["target"]] for r in data["collision"]
                for c in r["values"]["resolved_contacts"]]
    check(resolved == [row[:3] for row in contacts], "slot-order")
    check(all(not c["guarded"] and not c["reversed"] and c["projectile_id"] is None
              for r in data["object-contacts"] for c in r["values"]["contacts"]), "contact-classification")
    base = name.removesuffix("-mirror").removesuffix("-reflected")
    script = markers(lines)
    details = {}
    if base in ("trade", "edge", "outside"):
        boxes = fighter_box_samples(data["hit-check"][5]["values"], reference)
        attack = boxes["1"]["world_attack"][0]
        hurt = boxes["2"]["world_hurt"][0]
        gap = max(hurt["left"] - attack["right"], attack["left"] - hurt["right"])
        details.update(horizontal_gap=gap, attack=attack, hurt=hurt)
        check(facing[5] == ([-1,1] if name.endswith("-mirror") else [1,-1]), "facing")
        if base == "trade":
            check(contacts == [[5,2,1,57,56], [5,1,2,56,57]], "trade-order")
            check(pending[5] == [45,45] and life[6] == [955,955], "trade-charge")
        elif base == "edge":
            check(gap == 0 and contacts == [[5,1,2,56,57]] and pending[5] == [0,45] and life[6] == [1000,955],
                  "edge-contact")
        else:
            check(gap == 1 and not contacts, "outside-distance")
    elif name in MOVES:
        check(not contacts, "movement-contact")
        if name.startswith("cross"):
            crossed = next((t for t,p in enumerate(x) if p[0] > p[1]), None)
            turn = next((t for t,f in enumerate(facing) if f == [-1,1]), None)
            details.update(crossed=crossed, turn=turn)
            check(crossed is not None and turn is not None and x[0][0] < x[0][1], "cross-turn")
        else:
            wall = 0 if name == "left-corner" else 1
            pushes = []
            for t in range(length):
                before = data["collision"][t]["values"]["players"]
                after = data["hit-check"][t]["values"]["players"]
                key = "hurt" if reference else "world_hurt"
                if reference:
                    changed = any(a["origin"] != b["origin"] for a,b in zip(before, after))
                else:
                    changed = any(a[key] != b[key] for a,b in zip(before, after))
                if changed:
                    pushes.append(t)
            details.update(pushes=pushes, final=x[-1])
            check(pushes and abs(x[-1][wall]) >= 130 and x[-1][wall] == x[-5][wall], "wall-push")
    elif base in OWNERS and name.endswith("-mirror"):
        # PT_None uses the scripted facing for non-projectiles even when the parent turns.
        check(not contacts and not script, "unexpected-stage-only-contact")
        check(facing[0] == [-1, 1], "stage-reflection")
        details["helpers"] = [[h["id"], h["slot"], h["helper_id"], h["facing"]]
                              for h in data["helpers"][0]["values"]["helpers"]]
        check(details["helpers"] == [[58,1,80,1],[59,1,81,1]], "fixed-helper-facing")
        details["control"] = "stage-only negative; needs explicit Helper reflection for the positive"
    elif base in OWNERS:
        delayed = int(base == "different-owner")
        check(contacts == [[0,1,2,58,57], [delayed,1,2,59,57]], "helper-order")
        check([r[1] for r in life[:3]] == [1000,983 if delayed else 976,976], "helper-life")
        check([r[1] for r in pending[:2]] == ([17,7] if delayed else [24,0]), "helper-pending")
        check(len(script) == 1 + delayed, "owner-entry-count")
        check(all(row[1]["state"] == 880 for row in end[:2]) and end[1][1]["state_time"] == 1-delayed, "owner-time")
        details["helpers"] = [[h["id"], h["slot"], h["helper_id"]] for h in data["helpers"][0]["values"]["helpers"]]
        check(details["helpers"] == [[58,1,80],[59,1,81]], "helper-identity")
    else:
        check(not contacts, "projectile-root-hit")
        shots = [list(map(int,line.split()[1:])) for line in script if line.startswith("[r18]")]
        for side in (1,2):
            entries = [row for row in shots if row[1] == side]
            check(any(t == 6 and count == 1 for t,_,count,*_ in entries), "shot-birth")
            check(entries and all(hit < 0 and guard < 0 for _,_,_,_,hit,guard in entries), "shot-no-hit")
            if base == "cancel":
                check(any(cancel >= 0 for _,_,_,cancel,_,_ in entries), "cancel-query")
            else:
                check(entries and all(cancel < 0 for _,_,_,cancel,_,_ in entries)
                      and any(t >= 8 and count == 1 for t,_,count,*_ in entries), "surviving-shot")
    if not contacts:
        check(all(row == [1000,1000] for row in life) and all(row == [0,0] for row in pending), "unexpected-charge")
    return dict(group="extension" if name in EXTRA + PHYSICAL else "original", ticks=length, contacts=contacts,
                charges=charges, script=script, initial=x[0], final=x[-1], details=details, gaps=gaps)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("name", choices=CASES + PHYSICAL)
    parser.add_argument("trace", type=Path)
    parser.add_argument("source", type=Path)
    args = parser.parse_args()
    go = args.source.name == "phases.json"
    lines = ([r["text"] for r in json.loads(args.source.read_bytes())["auxiliary"] if r["event"] == "script-print"]
             if go else args.source.read_text("utf8", errors="replace").splitlines())
    evidence = sample(args.name, json.loads(args.trace.read_bytes()), go, lines)
    print(json.dumps(evidence, indent=2))
    sys.exit(2 if evidence["gaps"] else 0)


def mirror_check(left, right, reference, swap_slots):
    """Reflect the canonical hit-check pose about x=0, preserving each edge's role.

    Movement swaps slots. The attack, helper and projectile fixtures keep their
    owners and mirror the starting position and facing instead. Report asymmetric
    original fixtures distinctly from any cross-engine discrepancy.
    """
    def poses(trace):
        return [fighter_box_samples(r["values"], reference) for r in trace["observations"]
                if r["domain"] == "battle" and r["phase"] == "hit-check"]
    a, b = poses(left), poses(right)
    if not a or len(a) != len(b):
        raise ValueError("Unequal mirror lengths")
    checks, first = 0, None
    def compare(tick, role, key, actual, expected):
        nonlocal checks, first
        checks += 1
        if first is None and abs(actual - expected) > .0001:
            first = dict(tick=tick, role=role, field=key, actual=actual, expected=expected)
    for t, (one, two) in enumerate(zip(a, b)):
        if one.keys() != two.keys():
            return dict(checks=checks, first=dict(tick=t, field="roster", actual=list(two), expected=list(one)))
        for role, sample_a in one.items():
            other = str(3-int(role)) if swap_slots and role in ("1", "2") else role
            sample_b = two[other]
            compare(t, role, "origin.x", sample_b["origin"][0], -sample_a["origin"][0])
            compare(t, role, "origin.y", sample_b["origin"][1], sample_a["origin"][1])
            for kind in ("world_attack", "world_hurt"):
                compare(t, role, kind + ".count", len(sample_b[kind]), len(sample_a[kind]))
                for idx, (u, v) in enumerate(zip(sample_a[kind], sample_b[kind])):
                    for edge, expected in (("left", -u["right"]), ("right", -u["left"]),
                                           ("top", u["top"]), ("bottom", u["bottom"])):
                        compare(t, role, f"{kind}[{idx}].{edge}", v[edge], expected)
    return dict(checks=checks, first=first)


def geometry_differences(reference, candidate, tolerance=.0001):
    """Keep every mismatch with the local pose that generated it. Never realign ticks."""
    roots = ("1", "2")
    report = {}
    for phase in ("collision", "hit-check"):
        left, right = ([r for r in doc["observations"] if r["domain"] == "battle" and r["phase"] == phase]
                       for doc in (reference, candidate))
        changes = []
        checked = 0
        for a,b in zip(left, right, strict=True):
            t = a["tick"]
            if t != b["tick"]:
                raise ValueError("Unpaired " + phase)
            poses = fighter_box_samples(a["values"], True)
            other = (fighter_box_samples(b["values"], False) if phase == "hit-check" else
                     dict(zip(roots, b["values"]["players"], strict=True)))
            raw = dict(zip(roots, a["values"]["players"], strict=True))
            raw.update({"helper:" + str(h["id"]): h["sample"] for h in a["values"].get("helpers", [])})
            for role in sorted(poses.keys() | other.keys()):
                source, target = poses.get(role), other.get(role)
                def mismatch(field, actual, expected):
                    changes.append(dict(tick=t, role=role, field=field, go=expected, gd=actual, local=raw.get(role)))
                if source is None or target is None:
                    mismatch("pose", target, source)
                    continue
                for key in ("world_hurt", "world_attack"):
                    if len(source[key]) != len(target[key]):
                        mismatch(key + ".count", len(target[key]), len(source[key]))
                    for i,(go,gd) in enumerate(zip(source[key],target[key])):
                        for edge in ("left","top","right","bottom"):
                            checked += 1
                            if abs(go[edge]-gd[edge]) > tolerance:
                                mismatch(f"{key}[{i}].{edge}", gd[edge], go[edge])
        report[phase] = dict(ticks=len(left), compared_edges=checked, differences=changes)
    return report
