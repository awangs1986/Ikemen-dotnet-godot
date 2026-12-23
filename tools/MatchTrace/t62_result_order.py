"""Verify the official Arcade actor/results order through return to title."""
import argparse
import hashlib
import json
from pathlib import Path

FIELDS = {
    "input": ("engine_tick", "input", "game_time", "session_clock"),
    "end": ("engine_tick", "round_state", "time", "rng_state", "input", "mode", "players", "partners"),
    "collision": ("resolved_contacts",),
    "motif-end": ("rng_state", "dialogue_active"),
}
EVENTS = frozenset(("match-resolved", "match-complete", "title-return"))


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def samples(trace, phase):
    rows = [r for r in trace["observations"] if (r["domain"], r["phase"]) == ("battle", phase)]
    if not rows or [r["tick"] for r in rows] != list(range(len(rows))):
        raise ValueError(f"Missing or non-contiguous battle {phase} samples")
    return [r["values"] for r in rows]


def differences(before, after, keys):
    errors = {}
    for field in keys:
        for tick, (a, b) in enumerate(zip(before, after)):
            if field not in a or field not in b or a[field] != b[field]:
                errors[field] = {"tick":tick, "reference":a.get(field), "candidate":b.get(field)}
                break
    if len(before) != len(after):
        errors["sample_count"] = {"tick":min(len(before),len(after)), "reference":len(before), "candidate":len(after)}
    return errors


def load(path):
    t = json.loads(path.read_bytes())
    if t["completion"] != "complete" or t["schema"] != 1:
        raise ValueError(f"Incomplete capture: {path.name}")
    events = [r for r in t["events"] if r["key"] in EVENTS]
    if {r["key"] for r in events} != EVENTS:
        raise ValueError(f"Missing official resolution or title return: {path.name}")
    return t, events


def compare(reference, candidate):
    go, origin_events = load(reference)
    godot, candidate_events = load(candidate)
    phases = {}
    for phase, keys in FIELDS.items():
        a, b = samples(go, phase), samples(godot, phase)
        phases[phase] = {"reference_samples":len(a), "candidate_samples":len(b),
                         "first_difference_by_field":differences(a,b,keys)}
    report = {"scope":"official Arcade through title; selected battle fields only",
              "reference_sha256":sha(reference), "candidate_sha256":sha(candidate),
              "events":{"reference":origin_events,"candidate":candidate_events,"match":origin_events==candidate_events},
              "phases":phases}
    report["actor_order_passed"] = origin_events==candidate_events and not any(
        phases[phase]["first_difference_by_field"] for phase in ("input","end","collision"))
    report["passed"] = report["actor_order_passed"] and not phases["motif-end"]["first_difference_by_field"]
    return report


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for key in ("reference","candidate","output"):
        p.add_argument("--"+key, required=True,type=Path)
    p.add_argument("--actor-order-only", action="store_true",
                   help="Exit based on input/actors/contacts/result events; still report all motif differences.")
    a=p.parse_args()
    r=compare(a.reference,a.candidate)
    a.output.write_text(json.dumps(r,indent=2)+"\n")
    passed = r["actor_order_passed"] if a.actor_order_only else r["passed"]
    scope = "actor/result projection" if a.actor_order_only else "all declared projections"
    print(f"{'PASS' if passed else 'DIFFERENCE'}: {scope}")
    return int(not passed)


if __name__ == "__main__":
    raise SystemExit(main())
