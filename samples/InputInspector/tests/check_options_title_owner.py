"""Check the enclosing title loop without confusing it with the active menu or style."""
import argparse
import json
from pathlib import Path

from check_local_menu_transitions import observations, require


def check_row(old, new, phase, tick):
    for key in (("stage", "selected") if phase == "input" else ("stage", "group", "mode")):
        require((key in old) == (key in new) and old.get(key) == new.get(key), f"UI {tick} {phase}/{key}")


def compare_owner(reference, candidate, tape):
    left, right = observations(reference, tape), observations(candidate, tape)
    confirm = next(row["tick"] for row in tape["input"] if row["players"] == [16, 0])
    root = left["input"][confirm]["selected"]
    require(root in ("options", "menunetwork"), "Expected title Options or offline Join")
    entered = "menugame" if root == "options" else "serverhost"
    first = next(t for t in range(confirm + 1, len(left["input"])) if left["input"][t].get("selected") == entered)
    terminal = left["input"][-1].get("selected")
    require(terminal in (root, "model"), "Missing return or final model submenu")
    result = dict(entry=root, confirm=confirm, first=first, terminal=terminal, rejected=[])
    for t in range(confirm, len(left["input"])):
        for phase in ("input", "end"):
            check_row(left[phase][t], right[phase][t], phase, t)
    for phase, key, bad in (("input", "stage", "menu"), ("input", "selected", root),
                            ("end", "stage", "pause"), ("end", "group", "option_info"),
                            ("end", "mode", "versus")):
        baseline = left[phase][first]
        require(baseline[key] != bad, f"Not a negative control for {key}")
        for label in ("missing", "altered"):
            changed = dict(right[phase][first])
            if label == "missing":
                del changed[key]
            else:
                changed[key] = bad
            try:
                check_row(baseline, changed, phase, first)
            except ValueError:
                result["rejected"].append([phase, key, label])
            else:
                raise ValueError(f"Accepted {phase}/{key} {label}")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("original", "candidate", "scene"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    print(json.dumps(compare_owner(*(json.loads(path.read_bytes()) for path in (args.original, args.candidate, args.scene)))))
